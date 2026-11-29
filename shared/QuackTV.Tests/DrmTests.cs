using QuackTV.Core.Playback;
using QuackTV.Core.Playlists;
using QuackTV.Core.Storage;

namespace QuackTV.Tests;

public class DrmTests
{
    [Theory]
    [InlineData("widevine", "https://host/license", "Authorization: Bearer x", true)]
    [InlineData("playready", "https://host/license", "", true)]
    [InlineData("clearkey", "https://host/license", "", false)]
    [InlineData("widevine", "http://host/license", "", false)]
    [InlineData("widevine", "abc:def", "", false)]
    [InlineData("widevine", "https://host/license", "no colon here", false)]
    [InlineData("widevine", "https://host/license", "Bad Name: x", false)]
    public void Settings_are_checked(string system, string license, string headers, bool good) =>
        Assert.Equal(good, new DrmSettings(system, license, headers).Problem() is null);

    [Theory]
    [InlineData("http://host/a.ts", false, false)]
    [InlineData("https://host/a.m3u8", true, true)]
    [InlineData("https://host/a.MPD?token=1", false, true)]
    public void Only_protected_or_dash_channels_use_the_protected_player(string url, bool marked, bool expected) =>
        Assert.Equal(expected, DrmSettings.Handles(new ChannelEntry("a", url) { IsProtected = marked }));

    [Fact]
    public void Settings_are_stored_sealed_and_come_back_with_the_channel()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var library = new Library(Path.Combine(dir, "db"));
        var id = library.AddPlaylist("p", "https://host/list.m3u", 0);
        library.ReplaceChannels(id, [new ChannelEntry("a", "https://host/a.mpd")], () => null);
        var channel = library.Channels(id, ChannelFilter.All, null).Single();
        Assert.Null(library.Get(channel.Id)!.Drm);

        var drm = new DrmSettings("widevine", "https://license.example/get", "X-Token: very-secret-value");
        library.SetDrm(id, drm);

        Assert.Equal(drm, library.Drm(id));
        Assert.Equal(drm, library.Get(channel.Id)!.Drm);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var stored = string.Concat(Directory.GetFiles(dir, "db*").Select(f => System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(f))));
        Assert.DoesNotContain("very-secret-value", stored);
        Assert.DoesNotContain("license.example", stored);

        library.SetDrm(id, null);
        Assert.Null(library.Get(channel.Id)!.Drm);
    }
}
