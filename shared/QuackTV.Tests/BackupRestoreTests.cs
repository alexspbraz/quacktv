using QuackTV.Core.Settings;
using QuackTV.Core.Storage;

namespace QuackTV.Tests;

public class BackupRestoreTests
{
    private static Library Fresh() => new(Path.Combine(Directory.CreateTempSubdirectory().FullName, "db"));

    private static string BackupWithoutAddresses()
    {
        var library = Fresh();
        var id = library.AddPlaylist("My TV", "https://host/list.m3u", 24);
        library.SetFavourite(id, "AABB", true);
        library.SetHidden(id, "CCDD", true);
        return Backup.Export(library, new AppSettings(), includeAddresses: false);
    }

    [Fact]
    public void Without_addresses_it_restores_onto_the_playlist_of_the_same_name()
    {
        var target = Fresh();
        var id = target.AddPlaylist("my tv", "https://other/list.m3u", 24);

        var touched = Backup.Import(target, new AppSettings(), BackupWithoutAddresses(), out var updated, out var skipped);

        Assert.Equal([id], touched);
        Assert.Equal((1, 0), (updated, skipped));
        Assert.Equal(["AABB"], target.FavouriteKeys(id));
        Assert.Equal(["CCDD"], target.HiddenKeys(id));
        Assert.Equal("https://other/list.m3u", Assert.Single(target.Playlists()).Source);
    }

    [Fact]
    public void Without_addresses_or_a_playlist_to_match_it_says_what_was_left_out()
    {
        var target = Fresh();

        var touched = Backup.Import(target, new AppSettings(), BackupWithoutAddresses(), out var updated, out var skipped);

        Assert.Empty(touched);
        Assert.Equal((0, 1), (updated, skipped));
        Assert.Empty(target.Playlists());
    }
}
