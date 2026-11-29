using System.Globalization;
using System.Text;
using QuackTV.Core.Epg;
using QuackTV.Core.Playlists;
using QuackTV.Core.Settings;
using QuackTV.Core.Storage;

namespace QuackTV.Tests;

public sealed class MultiGuideTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("quacktv-multi-").FullName;
    private readonly Library _library;
    private readonly PlaylistService _playlists;
    private readonly EpgService _epg;
    private readonly DateTimeOffset _now = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    private readonly Dictionary<string, (int Status, string Guide, string ETag)> _guides = [];
    private readonly WebFake _web;

    public MultiGuideTests()
    {
        _library = new Library(Path.Combine(_dir, "test.db"));
        var http = PlaylistService.CreateHttpClient();
        _playlists = new PlaylistService(_library, http, _dir);
        _epg = new EpgService(_library, http, _dir);
        _web = new WebFake(path => _guides.TryGetValue(path, out var g) ? (g.Status, Encoding.UTF8.GetBytes(g.Guide), g.ETag) : (404, [], null));
    }

    public void Dispose()
    {
        _web.Dispose();
        TestFolder.Delete(_dir);
    }

    private string Time(double hours) => _now.AddHours(hours).ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + " +0000";

    /// <summary>Each channel gets a programme on air now, titled "label channel".</summary>
    private void Serve(string path, string label, string etag, params string[] channels) => _guides[path] = (200,
        "<tv>" + string.Concat(channels.Select(c => $"<channel id=\"{c}\"><display-name>{c}</display-name></channel>"))
        + string.Concat(channels.Select(c => $"<programme channel=\"{c}\" start=\"{Time(-1)}\" stop=\"{Time(1)}\"><title>{label} {c}</title></programme>"))
        + "</tv>", etag);

    private async Task<long> Playlist(string guides, string header = "")
    {
        var list = Path.Combine(_dir, "list.m3u");
        File.WriteAllText(list, $"#EXTM3U {header}\n" + string.Concat(new[] { "a", "b", "c" }.Select(c => $"#EXTINF:-1 tvg-id=\"{c}\",{c}\nhttp://host/{c}\n")));
        var id = _library.AddPlaylist("A", list, 0);
        if (guides.Length > 0) _library.SetGuideSettings(id, guides, 12);
        await _playlists.RefreshAsync(id);
        return id;
    }

    /// <summary>"a=One a, b=Two b" for what is on now.</summary>
    private string OnAir(long id)
    {
        var onAir = _library.OnAir(id, _now);
        return string.Join(", ", _library.Channels(id, ChannelFilter.All, null)
            .Where(c => onAir.ContainsKey(c.Key)).Select(c => $"{c.Name}={onAir[c.Key].Title}"));
    }

    private string Two => $"{_web.Address}/1\n{_web.Address}/2";

    [Fact]
    public async Task The_first_guide_with_a_channel_wins()
    {
        Serve("/1", "One", "\"1\"", "a");
        Serve("/2", "Two", "\"2\"", "a", "b");
        var id = await Playlist(Two);

        var result = await _epg.RefreshAsync(id);

        Assert.Equal("a=One a, b=Two b", OnAir(id));
        var a = _library.Channels(id, ChannelFilter.All, null).Single(c => c.Name == "a").Key;
        Assert.Equal(["One a"], _library.Upcoming(id, a, _now, 9).Select(p => p.Title));
        Assert.Empty(result.Failures);
        Assert.Equal(["a", "b"], _library.GuideChannels(id).Select(c => c.Id));
        Assert.Empty(_library.SearchProgrammes(id, "Two a", _now));
        Assert.Single(_library.SearchProgrammes(id, "Two b", _now));
    }

    [Fact]
    public async Task Unchanged_guides_keep_their_data_and_a_dropped_channel_is_taken_over()
    {
        Serve("/1", "One", "\"1\"", "a", "c");
        Serve("/2", "Two", "\"2\"", "a", "b");
        var id = await Playlist(Two);
        await _epg.RefreshAsync(id);

        Assert.True((await _epg.RefreshAsync(id)).NotModified);
        Assert.Equal("a=One a, b=Two b, c=One c", OnAir(id));

        // The first guide stops carrying "a": the second has to be fetched again although it has not changed.
        Serve("/1", "New", "\"1b\"", "c");
        _web.Requests.Clear();
        await _epg.RefreshAsync(id);

        Assert.Equal("a=Two a, b=Two b, c=New c", OnAir(id));
        Assert.Equal(["/1", "/2"], _web.Requests);

        // Once only.
        _web.Requests.Clear();
        await _epg.RefreshAsync(id);
        Assert.Equal(["/1 304", "/2 304"], _web.Requests);

        // And takes it back.
        Serve("/1", "Back", "\"1c\"", "a", "c");
        _web.Requests.Clear();
        await _epg.RefreshAsync(id);

        Assert.Equal("a=Back a, b=Two b, c=Back c", OnAir(id));
        Assert.Equal(["/1", "/2 304"], _web.Requests);
    }

    [Fact]
    public async Task A_failing_guide_keeps_what_it_gave_and_is_named()
    {
        Serve("/1", "One", "\"1\"", "a");
        Serve("/2", "Two", "\"2\"", "b");
        var id = await Playlist(Two);
        await _epg.RefreshAsync(id);

        _guides["/1"] = (500, "", "\"x\"");
        Serve("/2", "Newer", "\"2b\"", "b");
        var result = await _epg.RefreshAsync(id);

        Assert.Equal("a=One a, b=Newer b", OnAir(id));
        var failure = Assert.Single(result.Failures);
        Assert.Equal(1, failure.Position);
        Assert.Contains("500", failure.Message);
        Assert.DoesNotContain("127.0.0.1", failure.Message);

        _guides["/2"] = (200, "<tv></tv>", "\"2c\""); // nothing in it: keeps the stored one too
        var error = await Assert.ThrowsAnyAsync<Exception>(() => _epg.RefreshAsync(id));
        Assert.Contains("500", error.Message);
        Assert.Equal("a=One a, b=Newer b", OnAir(id));
    }

    [Fact]
    public async Task Changing_the_order_changes_the_winner_and_a_removed_guide_goes()
    {
        Serve("/1", "One", "\"1\"", "a", "c");
        Serve("/2", "Two", "\"2\"", "a", "b");
        var id = await Playlist(Two);
        await _epg.RefreshAsync(id);

        _library.SetGuideSettings(id, $"{_web.Address}/2\n{_web.Address}/1", 12);
        await _epg.RefreshAsync(id);
        Assert.Equal("a=Two a, b=Two b, c=One c", OnAir(id));

        _library.SetGuideSettings(id, $"{_web.Address}/1", 12);
        await _epg.RefreshAsync(id);
        Assert.Equal("a=One a, c=One c", OnAir(id));
        Assert.Equal(["a", "c"], _library.GuideChannels(id).Select(c => c.Id));
    }

    [Fact]
    public async Task A_new_address_that_fails_leaves_the_old_guide()
    {
        Serve("/1", "One", "\"1\"", "a");
        var id = await Playlist($"{_web.Address}/1");
        await _epg.RefreshAsync(id);

        _library.SetGuideSettings(id, $"{_web.Address}/missing", 12);
        await Assert.ThrowsAnyAsync<Exception>(() => _epg.RefreshAsync(id));

        Assert.Equal("a=One a", OnAir(id));
    }

    [Fact]
    public async Task The_playlist_header_may_list_several_guides()
    {
        Serve("/1?ids=1,2", "One", "\"1\"", "a");
        Serve("/2", "Two", "\"2\"", "b");
        var id = await Playlist("", $"url-tvg=\"C:\\secret.xml,{_web.Address}/1?ids=1,2, {_web.Address}/2\"");

        Assert.Equal([$"{_web.Address}/1?ids=1,2", $"{_web.Address}/2"], EpgService.Sources(_library.Playlists()[0]));
        await _epg.RefreshAsync(id);
        Assert.Equal("a=One a, b=Two b", OnAir(id));
    }

    [Fact]
    public void A_backup_carries_several_guides_and_drops_only_what_is_not_a_web_address()
    {
        var id = _library.AddPlaylist("A", "http://host/list", 0);
        _library.SetGuideSettings(id, "http://a/1.xml\nhttps://b/2.xml.xz", 6);
        var json = Backup.Export(_library, new AppSettings(), includeAddresses: true);
        _library.RemovePlaylist(id);

        Backup.Import(_library, new AppSettings(), json);
        Assert.Equal("http://a/1.xml\nhttps://b/2.xml.xz", _library.Playlists().Single().EpgOverride);
        _library.RemovePlaylist(_library.Playlists().Single().Id);

        Backup.Import(_library, new AppSettings(), json.Replace("https://b/2.xml.xz", "content://x/2"));
        Assert.Equal("http://a/1.xml", _library.Playlists().Single().EpgOverride);
    }
}
