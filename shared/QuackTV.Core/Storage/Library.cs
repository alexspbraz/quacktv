using QuackTV.Core.Localization;
using System.ComponentModel;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using QuackTV.Core.Epg;
using QuackTV.Core.Playback;
using QuackTV.Core.Playlists;

namespace QuackTV.Core.Storage;

/// <param name="EpgUrl">Guide address advertised by the playlist itself.</param>
/// <param name="EpgOverride">Guide address the user entered; wins over <paramref name="EpgUrl"/>.</param>
public sealed record Playlist(long Id, string Name, string Source, int RefreshHours, DateTimeOffset? Refreshed, string? EpgUrl,
    string? EpgOverride = null, int EpgHours = 12, DateTimeOffset? EpgUpdated = null);

/// <summary>A programme as shown for one channel, with the channel's time shift applied.</summary>
public sealed record Airing(DateTimeOffset Start, DateTimeOffset Stop, string Title, string? SubTitle = null, string? Description = null,
    string? Category = null, string? Episode = null)
{
    public double Progress(DateTimeOffset now) => Stop <= Start ? 0 : Math.Clamp((now - Start) / (Stop - Start), 0, 1);
}

public sealed record GuideChannel(string Id, string Name);

/// <param name="Start">As shown to the user, time corrections included.</param>
/// <param name="Channel">The channel's name now; empty if the playlist no longer has it.</param>
public sealed record Reminder(long PlaylistId, string Key, DateTimeOffset Start, string Title, string Channel);

/// <summary>A programme found by search, with the first visible channel that carries it.</summary>
public sealed record ProgrammeHit(long ChannelId, string Key, string ChannelName, Airing Airing);

/// <summary>What the channel list shows; the stream address is fetched only when a channel is played.</summary>
public sealed class ChannelRow(long id, string key, string name, string group, bool favourite, bool hidden, string? logo,
    string? number = null, ChannelKind kind = ChannelKind.Live, bool isProtected = false) : INotifyPropertyChanged
{
    private bool _selected;
    private Airing? _now;
    private double _progress;

    public long Id { get; } = id;
    public string Key { get; } = key;
    public string Name { get; } = name;
    public string Group { get; } = group;
    public bool Favourite { get; } = favourite;
    public bool Hidden { get; } = hidden;
    public ChannelKind Kind { get; } = kind;
    public bool Protected { get; } = isProtected;
    public string? Logo { get; } = logo;
    /// <summary>The playlist's channel number (tvg-chno).</summary>
    public string? Number { get; } = number;

    /// <summary>The programme on air, filled in by the view model.</summary>
    public Airing? Now => _now;
    /// <summary>How far through <see cref="Now"/> we are, 0 to 1.</summary>
    public double Progress => _progress;

    /// <summary>A show or a season: opening it lists what is inside, it cannot be played.</summary>
    public bool IsFolder { get; init; }
    /// <summary>The Xtream series id; null for shows worked out from M3U names.</summary>
    public string? ShowId { get; init; }
    /// <summary>Set on a season folder.</summary>
    public int? Season { get; init; }
    /// <summary>Whether favourite and hidden can be set: not on seasons or on shows that are only a name.</summary>
    public bool CanMark => !IsFolder || ShowId is not null && Season is null;

    /// <summary>The selected one, kept here so the poster grid can mark it.</summary>
    public bool IsSelected
    {
        get => _selected;
        set
        {
            if (value == _selected) return;
            _selected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Show(Airing? now, DateTimeOffset at)
    {
        var progress = now?.Progress(at) ?? 0;
        if (now == _now && progress == _progress) return;
        (_now, _progress) = (now, progress);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Now)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Progress)));
    }
}

public sealed record GroupInfo(string Name, int Count, bool Hidden, ChannelKind Kind = ChannelKind.Live);

/// <summary>Live TV, recordings and radio are browsed apart. After All, one above <see cref="ChannelKind"/>.</summary>
public enum Section { All, Live, Vod, Radio }

/// <summary>The two halves of VOD: recordings that are films, and those that are episodes of a show.</summary>
public enum VodPart { Any, Films, Series }

public enum FilterKind { All, Favourites, Recent, Hidden, Group, Continue }

public sealed record ChannelFilter(FilterKind Kind, string? Group = null)
{
    public static readonly ChannelFilter All = new(FilterKind.All);
    public static readonly ChannelFilter Favourites = new(FilterKind.Favourites);
    public static readonly ChannelFilter Recent = new(FilterKind.Recent);
    /// <summary>Films and episodes left part-way, newest first.</summary>
    public static readonly ChannelFilter Continue = new(FilterKind.Continue);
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

    // Version 2: the programme guide.
    private const string GuideSchema = """
        ALTER TABLE playlist ADD COLUMN epg_user TEXT;
        ALTER TABLE playlist ADD COLUMN epg_hours INTEGER NOT NULL DEFAULT 12;
        ALTER TABLE playlist ADD COLUMN epg_etag TEXT;
        ALTER TABLE playlist ADD COLUMN epg_modified INTEGER;
        ALTER TABLE playlist ADD COLUMN epg_updated INTEGER;
        CREATE TABLE epg_channel(
            playlist_id INTEGER NOT NULL REFERENCES playlist(id) ON DELETE CASCADE, xmltv_id TEXT NOT NULL,
            names TEXT NOT NULL, icon TEXT, PRIMARY KEY(playlist_id, xmltv_id));
        CREATE TABLE programme(
            playlist_id INTEGER NOT NULL REFERENCES playlist(id) ON DELETE CASCADE, channel TEXT NOT NULL,
            start INTEGER NOT NULL, stop INTEGER NOT NULL, title TEXT NOT NULL, sub_title TEXT, descr TEXT,
            category TEXT, episode TEXT);
        CREATE INDEX programme_by_channel ON programme(playlist_id, channel, start);
        -- xmltv_id '' means the user chose "no guide"; manual rows survive re-matching.
        CREATE TABLE epg_map(
            playlist_id INTEGER NOT NULL REFERENCES playlist(id) ON DELETE CASCADE, key TEXT NOT NULL,
            xmltv_id TEXT NOT NULL, manual INTEGER NOT NULL, PRIMARY KEY(playlist_id, key));
        """;

    // Version 3: programme search. The index holds no text of its own and is rebuilt after each guide import.
    private const string SearchSchema = """
        CREATE VIRTUAL TABLE programme_search USING fts5(title, sub_title, content='programme', tokenize='unicode61 remove_diacritics 2');
        CREATE INDEX epg_map_by_guide ON epg_map(playlist_id, xmltv_id);
        CREATE INDEX programme_by_start ON programme(playlist_id, start);
        INSERT INTO programme_search(programme_search) VALUES('rebuild');
        """;
    private const string RebuildSearch = "INSERT INTO programme_search(programme_search) VALUES('rebuild')";

    // Version 4: channel types and the user's own categories. The vod columns hold a ChannelKind. grp and vod are what is shown; they are worked out from the
    // playlist's values (source_grp, detected_vod) and the edits, which are keyed so a refresh keeps them.
    private const string CategorySchema = """
        ALTER TABLE channel ADD COLUMN source_grp TEXT NOT NULL DEFAULT '';
        ALTER TABLE channel ADD COLUMN detected_vod INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE channel ADD COLUMN vod INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE channel ADD COLUMN protected INTEGER NOT NULL DEFAULT 0;
        UPDATE channel SET source_grp=grp;
        CREATE TABLE group_edit(
            playlist_id INTEGER NOT NULL REFERENCES playlist(id) ON DELETE CASCADE, source_grp TEXT NOT NULL,
            name TEXT, vod INTEGER, PRIMARY KEY(playlist_id, source_grp));
        CREATE TABLE channel_edit(
            playlist_id INTEGER NOT NULL REFERENCES playlist(id) ON DELETE CASCADE, key TEXT NOT NULL,
            grp TEXT, vod INTEGER, PRIMARY KEY(playlist_id, key));
        """;

    // Version 5: where films were left. Keyed by a hash of the address only, so it survives playlist changes and
    // stores no password.
    private const string ResumeSchema = """
        CREATE TABLE resume(key TEXT PRIMARY KEY, position REAL NOT NULL, updated INTEGER NOT NULL);
        """;

    // Version 6: favourites keep the order the user gives them.
    private const string FavouriteOrderSchema = """
        ALTER TABLE favourite ADD COLUMN sort INTEGER NOT NULL DEFAULT 0;
        UPDATE favourite SET sort=rowid;
        """;

    // Version 7: several guides per playlist; Xtream logins. src is the epg_source the rows came from; 0 is a guide stored before.
    private const string Version7Schema = """
        CREATE TABLE epg_source(
            id INTEGER PRIMARY KEY AUTOINCREMENT, playlist_id INTEGER NOT NULL REFERENCES playlist(id) ON DELETE CASCADE,
            key TEXT NOT NULL, etag TEXT, modified INTEGER, shadowed TEXT NOT NULL DEFAULT '', UNIQUE(playlist_id, key));
        ALTER TABLE programme ADD COLUMN src INTEGER NOT NULL DEFAULT 0;
        CREATE TABLE epg_channel_new(
            playlist_id INTEGER NOT NULL REFERENCES playlist(id) ON DELETE CASCADE, xmltv_id TEXT NOT NULL,
            src INTEGER NOT NULL DEFAULT 0, names TEXT NOT NULL, icon TEXT, PRIMARY KEY(playlist_id, xmltv_id, src));
        INSERT INTO epg_channel_new(playlist_id, xmltv_id, names, icon) SELECT playlist_id, xmltv_id, names, icon FROM epg_channel;
        DROP TABLE epg_channel;
        ALTER TABLE epg_channel_new RENAME TO epg_channel;
        ALTER TABLE channel ADD COLUMN resume_as TEXT;
        -- series is the show's name. series_id is an Xtream show's id; its own row has no episode.
        ALTER TABLE channel ADD COLUMN series TEXT;
        ALTER TABLE channel ADD COLUMN season INTEGER;
        ALTER TABLE channel ADD COLUMN episode INTEGER;
        ALTER TABLE channel ADD COLUMN series_id TEXT;
        CREATE TABLE reminder(
            playlist_id INTEGER NOT NULL REFERENCES playlist(id) ON DELETE CASCADE, key TEXT NOT NULL,
            start INTEGER NOT NULL, title TEXT NOT NULL, PRIMARY KEY(playlist_id, key, start));
        """;

    private const int RecentLimit = 100;
    private const int SearchLimit = 200;
    private const int SchemaVersion = 8;
    private readonly string _connection;
    private readonly Secrets _secrets;

    public Library(string path)
    {
        _secrets = new Secrets(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _connection = new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true }.ToString();
        using var db = Open();
        Command(db, "PRAGMA journal_mode=WAL").ExecuteNonQuery(); // not allowed inside a transaction
        using var transaction = db.BeginTransaction(); // a half-applied upgrade must not stay behind
        var version = (long)Command(db, "PRAGMA user_version").ExecuteScalar()!;
        if (version > SchemaVersion) throw new InvalidOperationException(L.T("The library was created by a newer version of QuackTV."));
        Command(db, Schema).ExecuteNonQuery();
        // Later changes to existing tables go here as "if (version < n) ..." before the version is written.
        if (version < 2) Command(db, GuideSchema).ExecuteNonQuery();
        if (version < 3) Command(db, SearchSchema).ExecuteNonQuery();
        if (version < 4) Command(db, CategorySchema).ExecuteNonQuery();
        if (version < 5) Command(db, ResumeSchema).ExecuteNonQuery();
        if (version < 6) Command(db, FavouriteOrderSchema).ExecuteNonQuery();
        if (version < 7)
        {
            Command(db, Version7Schema).ExecuteNonQuery();
            Command(db, GroupEpisodes("vod=1")).ExecuteNonQuery(); // episodes already stored
        }
        // Version 8: licensed playback settings of a playlist, sealed like its address.
        if (version < 8) Command(db, "ALTER TABLE playlist ADD COLUMN drm TEXT").ExecuteNonQuery();
        Command(db, $"PRAGMA user_version={SchemaVersion}").ExecuteNonQuery();
        transaction.Commit();
    }

    public IReadOnlyList<Playlist> Playlists() => Query(
        "SELECT id, name, source, refresh_hours, refreshed, epg_url, epg_user, epg_hours, epg_updated FROM playlist ORDER BY id",
        r => new Playlist(r.GetInt64(0), r.GetString(1), _secrets.Reveal(r.GetString(2)), r.GetInt32(3),
            r.IsDBNull(4) ? null : DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(4)),
            r.IsDBNull(5) ? null : _secrets.Reveal(r.GetString(5)),
            r.IsDBNull(6) ? null : _secrets.Reveal(r.GetString(6)),
            r.GetInt32(7),
            r.IsDBNull(8) ? null : DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(8))));

    public long AddPlaylist(string name, string source, int refreshHours)
    {
        using var db = Open();
        return (long)Command(db, "INSERT INTO playlist(name, source, refresh_hours) VALUES($p0, $p1, $p2) RETURNING id",
            name, _secrets.Protect(source), refreshHours).ExecuteScalar()!;
    }

    public void UpdatePlaylist(long id, string name, string source, int refreshHours) =>
        Execute("UPDATE playlist SET name=$p1, source=$p2, refresh_hours=$p3 WHERE id=$p0", id, name, _secrets.Protect(source), refreshHours);

    public DrmSettings? Drm(long playlistId) => Query("SELECT drm FROM playlist WHERE id=$p0",
        r => r.IsDBNull(0) ? null : DrmSettings.FromJson(_secrets.Reveal(r.GetString(0))), playlistId).FirstOrDefault();

    public void SetDrm(long playlistId, DrmSettings? drm) =>
        Execute("UPDATE playlist SET drm=$p1 WHERE id=$p0", playlistId, drm is null ? null : _secrets.Protect(drm.ToJson()));

    public void RemovePlaylist(long id) => Execute($"DELETE FROM playlist WHERE id=$p0; {RebuildSearch}", id);

    /// <summary>Swaps in a new channel list atomically. An empty or failing source leaves the old one in place.</summary>
    /// <param name="keepShows">Xtream shows whose stored episodes stay, because they could not be fetched again.</param>
    public int ReplaceChannels(long playlistId, IEnumerable<ChannelEntry> channels, Func<string?> epgUrl, CancellationToken cancel = default,
        IReadOnlyList<string>? keepShows = null)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        var kept = keepShows is null or [] ? ""
            : $" AND NOT (episode IS NOT NULL AND IFNULL(series_id, '') IN ({string.Join(',', keepShows.Select((_, i) => $"$p{i + 1}"))}))";
        Command(db, "DELETE FROM channel WHERE playlist_id=$p0" + kept, [playlistId, .. keepShows ?? []]).ExecuteNonQuery();

        var count = Insert(db, playlistId, channels, cancel);
        if (count == 0) throw new InvalidDataException(L.T("No playable channels were found."));
        ApplyEdits(db, playlistId);

        var epg = epgUrl(); // read after enumeration: the parser learns it from the header line
        Command(db, "UPDATE playlist SET refreshed=$p1, epg_url=$p2 WHERE id=$p0",
            playlistId, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), epg is null ? null : _secrets.Protect(epg)).ExecuteNonQuery();
        transaction.Commit();
        return count;
    }

    private static int Insert(SqliteConnection db, long playlistId, IEnumerable<ChannelEntry> channels, CancellationToken cancel)
    {
        var insert = db.CreateCommand();
        insert.CommandText = """
            INSERT INTO channel(playlist_id, key, name, search, grp, url, tvg_id, tvg_name, logo, language, country,
                                shift, chno, user_agent, referrer, headers, source_grp, detected_vod, vod, protected, resume_as,
                                series, season, episode, series_id)
            VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6,$p7,$p8,$p9,$p10,$p11,$p12,$p13,$p14,$p15,$p4,$p16,$p16,$p17,$p18,$p19,$p20,$p21,$p22)
            """;
        var p = new SqliteParameter[23];
        for (var i = 0; i < p.Length; i++) p[i] = insert.Parameters.Add(new SqliteParameter { ParameterName = $"$p{i}" });

        var count = 0;
        foreach (var c in channels)
        {
            if (count % 1000 == 0) cancel.ThrowIfCancellationRequested();
            // An M3U recording says in its name which show it belongs to; Xtream entries (ResumeAs, SeriesId) say it themselves.
            var named = c.Kind == ChannelKind.Vod && c.SeriesId is null && c.ResumeAs is null ? EpisodeName.Parse(c.Name) : null;
            object?[] values =
            [
                playlistId, Key(c), c.Name, TextFold.Fold(c.Name), c.Group ?? "", c.Url, c.TvgId, c.TvgName, c.Logo,
                c.Language, c.Country, c.Shift, c.ChannelNumber, c.UserAgent, c.Referrer, c.Headers, (int)c.Kind, c.IsProtected, c.ResumeAs,
                c.Series ?? named?.Show, c.Season ?? named?.Season, c.Episode ?? named?.Episode, c.SeriesId,
            ];
            for (var i = 0; i < p.Length; i++) p[i].Value = values[i] ?? DBNull.Value;
            insert.ExecuteNonQuery();
            count++;
        }
        return count;
    }

    public IReadOnlyList<ChannelRow> Channels(long playlistId, ChannelFilter filter, string? search, Section section = Section.All,
        VodPart part = VodPart.Any)
    {
        const string isHidden = "(h.key IS NOT NULL OR g.grp IS NOT NULL)";
        // The unary + stops SQLite picking an index for whole-playlist views: scanning in id order avoids
        // 50,000 random row lookups plus a sort.
        var sql = new StringBuilder($"""
            SELECT {RowColumns}
            FROM channel c
            LEFT JOIN favourite f ON f.playlist_id=c.playlist_id AND f.key=c.key
            LEFT JOIN hidden h ON h.playlist_id=c.playlist_id AND h.key=c.key
            LEFT JOIN hidden_group g ON g.playlist_id=c.playlist_id AND g.grp=c.grp
            {(filter.Kind == FilterKind.Recent ? "JOIN history w ON w.playlist_id=c.playlist_id AND w.key=c.key" : "")}
            {(filter.Kind == FilterKind.Continue ? "JOIN resume s ON s.key=resume_key(IFNULL(c.resume_as, c.url))" : "")}
            WHERE {(filter.Kind == FilterKind.Group ? "" : "+")}c.playlist_id=$p0
            """);
        sql.Append(filter.Kind switch
        {
            FilterKind.All => $" AND NOT {isHidden}",
            FilterKind.Favourites => $" AND f.key IS NOT NULL AND NOT {isHidden}",
            FilterKind.Hidden => $" AND {isHidden}",
            FilterKind.Group => " AND c.grp=$p2 AND h.key IS NULL",
            FilterKind.Continue => $" AND NOT {isHidden}",
            _ => "",
        });
        if (section != Section.All) sql.Append(" AND c.vod=$p3");
        var term = string.IsNullOrWhiteSpace(search) ? null : TextFold.Fold(search.Trim());
        if (term is not null) sql.Append(" AND instr(c.search, $p1) > 0");
        // Fetched Xtream episodes are reached through their show or by search; they do not crowd the plain lists.
        else if (filter.Kind is FilterKind.All or FilterKind.Group) sql.Append($" AND NOT {XtreamEpisode}");
        sql.Append(part switch { VodPart.Films => " AND c.series IS NULL", VodPart.Series => " AND c.series IS NOT NULL", _ => "" });
        sql.Append(filter.Kind switch
        {
            FilterKind.Recent => $" ORDER BY w.watched DESC, c.id LIMIT {RecentLimit}",
            FilterKind.Continue => $" ORDER BY s.updated DESC, c.id LIMIT {RecentLimit}",
            FilterKind.Favourites => " ORDER BY f.sort, c.id", // the user's own order
            _ => SortByName ? " ORDER BY c.search, c.id" : " ORDER BY c.id",
        });

        return Query(sql.ToString(), Row, playlistId, term, filter.Group, (int)section - 1);
    }

    private const string RowColumns =
        "c.id, c.key, c.name, c.grp, f.key IS NOT NULL, h.key IS NOT NULL, c.logo, c.chno, c.vod, c.protected, c.series_id, c.episode";
    private const string XtreamEpisode = "(c.series_id IS NOT NULL AND c.episode IS NOT NULL)";

    private static ChannelRow Row(SqliteDataReader r)
    {
        var show = !r.IsDBNull(10) && r.IsDBNull(11); // an Xtream show: a series id and no episode
        return new ChannelRow(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetBoolean(4), r.GetBoolean(5),
            Text(r, 6), Text(r, 7), (ChannelKind)r.GetInt32(8), r.GetBoolean(9)) { IsFolder = show, ShowId = show ? r.GetString(10) : null };
    }

    /// <summary>Named groups in playlist order, with what each holds in the chosen section. Under Series, shows are counted.</summary>
    public IReadOnlyList<GroupInfo> Groups(long playlistId, Section section = Section.All, VodPart part = VodPart.Any) => Query(
        $"""
        SELECT c.grp, COUNT({(part == VodPart.Series ? "DISTINCT " + ShowOf : "*")}), g.grp IS NOT NULL, MIN(c.vod) FROM channel c
        LEFT JOIN hidden_group g ON g.playlist_id=c.playlist_id AND g.grp=c.grp
        WHERE c.playlist_id=$p0 AND c.grp<>''{(section == Section.All ? "" : " AND c.vod=$p1")} AND NOT {XtreamEpisode}
          {part switch { VodPart.Films => "AND c.series IS NULL", VodPart.Series => "AND c.series IS NOT NULL", _ => "" }}
        GROUP BY c.grp ORDER BY MIN(c.id)
        """,
        r => new GroupInfo(r.GetString(0), r.GetInt32(1), r.GetBoolean(2), (ChannelKind)r.GetInt32(3)), playlistId, (int)section - 1);

    // ---- Series ----

    // One value per show: its Xtream id, or its name as M3U entries spell it, whatever the case.
    private const string ShowOf = "CASE WHEN c.series_id IS NULL THEN 'n' || fold(c.series) ELSE 'i' || c.series_id END";

    private const string Marked = """
        FROM channel c
        LEFT JOIN favourite f ON f.playlist_id=c.playlist_id AND f.key=c.key
        LEFT JOIN hidden h ON h.playlist_id=c.playlist_id AND h.key=c.key
        LEFT JOIN hidden_group g ON g.playlist_id=c.playlist_id AND g.grp=c.grp
        WHERE c.playlist_id=$p0 AND h.key IS NULL AND g.grp IS NULL
        """;

    public bool HasSeries(long playlistId) =>
        Query("SELECT 1 FROM channel WHERE playlist_id=$p0 AND vod=1 AND series IS NOT NULL LIMIT 1", r => true, playlistId).Count > 0;

    /// <summary>The shows, one folder row each. M3U shows get a negative id, so they never pass for a channel.</summary>
    public IReadOnlyList<ChannelRow> Shows(long playlistId, string? group) => Query(
        // With one MIN() SQLite takes the other columns from that same row: the show's first entry.
        $"""
        SELECT MIN(c.id), c.key, c.series, c.grp, f.key IS NOT NULL, c.logo, c.series_id {Marked}
          AND c.vod=1 AND c.series IS NOT NULL AND NOT {XtreamEpisode}{(group is null ? "" : " AND c.grp=$p1")}
        GROUP BY {ShowOf} ORDER BY {(SortByName ? "fold(c.series), " : "")}MIN(c.id)
        """,
        r =>
        {
            var id = Text(r, 6);
            var name = r.GetString(2);
            return new ChannelRow(id is null ? -r.GetInt64(0) : r.GetInt64(0), id is null ? "show:" + TextFold.Fold(name) : r.GetString(1),
                name, r.GetString(3), id is not null && r.GetBoolean(4), false, Text(r, 5), kind: ChannelKind.Vod) { IsFolder = true, ShowId = id };
        },
        playlistId, group);

    private static string InShow(ChannelRow show) =>
        show.ShowId is null ? "c.series_id IS NULL AND c.vod=1 AND fold(c.series)=fold($p1)" : "c.series_id=$p1";

    public IReadOnlyList<ChannelRow> Seasons(long playlistId, ChannelRow show) => Query(
        $"SELECT DISTINCT c.season {Marked} AND {InShow(show)} AND c.episode IS NOT NULL ORDER BY c.season",
        r =>
        {
            var season = r.GetInt32(0);
            return new ChannelRow(-1 - season, $"season:{season}", L.F("Season {0}", season), show.Group, false, false, show.Logo,
                kind: ChannelKind.Vod) { IsFolder = true, ShowId = show.ShowId, Season = season };
        },
        playlistId, show.ShowId ?? show.Name);

    public IReadOnlyList<ChannelRow> Episodes(long playlistId, ChannelRow show, int season) => Query(
        $"SELECT {RowColumns} {Marked} AND {InShow(show)} AND c.episode IS NOT NULL AND c.season=$p2 ORDER BY c.episode, c.id",
        Row, playlistId, show.ShowId ?? show.Name, season);

    /// <summary>The stored row of an Xtream show: what its episodes take their group and picture from.</summary>
    public (string Name, string Group, string? Logo)? XtreamShow(long playlistId, string showId) => Query(
        "SELECT name, source_grp, logo FROM channel WHERE playlist_id=$p0 AND series_id=$p1 AND episode IS NULL LIMIT 1",
        r => ((string, string, string?)?)(r.GetString(0), r.GetString(1), Text(r, 2)), playlistId, showId).FirstOrDefault();

    /// <summary>Replaces the stored episodes of one Xtream show.</summary>
    public void StoreEpisodes(long playlistId, string showId, IEnumerable<ChannelEntry> episodes) => Edit(playlistId, db =>
    {
        Command(db, "DELETE FROM channel WHERE playlist_id=$p0 AND series_id=$p1 AND episode IS NOT NULL", playlistId, showId).ExecuteNonQuery();
        Insert(db, playlistId, episodes, default);
    });

    /// <summary>Xtream shows the user cares about: a favourite, something watched, or something left part-way.</summary>
    public IReadOnlyList<string> ShowsInUse(long playlistId) => Query(
        """
        SELECT DISTINCT c.series_id FROM channel c WHERE c.playlist_id=$p0 AND c.series_id IS NOT NULL AND (
            EXISTS(SELECT 1 FROM favourite f WHERE f.playlist_id=$p0 AND f.key=c.key)
            OR EXISTS(SELECT 1 FROM history w WHERE w.playlist_id=$p0 AND w.key=c.key)
            OR (c.episode IS NOT NULL AND EXISTS(SELECT 1 FROM resume s WHERE s.key=resume_key(IFNULL(c.resume_as, c.url)))))
        """,
        r => r.GetString(0), playlistId);

    /// <summary>The types of channel the playlist has that are not hidden.</summary>
    public IReadOnlyList<ChannelKind> Kinds(long playlistId) => Query(
        """
        SELECT DISTINCT c.vod FROM channel c
        WHERE c.playlist_id=$p0
          AND NOT EXISTS(SELECT 1 FROM hidden h WHERE h.playlist_id=$p0 AND h.key=c.key)
          AND NOT EXISTS(SELECT 1 FROM hidden_group g WHERE g.playlist_id=$p0 AND g.grp=c.grp)
        """,
        r => (ChannelKind)r.GetInt32(0), playlistId);

    public ChannelEntry? Get(long channelId) => Query(
        """
        SELECT name, url, tvg_id, tvg_name, logo, grp, language, country, shift, chno, user_agent, referrer, headers, vod, protected, resume_as, key,
               (SELECT drm FROM playlist WHERE playlist.id=channel.playlist_id)
        FROM channel WHERE id=$p0
        """,
        r => new ChannelEntry(r.GetString(0), r.GetString(1))
        {
            TvgId = Text(r, 2), TvgName = Text(r, 3), Logo = Text(r, 4), Group = Text(r, 5), Language = Text(r, 6),
            Country = Text(r, 7), Shift = r.GetDouble(8), ChannelNumber = Text(r, 9), UserAgent = Text(r, 10),
            Referrer = Text(r, 11), Headers = Text(r, 12), Kind = (ChannelKind)r.GetInt32(13), IsProtected = r.GetBoolean(14),
            ResumeAs = Text(r, 15), Key = r.GetString(16),
            Drm = r.IsDBNull(17) ? null : DrmSettings.FromJson(_secrets.Reveal(r.GetString(17))),
        },
        channelId).FirstOrDefault();

    public void SetFavourite(long playlistId, string key, bool on) => Execute(on
        ? "INSERT OR IGNORE INTO favourite(playlist_id, key, sort) VALUES($p0, $p1, (SELECT IFNULL(MAX(sort), 0) + 1 FROM favourite))"
        : "DELETE FROM favourite WHERE playlist_id=$p0 AND key=$p1", playlistId, key);

    /// <summary>Moves a favourite one place up (-1) or down (+1).</summary>
    public void MoveFavourite(long playlistId, string key, int by)
    {
        var keys = FavouriteKeys(playlistId).ToList();
        var from = keys.IndexOf(key);
        var to = from + by;
        if (from < 0 || to < 0 || to >= keys.Count) return;
        (keys[from], keys[to]) = (keys[to], keys[from]);
        using var db = Open();
        using var transaction = db.BeginTransaction();
        for (var i = 0; i < keys.Count; i++)
            Command(db, "UPDATE favourite SET sort=$p2 WHERE playlist_id=$p0 AND key=$p1", playlistId, keys[i], i).ExecuteNonQuery();
        transaction.Commit();
    }

    /// <summary>Order of the All and category lists: by name, or as the playlist has them.</summary>
    public bool SortByName { get; set; }

    /// <summary>Hours added to every programme time, for guides that are off.</summary>
    public int GuideOffsetHours { get; set; }

    private long Offset => GuideOffsetHours * 3600L;

    // ---- Backup ----

    public IReadOnlyList<string> FavouriteKeys(long playlistId) =>
        Query("SELECT key FROM favourite WHERE playlist_id=$p0 ORDER BY sort, rowid", r => r.GetString(0), playlistId);

    public IReadOnlyList<string> HiddenKeys(long playlistId) =>
        Query("SELECT key FROM hidden WHERE playlist_id=$p0", r => r.GetString(0), playlistId);

    public IReadOnlyList<string> HiddenGroupNames(long playlistId) =>
        Query("SELECT grp FROM hidden_group WHERE playlist_id=$p0", r => r.GetString(0), playlistId);

    public IReadOnlyList<(string Key, string XmltvId)> ManualMappings(long playlistId) =>
        Query("SELECT key, xmltv_id FROM epg_map WHERE playlist_id=$p0 AND manual=1", r => (r.GetString(0), r.GetString(1)), playlistId);

    /// <summary>The user's renames and moves: of a whole category (by its playlist name) or of one channel (by key).</summary>
    public IReadOnlyList<(string Source, string? Name, int? Kind)> GroupEdits(long playlistId) =>
        Query("SELECT source_grp, name, vod FROM group_edit WHERE playlist_id=$p0", Edited, playlistId);

    public IReadOnlyList<(string Source, string? Name, int? Kind)> ChannelEdits(long playlistId) =>
        Query("SELECT key, grp, vod FROM channel_edit WHERE playlist_id=$p0", Edited, playlistId);

    private static (string, string?, int?) Edited(SqliteDataReader r) =>
        (r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1), r.IsDBNull(2) ? null : r.GetInt32(2));

    /// <summary>Puts a backed-up edit back. It takes effect on channels already here and on the next import.</summary>
    public void RestoreEdit(long playlistId, bool wholeGroup, string source, string? name, int? kind) => Edit(playlistId, db => Command(db,
        wholeGroup
            ? "INSERT OR REPLACE INTO group_edit(playlist_id, source_grp, name, vod) VALUES($p0,$p1,$p2,$p3)"
            : "INSERT OR REPLACE INTO channel_edit(playlist_id, key, grp, vod) VALUES($p0,$p1,$p2,$p3)",
        playlistId, source, name, kind).ExecuteNonQuery());

    /// <summary>A guide channel chosen by hand, restored before the guide itself has been downloaded.</summary>
    public void RestoreMapping(long playlistId, string key, string xmltvId) =>
        Execute("INSERT OR REPLACE INTO epg_map(playlist_id, key, xmltv_id, manual) VALUES($p0,$p1,$p2,1)", playlistId, key, xmltvId);

    public void SetHidden(long playlistId, string key, bool on) => Flag("hidden", "key", playlistId, key, on);
    public void SetGroupHidden(long playlistId, string group, bool on) => Flag("hidden_group", "grp", playlistId, group, on);

    // A counter rather than a clock: two channels watched within the same tick still order correctly.
    public void AddHistory(long playlistId, string key) => Execute(
        """
        INSERT INTO history(playlist_id, key, watched) VALUES($p0, $p1, (SELECT IFNULL(MAX(watched), 0) + 1 FROM history))
        ON CONFLICT(playlist_id, key) DO UPDATE SET watched=excluded.watched
        """, playlistId, key);

    // ---- Programme guide ----

    public void SetGuideSettings(long playlistId, string? address, int hours)
    {
        var old = Playlists().FirstOrDefault(p => p.Id == playlistId);
        if (old is null) return;
        var value = string.IsNullOrWhiteSpace(address) ? null : address.Trim();
        Execute("UPDATE playlist SET epg_user=$p1, epg_hours=$p2 WHERE id=$p0", playlistId, value is null ? null : _secrets.Protect(value), hours);
        // A changed list is due at once. Validators are kept per address, so only new ones are downloaded in full.
        if (old.EpgOverride != value) Execute("UPDATE playlist SET epg_updated=NULL WHERE id=$p0", playlistId);
    }

    /// <summary>What the server said about this guide last time.</summary>
    public (string? ETag, DateTimeOffset? Modified) EpgValidators(long playlistId, string source) => Query(
        "SELECT etag, modified FROM epg_source WHERE playlist_id=$p0 AND key=$p1",
        r => (Text(r, 0), r.IsDBNull(1) ? (DateTimeOffset?)null : DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(1))),
        playlistId, source).FirstOrDefault();

    /// <summary>Whether the guide at <paramref name="index"/> left out channels that no earlier guide holds any more.</summary>
    public bool GuideNeedsRefetch(long playlistId, IReadOnlyList<string> sources, int index)
    {
        using var db = Open();
        var shadowed = Command(db, "SELECT shadowed FROM epg_source WHERE playlist_id=$p0 AND key=$p1", playlistId, sources[index])
            .ExecuteScalar() as string;
        if (string.IsNullOrEmpty(shadowed)) return false;
        var earlier = SourceIds(db, playlistId, sources.Take(index));
        var held = Prepare(db, $"SELECT 1 FROM programme WHERE playlist_id=$p0 AND channel=$p1 AND src IN ({In(earlier)}) LIMIT 1", 2);
        return shadowed.Split('\n').Any(channel =>
        {
            held.Parameters[0].Value = playlistId;
            held.Parameters[1].Value = channel;
            return held.ExecuteScalar() is null;
        });
    }

    private static string In(IReadOnlyList<long> ids) => ids.Count == 0 ? "NULL" : string.Join(',', ids);

    private static List<long> SourceIds(SqliteConnection db, long playlistId, IEnumerable<string> keys)
    {
        var ids = new List<long>();
        foreach (var key in keys)
            if (Command(db, "SELECT id FROM epg_source WHERE playlist_id=$p0 AND key=$p1", playlistId, key).ExecuteScalar() is long id)
                ids.Add(id);
        return ids;
    }

    /// <summary>
    /// Swaps in one guide of the playlist atomically, keeping programmes that overlap the window. A channel that an
    /// earlier guide holds is left to it; later guides give up theirs.
    /// </summary>
    /// <param name="items">What <see cref="XmltvReader"/> yields.</param>
    /// <param name="sources">The playlist's guides in order, as opaque keys.</param>
    public int ReplaceGuide(long playlistId, IEnumerable<object> items, DateTimeOffset from, DateTimeOffset to,
        string? etag = null, DateTimeOffset? modified = null, CancellationToken cancel = default,
        IReadOnlyList<string>? sources = null, int index = 0, bool reindex = true)
    {
        sources ??= [""];
        using var db = Open();
        using var transaction = db.BeginTransaction();
        Command(db, "INSERT OR IGNORE INTO epg_source(playlist_id, key) VALUES($p0,$p1)", playlistId, sources[index]).ExecuteNonQuery();
        var source = SourceIds(db, playlistId, [sources[index]])[0];
        Command(db, "DELETE FROM programme WHERE playlist_id=$p0 AND src=$p1", playlistId, source).ExecuteNonQuery();
        Command(db, "DELETE FROM epg_channel WHERE playlist_id=$p0 AND src=$p1", playlistId, source).ExecuteNonQuery();
        Command(db, "UPDATE epg_source SET shadowed='' WHERE id=$p0", source).ExecuteNonQuery(); // worked out afresh below

        var channel = Prepare(db, "INSERT OR REPLACE INTO epg_channel(playlist_id, xmltv_id, src, names, icon) VALUES($p0,$p1,$p2,$p3,$p4)", 5);
        var programme = Prepare(db, """
            INSERT INTO programme(playlist_id, channel, start, stop, title, sub_title, descr, category, episode, src)
            VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6,$p7,$p8,$p9)
            """, 10);
        long lower = from.ToUnixTimeSeconds(), upper = to.ToUnixTimeSeconds();
        var count = 0;
        var seen = 0;
        foreach (var item in items)
        {
            if (seen++ % 1000 == 0) cancel.ThrowIfCancellationRequested();
            if (item is EpgChannel c)
                Run(channel, playlistId, c.Id, source, string.Join('\n', c.Names), c.Icon);
            else if (item is Programme p && p.Start < upper && (p.Stop == 0 ? p.Start : p.Stop) > lower)
            {
                Run(programme, playlistId, p.Channel, p.Start, p.Stop, p.Title, p.SubTitle, p.Description, p.Category, p.Episode, source);
                count++;
            }
        }
        if (count == 0) throw new InvalidDataException(L.T("The guide has no programmes for the coming days."));

        // No stop time: it lasts until the next programme starts, or an hour.
        Command(db, """
            UPDATE programme SET stop=COALESCE((SELECT MIN(n.start) FROM programme n
                WHERE n.playlist_id=programme.playlist_id AND n.channel=programme.channel AND n.src=programme.src AND n.start>programme.start), start+3600)
            WHERE playlist_id=$p0 AND src=$p1 AND stop=0
            """, playlistId, source).ExecuteNonQuery();

        // The first guide with a channel wins. What a guide gives up is remembered, to fetch it again if needed.
        var earlier = SourceIds(db, playlistId, sources.Take(index));
        if (earlier.Count > 0) GiveUp(db, playlistId, source, In(earlier));
        foreach (var later in SourceIds(db, playlistId, sources.Skip(index + 1))) GiveUp(db, playlistId, later, $"{source}");
        // Guides no longer listed (or stored before there were several) give way too.
        var listed = SourceIds(db, playlistId, sources);
        Command(db, $"""
            DELETE FROM programme WHERE playlist_id=$p0 AND src NOT IN ({In(listed)})
              AND channel IN (SELECT DISTINCT channel FROM programme WHERE playlist_id=$p0 AND src=$p1)
            """, playlistId, source).ExecuteNonQuery();

        Command(db, "UPDATE epg_source SET etag=$p1, modified=$p2 WHERE id=$p0", source, etag, modified?.ToUnixTimeSeconds()).ExecuteNonQuery();
        Command(db, "UPDATE playlist SET epg_updated=$p1 WHERE id=$p0", playlistId, DateTimeOffset.UtcNow.ToUnixTimeSeconds()).ExecuteNonQuery();
        if (reindex) Command(db, RebuildSearch).ExecuteNonQuery();
        transaction.Commit();
        return count;
    }

    /// <summary>Removes from <paramref name="source"/> the channels the winners hold, and remembers them.</summary>
    private static void GiveUp(SqliteConnection db, long playlistId, long source, string winners)
    {
        var lost = new HashSet<string>(((string)Command(db, "SELECT shadowed FROM epg_source WHERE id=$p0", source).ExecuteScalar()!)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries));
        using (var reader = Command(db, $"""
            SELECT DISTINCT channel FROM programme WHERE playlist_id=$p0 AND src=$p1
              AND channel IN (SELECT DISTINCT channel FROM programme WHERE playlist_id=$p0 AND src IN ({winners}))
            """, playlistId, source).ExecuteReader())
            while (reader.Read()) lost.Add(reader.GetString(0));
        Command(db, $"""
            DELETE FROM programme WHERE playlist_id=$p0 AND src=$p1
              AND channel IN (SELECT DISTINCT channel FROM programme WHERE playlist_id=$p0 AND src IN ({winners}))
            """, playlistId, source).ExecuteNonQuery();
        Command(db, "UPDATE epg_source SET shadowed=$p1 WHERE id=$p0", source, string.Join('\n', lost)).ExecuteNonQuery();
    }

    /// <summary>
    /// Marks the guide as checked now, drops what unlisted addresses left behind if asked, and rebuilds the search
    /// index once for the whole list.
    /// </summary>
    /// <returns>Whether anything was dropped.</returns>
    public bool FinishGuide(long playlistId, IReadOnlyList<string> sources, bool removeUnlisted, bool imported)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        var removed = 0;
        if (removeUnlisted)
        {
            var listed = In(SourceIds(db, playlistId, sources));
            removed = Command(db, $"DELETE FROM programme WHERE playlist_id=$p0 AND src NOT IN ({listed})", playlistId).ExecuteNonQuery();
            removed += Command(db, $"DELETE FROM epg_channel WHERE playlist_id=$p0 AND src NOT IN ({listed})", playlistId).ExecuteNonQuery();
            Command(db, $"DELETE FROM epg_source WHERE playlist_id=$p0 AND id NOT IN ({listed})", playlistId).ExecuteNonQuery();
        }
        if (imported || removed > 0) Command(db, RebuildSearch).ExecuteNonQuery();
        Command(db, "UPDATE playlist SET epg_updated=$p1 WHERE id=$p0", playlistId, DateTimeOffset.UtcNow.ToUnixTimeSeconds()).ExecuteNonQuery();
        transaction.Commit();
        return removed > 0;
    }

    /// <summary>Recomputes automatic channel-to-guide pairs. Manual choices stay.</summary>
    /// <returns>How many channels now have a guide.</returns>
    public int Rematch(long playlistId)
    {
        var guide = Query("SELECT xmltv_id, names FROM epg_channel WHERE playlist_id=$p0",
            r => new EpgChannel(r.GetString(0), r.GetString(1).Split('\n'), null), playlistId);
        var channels = Query("SELECT key, tvg_id, tvg_name, name FROM channel WHERE playlist_id=$p0 AND series_id IS NULL",
            r => new MatchChannel(r.GetString(0), Text(r, 1), Text(r, 2), r.GetString(3)), playlistId);
        var matches = ChannelMatcher.Match(channels, guide);

        using var db = Open();
        using var transaction = db.BeginTransaction();
        Command(db, "DELETE FROM epg_map WHERE playlist_id=$p0 AND manual=0", playlistId).ExecuteNonQuery();
        var insert = Prepare(db, "INSERT OR IGNORE INTO epg_map(playlist_id, key, xmltv_id, manual) VALUES($p0,$p1,$p2,0)", 3);
        foreach (var (key, id) in matches) Run(insert, playlistId, key, id);
        // Counts list entries, as the user sees them: the same channel can appear in several groups.
        var total = (long)Command(db, """
            SELECT COUNT(*) FROM channel c JOIN epg_map m ON m.playlist_id=c.playlist_id AND m.key=c.key
            WHERE c.playlist_id=$p0 AND m.xmltv_id<>''
            """, playlistId).ExecuteScalar()!;
        transaction.Commit();
        return (int)total;
    }

    /// <param name="xmltvId">The guide channel, "" for none, or null to go back to automatic matching.</param>
    public void SetMapping(long playlistId, string key, string? xmltvId)
    {
        if (xmltvId is null)
        {
            Execute("DELETE FROM epg_map WHERE playlist_id=$p0 AND key=$p1", playlistId, key);
            Rematch(playlistId);
        }
        else Execute("INSERT OR REPLACE INTO epg_map(playlist_id, key, xmltv_id, manual) VALUES($p0,$p1,$p2,1)", playlistId, key, xmltvId);
    }

    public IReadOnlyList<GuideChannel> GuideChannels(long playlistId) => Query(
        // Two guides may both declare a channel: it is listed once.
        "SELECT xmltv_id, MIN(names) AS names FROM epg_channel WHERE playlist_id=$p0 GROUP BY xmltv_id ORDER BY names COLLATE NOCASE",
        r => new GuideChannel(r.GetString(0), r.GetString(1).Split('\n')[0] is { Length: > 0 } name ? name : r.GetString(0)),
        playlistId);

    // The channel row supplies the time shift, in hours, that the playlist asks for. It is looked up per mapped
    // channel, so one channel's programmes do not cost a pass over the whole playlist.
    private string AiringSource => $"""
        FROM (SELECT key, xmltv_id, {Offset} + IFNULL((SELECT CAST(shift * 3600 AS INTEGER) FROM channel
                  WHERE channel.playlist_id=$p0 AND channel.key=epg_map.key LIMIT 1), 0) AS shift
              FROM epg_map WHERE playlist_id=$p0) m
        JOIN programme p ON p.playlist_id=$p0 AND p.channel=m.xmltv_id
        WHERE 1
        """;

    /// <summary>What is on at the given moment, by channel key.</summary>
    public Dictionary<string, Airing> OnAir(long playlistId, DateTimeOffset at)
    {
        // Thousands of list entries share a guide channel, so programmes are read once and handed out,
        // not joined per entry.
        var mapped = Query(
            """
            SELECT m.key, m.xmltv_id, CAST(c.shift * 3600 AS INTEGER) FROM epg_map m
            JOIN channel c ON c.playlist_id=$p0 AND c.key=m.key
            WHERE m.playlist_id=$p0 AND m.xmltv_id<>''
            """,
            r => (Key: r.GetString(0), Guide: r.GetString(1), Shift: r.GetInt64(2)), playlistId);

        var result = new Dictionary<string, Airing>();
        foreach (var sameShift in mapped.GroupBy(m => m.Shift))
        {
            var shift = sameShift.Key + Offset;
            var playing = new Dictionary<string, Airing>();
            foreach (var (guide, airing) in Query(
                "SELECT channel, start, stop, title FROM programme WHERE playlist_id=$p0 AND start<=$p1 AND stop>$p1",
                r => (r.GetString(0), new Airing(DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(1) + shift),
                    DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(2) + shift), r.GetString(3))),
                playlistId, at.ToUnixTimeSeconds() - shift))
                playing[guide] = airing;

            foreach (var m in sameShift)
                if (playing.TryGetValue(m.Guide, out var airing)) result[m.Key] = airing;
        }
        return result;
    }

    /// <summary>The current and following programmes of one channel.</summary>
    public IReadOnlyList<Airing> Upcoming(long playlistId, string key, DateTimeOffset from, int limit) => Query(
        $"""
        SELECT p.start+m.shift, p.stop+m.shift, p.title, p.sub_title, p.descr, p.category, p.episode
        {AiringSource} AND m.key=$p1 AND p.stop+m.shift>$p2 ORDER BY p.start LIMIT $p3
        """,
        r => new Airing(Time(r, 0), Time(r, 1), r.GetString(2), Text(r, 3), Text(r, 4), Text(r, 5), Text(r, 6)),
        playlistId, key, from.ToUnixTimeSeconds(), limit);

    /// <summary>One channel's programmes that overlap the period, for a row of the timeline.</summary>
    public IReadOnlyList<Airing> Schedule(long playlistId, string key, DateTimeOffset from, DateTimeOffset to) => Query(
        $"""
        SELECT p.start+m.shift, p.stop+m.shift, p.title, p.sub_title, p.descr, p.category, p.episode
        {AiringSource} AND m.key=$p1 AND p.stop+m.shift>$p2 AND p.start+m.shift<$p3 ORDER BY p.start
        """,
        r => new Airing(Time(r, 0), Time(r, 1), r.GetString(2), Text(r, 3), Text(r, 4), Text(r, 5), Text(r, 6)),
        playlistId, key, from.ToUnixTimeSeconds(), to.ToUnixTimeSeconds());

    /// <summary>Titles containing words that start with each search word, soonest first; accents are ignored.</summary>
    public IReadOnlyList<ProgrammeHit> SearchProgrammes(long playlistId, string text, DateTimeOffset notEndedBy)
    {
        // Every word is quoted, so nothing the user types is read as search syntax.
        var query = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(w => $"\"{w.Replace("\"", "\"\"")}\"*"));
        if (query.Length == 0) return [];

        // In three steps, each over as little as possible: the soonest matching programmes, then one visible channel
        // for each, then that channel's details. CROSS JOIN pins the order SQLite must start from.
        return Query(
            """
            WITH hits AS MATERIALIZED (
                -- Walked in start order, so a word found everywhere stops at the limit instead of sorting everything.
                SELECT p.* FROM programme p INDEXED BY programme_by_start
                WHERE p.playlist_id=$p0 AND p.start>$p2-86400 AND p.stop>$p2
                  AND p.rowid IN (SELECT rowid FROM programme_search WHERE programme_search MATCH $p1)
                  AND EXISTS(SELECT 1 FROM epg_map m WHERE m.playlist_id=$p0 AND m.xmltv_id=p.channel)
                ORDER BY p.start LIMIT $p3
            ),
            owned AS MATERIALIZED (
                SELECT h.*, (
                    SELECT c2.id FROM epg_map m
                    CROSS JOIN channel c2 ON c2.playlist_id=$p0 AND c2.key=m.key
                    WHERE m.playlist_id=$p0 AND m.xmltv_id=h.channel
                      AND NOT EXISTS(SELECT 1 FROM hidden x WHERE x.playlist_id=$p0 AND x.key=c2.key)
                      AND NOT EXISTS(SELECT 1 FROM hidden_group g WHERE g.playlist_id=$p0 AND g.grp=c2.grp)
                    LIMIT 1) AS channel_id
                FROM hits h
            )
            SELECT c.id, c.key, c.name, CAST(c.shift * 3600 AS INTEGER), o.start, o.stop, o.title, o.sub_title,
                   o.descr, o.category, o.episode
            FROM owned o CROSS JOIN channel c ON c.id=o.channel_id
            ORDER BY o.start
            """,
            r =>
            {
                var shift = r.GetInt64(3) + Offset;
                var airing = new Airing(DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(4) + shift),
                    DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(5) + shift), r.GetString(6),
                    Text(r, 7), Text(r, 8), Text(r, 9), Text(r, 10));
                return new ProgrammeHit(r.GetInt64(0), r.GetString(1), r.GetString(2), airing);
            },
            playlistId, query, notEndedBy.ToUnixTimeSeconds() - Offset, SearchLimit);
    }

    private static DateTimeOffset Time(SqliteDataReader r, int i) => DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(i));

    private static SqliteCommand Prepare(SqliteConnection db, string sql, int parameters)
    {
        var command = db.CreateCommand();
        command.CommandText = sql;
        for (var i = 0; i < parameters; i++) command.Parameters.Add(new SqliteParameter { ParameterName = $"$p{i}" });
        return command;
    }

    private static void Run(SqliteCommand command, params object?[] values)
    {
        for (var i = 0; i < values.Length; i++) command.Parameters[i].Value = values[i] ?? DBNull.Value;
        command.ExecuteNonQuery();
    }

    public void ClearHistory() => Execute("DELETE FROM history; DELETE FROM resume");

    // ---- Reminders ----

    public IReadOnlyList<Reminder> Reminders() => Query(
        """
        SELECT r.playlist_id, r.key, r.start, r.title,
               IFNULL((SELECT name FROM channel c WHERE c.playlist_id=r.playlist_id AND c.key=r.key LIMIT 1), '')
        FROM reminder r ORDER BY r.start, r.title
        """,
        r => new Reminder(r.GetInt64(0), r.GetString(1), Time(r, 2), r.GetString(3), r.GetString(4)));

    public void AddReminder(long playlistId, string key, DateTimeOffset start, string title) => Execute(
        "INSERT OR REPLACE INTO reminder(playlist_id, key, start, title) VALUES($p0,$p1,$p2,$p3)", playlistId, key, start.ToUnixTimeSeconds(), title);

    public void RemoveReminder(long playlistId, string key, DateTimeOffset start) =>
        Execute("DELETE FROM reminder WHERE playlist_id=$p0 AND key=$p1 AND start=$p2", playlistId, key, start.ToUnixTimeSeconds());

    /// <summary>The channel with this key, hidden or not.</summary>
    public ChannelRow? Row(long playlistId, string key) => Query(
        $"""
        SELECT {RowColumns} FROM channel c
        LEFT JOIN favourite f ON f.playlist_id=c.playlist_id AND f.key=c.key
        LEFT JOIN hidden h ON h.playlist_id=c.playlist_id AND h.key=c.key
        WHERE c.playlist_id=$p0 AND c.key=$p1 LIMIT 1
        """, Row, playlistId, key).FirstOrDefault();

    // ---- Resume ----

    /// <summary>Seconds to continue from, or 0.</summary>
    public double ResumeAt(string url) =>
        Query("SELECT position FROM resume WHERE key=$p0", r => r.GetDouble(0), ResumeKey(url)).FirstOrDefault();

    /// <summary>Remembers where a recording was left. Nothing is kept for one barely started or all but finished.</summary>
    public void SaveResume(string url, double position, double duration)
    {
        var worthIt = duration >= 120 && position >= 30 && position < duration - Math.Max(60, duration * 0.05);
        if (worthIt)
            Execute("""
                INSERT INTO resume(key, position, updated) VALUES($p0, $p1, $p2)
                ON CONFLICT(key) DO UPDATE SET position=excluded.position, updated=excluded.updated
                """, ResumeKey(url), position, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        else Execute("DELETE FROM resume WHERE key=$p0", ResumeKey(url));
    }

    private static string ResumeKey(string url) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)), 0, 16);

    // ---- Categories ----

    /// <summary>Shows or hides several categories at once.</summary>
    public void SetGroupsHidden(long playlistId, IEnumerable<string> groups, bool hidden)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        foreach (var group in groups)
            Command(db, hidden
                ? "INSERT OR IGNORE INTO hidden_group(playlist_id, grp) VALUES($p0, $p1)"
                : "DELETE FROM hidden_group WHERE playlist_id=$p0 AND grp=$p1", playlistId, group).ExecuteNonQuery();
        transaction.Commit();
    }

    /// <summary>Renames a category; using another category's name merges the two.</summary>
    public void RenameGroup(long playlistId, string group, string newName)
    {
        newName = newName.Trim();
        if (newName.Length == 0 || newName == group) return;
        Edit(playlistId, db =>
        {
            var targetExists = (long)Command(db, "SELECT COUNT(*) FROM channel WHERE playlist_id=$p0 AND grp=$p1", playlistId, newName).ExecuteScalar()! > 0;
            Command(db, SourcesOf + "ON CONFLICT(playlist_id, source_grp) DO UPDATE SET name=excluded.name", playlistId, group, newName, null).ExecuteNonQuery();
            Command(db, "UPDATE channel_edit SET grp=$p2 WHERE playlist_id=$p0 AND grp=$p1", playlistId, group, newName).ExecuteNonQuery();
            // Hidden follows the name; merging into a visible category leaves that one as it was.
            if (!targetExists)
                Command(db, "UPDATE OR IGNORE hidden_group SET grp=$p2 WHERE playlist_id=$p0 AND grp=$p1", playlistId, group, newName).ExecuteNonQuery();
            Command(db, "DELETE FROM hidden_group WHERE playlist_id=$p0 AND grp=$p1", playlistId, group).ExecuteNonQuery();
        });
    }

    /// <summary>Moves a whole category to another section, replacing exceptions made for single channels in it.</summary>
    public void SetGroupKind(long playlistId, string group, ChannelKind kind) => Edit(playlistId, db =>
    {
        Command(db, "UPDATE channel_edit SET vod=NULL WHERE playlist_id=$p0 AND key IN (SELECT key FROM channel WHERE playlist_id=$p0 AND grp=$p1)",
            playlistId, group).ExecuteNonQuery();
        Command(db, SourcesOf + "ON CONFLICT(playlist_id, source_grp) DO UPDATE SET vod=excluded.vod", playlistId, group, null, (int)kind).ExecuteNonQuery();
        // channels the user moved into this category have their own row
        Command(db, "UPDATE channel_edit SET vod=$p2 WHERE playlist_id=$p0 AND grp=$p1", playlistId, group, (int)kind).ExecuteNonQuery();
    });

    public void MoveChannel(long playlistId, string key, string group) => Edit(playlistId, db => Command(db,
        "INSERT INTO channel_edit(playlist_id, key, grp) VALUES($p0,$p1,$p2) ON CONFLICT(playlist_id, key) DO UPDATE SET grp=excluded.grp",
        playlistId, key, group.Trim()).ExecuteNonQuery());

    public void SetChannelKind(long playlistId, string key, ChannelKind kind) => Edit(playlistId, db => Command(db,
        "INSERT INTO channel_edit(playlist_id, key, vod) VALUES($p0,$p1,$p2) ON CONFLICT(playlist_id, key) DO UPDATE SET vod=excluded.vod",
        playlistId, key, (int)kind).ExecuteNonQuery());

    public void ResetChannel(long playlistId, string key) => Edit(playlistId, db =>
        Command(db, "DELETE FROM channel_edit WHERE playlist_id=$p0 AND key=$p1", playlistId, key).ExecuteNonQuery());

    /// <summary>Back to the playlist's own categories. What is hidden or favourite is not touched.</summary>
    public void ResetCategories(long playlistId) => Edit(playlistId, db =>
        Command(db, "DELETE FROM group_edit WHERE playlist_id=$p0; DELETE FROM channel_edit WHERE playlist_id=$p0", playlistId).ExecuteNonQuery());

    // The playlist groups whose channels are currently shown under $p1, as new group_edit rows with name $p2, vod $p3.
    private const string SourcesOf = """
        INSERT INTO group_edit(playlist_id, source_grp, name, vod)
        SELECT DISTINCT $p0, c.source_grp, $p2, $p3 FROM channel c
        WHERE c.playlist_id=$p0 AND c.grp=$p1
          AND NOT EXISTS(SELECT 1 FROM channel_edit x WHERE x.playlist_id=$p0 AND x.key=c.key AND x.grp IS NOT NULL)
        """ + " ";

    private void Edit(long playlistId, Action<SqliteConnection> change)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        change(db);
        ApplyEdits(db, playlistId);
        transaction.Commit();
    }

    // For rows that were not read as recordings when stored. Every series query asks for vod=1, so a row that leaves
    // VOD may keep its names. Xtream rows are left alone: films have resume_as, shows a series_id.
    private static string GroupEpisodes(string where) => $"""
        UPDATE channel SET series=ep_show(name), season=ep_season(name), episode=ep_number(name)
        WHERE {where} AND series_id IS NULL AND resume_as IS NULL
        """;

    private static void ApplyEdits(SqliteConnection db, long playlistId) => Command(db, """
        UPDATE channel SET grp=source_grp, vod=detected_vod WHERE playlist_id=$p0 AND (grp<>source_grp OR vod<>detected_vod);
        UPDATE channel SET grp=COALESCE(e.name, channel.grp), vod=COALESCE(e.vod, channel.vod) FROM group_edit e
            WHERE channel.playlist_id=$p0 AND e.playlist_id=$p0 AND e.source_grp=channel.source_grp;
        UPDATE channel SET grp=COALESCE(e.grp, channel.grp), vod=COALESCE(e.vod, channel.vod) FROM channel_edit e
            WHERE channel.playlist_id=$p0 AND e.playlist_id=$p0 AND e.key=channel.key;
        """ + GroupEpisodes("playlist_id=$p0 AND vod=1 AND detected_vod<>1"), playlistId).ExecuteNonQuery(); // moved into VOD

    private void Flag(string table, string column, long playlistId, string value, bool on) => Execute(on
        ? $"INSERT OR IGNORE INTO {table}(playlist_id, {column}) VALUES($p0, $p1)"
        : $"DELETE FROM {table} WHERE playlist_id=$p0 AND {column}=$p1", playlistId, value);

    private static string Key(ChannelEntry c) => c.Key ??
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{c.TvgId}\n{c.Url}")), 0, 16);

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        db.CreateFunction("resume_key", (string url) => ResumeKey(url), isDeterministic: true);
        db.CreateFunction("fold", (string? text) => text is null ? null : TextFold.Fold(text), isDeterministic: true);
        db.CreateFunction("ep_show", (string name) => EpisodeName.Parse(name)?.Show, isDeterministic: true);
        db.CreateFunction("ep_season", (string name) => EpisodeName.Parse(name)?.Season, isDeterministic: true);
        db.CreateFunction("ep_number", (string name) => EpisodeName.Parse(name)?.Episode, isDeterministic: true);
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
