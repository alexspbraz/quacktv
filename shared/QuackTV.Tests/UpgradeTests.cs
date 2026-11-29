using Microsoft.Data.Sqlite;
using QuackTV.Core.Storage;

namespace QuackTV.Tests;

/// <summary>
/// fixtures/schema6.db was written by the released 1.0.0 library code. Its sealed values were replaced by text no
/// account can open.
/// </summary>
public sealed class UpgradeTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("quacktv-upgrade-").FullName;
    private readonly DateTimeOffset _at = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);

    public void Dispose() => TestFolder.Delete(_dir);

    private Library Open(out string path)
    {
        path = Path.Combine(_dir, "quacktv.db");
        File.Copy(Path.Combine(SharedData.Root, "shared", "QuackTV.Tests", "fixtures", "schema6.db"), path);
        return new Library(path);
    }

    private static object? Scalar(string path, string sql)
    {
        using var db = new SqliteConnection($"Data Source={path}");
        db.Open();
        var command = db.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    [Fact]
    public void A_schema_6_library_keeps_everything()
    {
        var library = Open(out var path);

        var playlist = library.Playlists().Single();
        var id = playlist.Id;
        Assert.Equal("Old playlist", playlist.Name);
        Assert.Equal(["Old Show S01E02"], library.Channels(id, ChannelFilter.Favourites, null).Select(c => c.Name));
        Assert.Equal(["Hidden one", "Radio S01E01"], library.Channels(id, ChannelFilter.Hidden, null).Select(c => c.Name));
        Assert.Equal(["News"], library.Channels(id, ChannelFilter.Recent, null).Select(c => c.Name));
        Assert.Equal(["A Film"], library.Channels(id, ChannelFilter.Continue, null).Select(c => c.Name));
        var film = library.Channels(id, ChannelFilter.All, "A Film").Single();
        Assert.Equal("Movies", film.Group);
        var news = library.Channels(id, ChannelFilter.All, "News").Single().Key;
        Assert.Equal("Kept programme", library.OnAir(id, _at)[news].Title);
        Assert.Equal(film.Key, library.ManualMappings(id).Single().Key);
        Assert.Equal(["news.old"], library.GuideChannels(id).Select(c => c.Id));
        Assert.Single(library.SearchProgrammes(id, "kept", _at));

        // Episodes already stored are grouped without waiting for a refresh; radio never is.
        var show = library.Shows(id, null).Single();
        Assert.Equal("Old Show", show.Name);
        Assert.Equal(["Season 1"], library.Seasons(id, show).Select(s => s.Name));
        Assert.Equal(["Old Show S01E02"], library.Episodes(id, show, 1).Select(c => c.Name));

        SqliteConnection.ClearAllPools();
        Assert.Equal(2L, Scalar(path, "SELECT episode FROM channel WHERE series='Old Show'"));
        Assert.Equal(1L, Scalar(path, "SELECT COUNT(*) FROM channel WHERE series IS NOT NULL"));
        Assert.Empty(library.Reminders());
        Assert.Equal(7L, Scalar(path, "PRAGMA user_version"));
        Assert.Null(Scalar(path, "PRAGMA foreign_key_check"));
        Assert.Equal("ok", Scalar(path, "PRAGMA integrity_check"));
    }
}
