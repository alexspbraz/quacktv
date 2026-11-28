using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using QuackTV.Core.Playlists;

namespace QuackTV.Core.Storage;

public sealed record Playlist(long Id, string Name, string Source, int RefreshHours, DateTimeOffset? Refreshed, string? EpgUrl);

/// <summary>What the channel list shows; the stream address is fetched only when a channel is played.</summary>
public sealed record ChannelRow(long Id, string Key, string Name, string Group, bool Favourite, bool Hidden);

public sealed record GroupInfo(string Name, int Count, bool Hidden);

public enum FilterKind { All, Favourites, Recent, Hidden, Group }

public sealed record ChannelFilter(FilterKind Kind, string? Group = null)
{
    public static readonly ChannelFilter All = new(FilterKind.All);
    public static readonly ChannelFilter Favourites = new(FilterKind.Favourites);
    public static readonly ChannelFilter Recent = new(FilterKind.Recent);
    public static readonly ChannelFilter Hidden = new(FilterKind.Hidden);
    public static ChannelFilter InGroup(string group) => new(FilterKind.Group, group);
}

/// <summary>
/// SQLite storage. A connection per call, so it is safe to use from any thread; call writes off the UI thread
/// because they wait while an import holds the write lock.
/// </summary>
public sealed class Library
{
    // Favourites, hidden flags and history are keyed by (playlist, channel key), not by row id,
    // so re-importing the channel table leaves them intact.
    private const string Schema = """
        PRAGMA journal_mode=WAL;
        CREATE TABLE IF NOT EXISTS playlist(
            id INTEGER PRIMARY KEY, name TEXT NOT NULL, source TEXT NOT NULL,
            refresh_hours INTEGER NOT NULL, refreshed INTEGER, epg_url TEXT);
        CREATE TABLE IF NOT EXISTS channel(
            id INTEGER PRIMARY KEY, playlist_id INTEGER NOT NULL REFERENCES playlist(id) ON DELETE CASCADE,
            key TEXT NOT NULL, name TEXT NOT NULL, search TEXT NOT NULL, grp TEXT NOT NULL, url TEXT NOT NULL,
            tvg_id TEXT, tvg_name TEXT, logo TEXT, language TEXT, country TEXT, shift REAL NOT NULL, chno TEXT,
            user_agent TEXT, referrer TEXT, headers TEXT);
        CREATE INDEX IF NOT EXISTS channel_by_group ON channel(playlist_id, grp);
        CREATE INDEX IF NOT EXISTS channel_by_key ON channel(playlist_id, key);
        CREATE TABLE IF NOT EXISTS favourite(
            playlist_id INTEGER NOT NULL REFERENCES playlist(id) ON DELETE CASCADE, key TEXT NOT NULL,
            PRIMARY KEY(playlist_id, key));
        CREATE TABLE IF NOT EXISTS hidden(
            playlist_id INTEGER NOT NULL REFERENCES playlist(id) ON DELETE CASCADE, key TEXT NOT NULL,
            PRIMARY KEY(playlist_id, key));
        CREATE TABLE IF NOT EXISTS hidden_group(
            playlist_id INTEGER NOT NULL REFERENCES playlist(id) ON DELETE CASCADE, grp TEXT NOT NULL,
            PRIMARY KEY(playlist_id, grp));
        CREATE TABLE IF NOT EXISTS history(
            playlist_id INTEGER NOT NULL REFERENCES playlist(id) ON DELETE CASCADE, key TEXT NOT NULL,
            watched INTEGER NOT NULL, PRIMARY KEY(playlist_id, key));
        """;

    private const int RecentLimit = 100;
    private const int SchemaVersion = 1;
    private readonly string _connection;

    public Library(string path)
    {
        _connection = new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true }.ToString();
        using var db = Open();
        var version = (long)Command(db, "PRAGMA user_version").ExecuteScalar()!;
        if (version > SchemaVersion) throw new InvalidOperationException("The library was created by a newer version of QuackTV.");
        Command(db, Schema).ExecuteNonQuery();
        // Later changes to existing tables go here as "if (version is 1) ALTER TABLE ..." before the version is written.
        Command(db, $"PRAGMA user_version={SchemaVersion}").ExecuteNonQuery();
    }

    public IReadOnlyList<Playlist> Playlists() => Query(
        "SELECT id, name, source, refresh_hours, refreshed, epg_url FROM playlist ORDER BY id",
        r => new Playlist(r.GetInt64(0), r.GetString(1), Reveal(r.GetString(2)), r.GetInt32(3),
            r.IsDBNull(4) ? null : DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(4)),
            r.IsDBNull(5) ? null : Reveal(r.GetString(5))));

    public long AddPlaylist(string name, string source, int refreshHours)
    {
        using var db = Open();
        return (long)Command(db, "INSERT INTO playlist(name, source, refresh_hours) VALUES($p0, $p1, $p2) RETURNING id",
            name, Protect(source), refreshHours).ExecuteScalar()!;
    }

    public void UpdatePlaylist(long id, string name, string source, int refreshHours) =>
        Execute("UPDATE playlist SET name=$p1, source=$p2, refresh_hours=$p3 WHERE id=$p0", id, name, Protect(source), refreshHours);

    public void RemovePlaylist(long id) => Execute("DELETE FROM playlist WHERE id=$p0", id);

    /// <summary>Swaps in a new channel list atomically. An empty or failing source leaves the old one in place.</summary>
    public int ReplaceChannels(long playlistId, IEnumerable<ChannelEntry> channels, Func<string?> epgUrl, CancellationToken cancel = default)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        Command(db, "DELETE FROM channel WHERE playlist_id=$p0", playlistId).ExecuteNonQuery();

        var insert = db.CreateCommand();
        insert.CommandText = """
            INSERT INTO channel(playlist_id, key, name, search, grp, url, tvg_id, tvg_name, logo, language, country,
                                shift, chno, user_agent, referrer, headers)
            VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6,$p7,$p8,$p9,$p10,$p11,$p12,$p13,$p14,$p15)
            """;
        var p = new SqliteParameter[16];
        for (var i = 0; i < p.Length; i++) p[i] = insert.Parameters.Add(new SqliteParameter { ParameterName = $"$p{i}" });

        var count = 0;
        foreach (var c in channels)
        {
            if (count % 1000 == 0) cancel.ThrowIfCancellationRequested();
            object?[] values =
            [
                playlistId, Key(c), c.Name, Normalize(c.Name), c.Group ?? "", c.Url, c.TvgId, c.TvgName, c.Logo,
                c.Language, c.Country, c.Shift, c.ChannelNumber, c.UserAgent, c.Referrer, c.Headers,
            ];
            for (var i = 0; i < p.Length; i++) p[i].Value = values[i] ?? DBNull.Value;
            insert.ExecuteNonQuery();
            count++;
        }
        if (count == 0) throw new InvalidDataException("No playable channels were found.");

        var epg = epgUrl(); // read after enumeration: the parser learns it from the header line
        Command(db, "UPDATE playlist SET refreshed=$p1, epg_url=$p2 WHERE id=$p0",
            playlistId, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), epg is null ? null : Protect(epg)).ExecuteNonQuery();
        transaction.Commit();
        return count;
    }

    public IReadOnlyList<ChannelRow> Channels(long playlistId, ChannelFilter filter, string? search)
    {
        const string isHidden = "(h.key IS NOT NULL OR g.grp IS NOT NULL)";
        // The unary + stops SQLite picking an index for whole-playlist views: scanning in id order avoids
        // 50,000 random row lookups plus a sort.
        var sql = new StringBuilder($"""
            SELECT c.id, c.key, c.name, c.grp, f.key IS NOT NULL, h.key IS NOT NULL
            FROM channel c
            LEFT JOIN favourite f ON f.playlist_id=c.playlist_id AND f.key=c.key
            LEFT JOIN hidden h ON h.playlist_id=c.playlist_id AND h.key=c.key
            LEFT JOIN hidden_group g ON g.playlist_id=c.playlist_id AND g.grp=c.grp
            {(filter.Kind == FilterKind.Recent ? "JOIN history w ON w.playlist_id=c.playlist_id AND w.key=c.key" : "")}
            WHERE {(filter.Kind == FilterKind.Group ? "" : "+")}c.playlist_id=$p0
            """);
        sql.Append(filter.Kind switch
        {
            FilterKind.All => $" AND NOT {isHidden}",
            FilterKind.Favourites => $" AND f.key IS NOT NULL AND NOT {isHidden}",
            FilterKind.Hidden => $" AND {isHidden}",
            FilterKind.Group => " AND c.grp=$p2 AND h.key IS NULL",
            _ => "",
        });
        var term = string.IsNullOrWhiteSpace(search) ? null : Normalize(search.Trim());
        if (term is not null) sql.Append(" AND instr(c.search, $p1) > 0");
        sql.Append(filter.Kind == FilterKind.Recent ? $" ORDER BY w.watched DESC, c.id LIMIT {RecentLimit}" : " ORDER BY c.id");

        return Query(sql.ToString(),
            r => new ChannelRow(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetBoolean(4), r.GetBoolean(5)),
            playlistId, term, filter.Group);
    }

    /// <summary>Named groups in playlist order.</summary>
    public IReadOnlyList<GroupInfo> Groups(long playlistId) => Query(
        """
        SELECT c.grp, COUNT(*), g.grp IS NOT NULL FROM channel c
        LEFT JOIN hidden_group g ON g.playlist_id=c.playlist_id AND g.grp=c.grp
        WHERE c.playlist_id=$p0 AND c.grp<>'' GROUP BY c.grp ORDER BY MIN(c.id)
        """,
        r => new GroupInfo(r.GetString(0), r.GetInt32(1), r.GetBoolean(2)), playlistId);

    public ChannelEntry? Get(long channelId) => Query(
        """
        SELECT name, url, tvg_id, tvg_name, logo, grp, language, country, shift, chno, user_agent, referrer, headers
        FROM channel WHERE id=$p0
        """,
        r => new ChannelEntry(r.GetString(0), r.GetString(1))
        {
            TvgId = Text(r, 2), TvgName = Text(r, 3), Logo = Text(r, 4), Group = Text(r, 5), Language = Text(r, 6),
            Country = Text(r, 7), Shift = r.GetDouble(8), ChannelNumber = Text(r, 9), UserAgent = Text(r, 10),
            Referrer = Text(r, 11), Headers = Text(r, 12),
        },
        channelId).FirstOrDefault();

    public void SetFavourite(long playlistId, string key, bool on) => Flag("favourite", "key", playlistId, key, on);
    public void SetHidden(long playlistId, string key, bool on) => Flag("hidden", "key", playlistId, key, on);
    public void SetGroupHidden(long playlistId, string group, bool on) => Flag("hidden_group", "grp", playlistId, group, on);

    // A counter rather than a clock: two channels watched within the same tick still order correctly.
    public void AddHistory(long playlistId, string key) => Execute(
        """
        INSERT INTO history(playlist_id, key, watched) VALUES($p0, $p1, (SELECT IFNULL(MAX(watched), 0) + 1 FROM history))
        ON CONFLICT(playlist_id, key) DO UPDATE SET watched=excluded.watched
        """, playlistId, key);

    private void Flag(string table, string column, long playlistId, string value, bool on) => Execute(on
        ? $"INSERT OR IGNORE INTO {table}(playlist_id, {column}) VALUES($p0, $p1)"
        : $"DELETE FROM {table} WHERE playlist_id=$p0 AND {column}=$p1", playlistId, value);

    private static string Key(ChannelEntry c) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{c.TvgId}\n{c.Url}")), 0, 16);

    /// <summary>Lower case without accents, so "tele" finds "Télé".</summary>
    private static string Normalize(string text)
    {
        if (System.Text.Ascii.IsValid(text)) return text.ToLowerInvariant();
        var result = new StringBuilder(text.Length);
        foreach (var ch in text.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                result.Append(char.ToLowerInvariant(ch));
        return result.ToString();
    }

    // DPAPI, current Windows user: playlist and guide addresses often embed the account password.
    private static string Protect(string text) =>
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(text), null, DataProtectionScope.CurrentUser));

    private static string Reveal(string stored)
    {
        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored), null, DataProtectionScope.CurrentUser));
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return ""; // data copied from another account: the user has to enter the address again
        }
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }

    private static SqliteCommand Command(SqliteConnection db, string sql, params object?[] args)
    {
        var command = db.CreateCommand();
        command.CommandText = sql;
        for (var i = 0; i < args.Length; i++) command.Parameters.AddWithValue($"$p{i}", args[i] ?? DBNull.Value);
        return command;
    }

    private void Execute(string sql, params object?[] args)
    {
        using var db = Open();
        Command(db, sql, args).ExecuteNonQuery();
    }

    private List<T> Query<T>(string sql, Func<SqliteDataReader, T> map, params object?[] args)
    {
        using var db = Open();
        using var reader = Command(db, sql, args).ExecuteReader();
        var result = new List<T>();
        while (reader.Read()) result.Add(map(reader));
        return result;
    }

    private static string? Text(SqliteDataReader r, int i) => r.IsDBNull(i) || r.GetString(i).Length == 0 ? null : r.GetString(i);
}
