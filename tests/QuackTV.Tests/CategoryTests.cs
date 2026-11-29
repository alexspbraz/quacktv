using System.Text;
using Microsoft.Data.Sqlite;
using QuackTV.Core.Playback;
using QuackTV.Core.Playlists;
using QuackTV.Core.Storage;

namespace QuackTV.Tests;

public sealed class CategoryTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("quacktv-cat-").FullName;
    private readonly Library _library;
    private long _id;

    public CategoryTests()
    {
        _library = new Library(Path.Combine(_dir, "t.db"));
        _id = _library.AddPlaylist("A", @"C:\a.m3u", 0);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, recursive: true);
    }

    private static ChannelEntry Channel(string name, string group, bool vod = false) =>
        new(name, $"http://h/{name}") { Group = group, Kind = vod ? ChannelKind.Vod : ChannelKind.Live };

    private void Load(params ChannelEntry[] channels) => _library.ReplaceChannels(_id, channels, () => null);

    private string[] Names(Section section = Section.All, ChannelFilter? filter = null) =>
        _library.Channels(_id, filter ?? ChannelFilter.All, null, section).Select(c => c.Name).ToArray();

    private (string, int)[] Groups(Section section = Section.All) =>
        _library.Groups(_id, section).Select(g => (g.Name, g.Count)).ToArray();

    private ChannelRow Row(string name) => _library.Channels(_id, ChannelFilter.All, null).Single(c => c.Name == name);

    [Theory]
    [InlineData("-1", "", "http://h/live/u/p/1.ts", false)]
    [InlineData("-1", "", "http://h/stream.m3u8", false)]
    [InlineData("0", "", "http://h/1", false)]
    [InlineData("-1", "", "http://h/movie/u/p/1.m3u8", true)]
    [InlineData("-1", "", "http://h/series/u/p/1", true)]
    [InlineData("-1", "", "http://h/films/a.mkv?t=1", true)]
    [InlineData("5400", "", "http://h/1", true)]
    [InlineData("-1", "media=\"true\"", "http://h/ep.m3u8", true)]
    [InlineData("-1", "tvg-type=\"movie\"", "http://h/1", true)]
    [InlineData("-1", "group-title=\"Movies\"", "http://h/channel.m3u8", false)] // a live film channel
    public void Tells_recordings_from_live_channels(string duration, string attributes, string url, bool vod)
    {
        var text = $"#EXTINF:{duration} {attributes},A\n{url}\n";
        var parser = new M3uParser(UrlSource.RemotePlaylist, new Uri("http://h/list.m3u"));

        Assert.Equal(vod ? ChannelKind.Vod : ChannelKind.Live, parser.Parse(new MemoryStream(Encoding.UTF8.GetBytes(text))).Single().Kind);
    }

    [Theory]
    [InlineData("radio=\"true\"", "http://h/radio.m3u8")]
    [InlineData("radio=\"true\" media=\"true\"", "http://h/radio.m3u8")]
    [InlineData("tvg-type=\"music\"", "http://h/1")]
    [InlineData("", "http://h/live/stream.mp3?x=1")]
    [InlineData("", "http://h/song.flac")]
    public void Recognises_radio_and_music(string attributes, string url)
    {
        var parser = new M3uParser(UrlSource.RemotePlaylist, new Uri("http://h/list.m3u"));
        var text = $"#EXTINF:-1 {attributes},A\n{url}\n";

        Assert.Equal(ChannelKind.Radio, parser.Parse(new MemoryStream(Encoding.UTF8.GetBytes(text))).Single().Kind);
    }

    [Fact]
    public void Radio_is_listed_apart_and_only_visible_types_are_reported()
    {
        Load(Channel("news", "TV"), Channel("fm", "Radios") with { Kind = ChannelKind.Radio }, Channel("film", "Films", vod: true));

        Assert.Equal(["fm"], Names(Section.Radio));
        Assert.Equal([("Radios", 1)], Groups(Section.Radio));
        Assert.Equal([ChannelKind.Live, ChannelKind.Vod, ChannelKind.Radio], _library.Kinds(_id).Order());

        _library.SetGroupsHidden(_id, ["Radios"], true);
        _library.SetHidden(_id, Row("film").Key, true);
        Assert.Equal([ChannelKind.Live], _library.Kinds(_id));

        _library.SetGroupKind(_id, "TV", ChannelKind.Radio);
        Assert.Equal([ChannelKind.Radio], _library.Kinds(_id));
    }

    [Theory]
    [InlineData("#KODIPROP:inputstream.adaptive.license_type=clearkey", true)]
    [InlineData("#KODIPROP:inputstream.adaptive.drm_legacy=org.w3.clearkey|a:b", true)]
    [InlineData("#KODIPROP:inputstream.adaptive.manifest_type=mpd", false)]
    public void Notices_protected_channels(string line, bool expected)
    {
        var parser = new M3uParser(UrlSource.RemotePlaylist, new Uri("http://h/list.m3u"));
        var text = $"#EXTINF:-1,A\n{line}\nhttp://h/a.mpd\n#EXTINF:-1,B\nhttp://h/b\n";

        var channels = parser.Parse(new MemoryStream(Encoding.UTF8.GetBytes(text))).ToList();

        Assert.Equal((expected, false), (channels[0].IsProtected, channels[1].IsProtected));
        Load([.. channels]);
        Assert.Equal(expected, Row("A").Protected);
        Assert.Equal(expected, _library.Get(Row("A").Id)!.IsProtected);
    }

    [Fact]
    public void Live_and_vod_are_listed_apart()
    {
        Load(Channel("news", "TV"), Channel("film", "Films", vod: true), Channel("sport", "TV"));

        Assert.Equal(["news", "sport"], Names(Section.Live));
        Assert.Equal(["film"], Names(Section.Vod));
        Assert.Equal(["news", "film", "sport"], Names());
        Assert.Equal([("TV", 2)], Groups(Section.Live));
        Assert.Equal([("Films", 1)], Groups(Section.Vod));
        Assert.Equal(ChannelKind.Vod, _library.Get(Row("film").Id)!.Kind);
    }

    [Fact]
    public void Renaming_a_category_survives_a_refresh_and_takes_new_channels_with_it()
    {
        Load(Channel("a", "UK| NEWS"), Channel("b", "Other"));

        _library.RenameGroup(_id, "UK| NEWS", "News");
        Load(Channel("a", "UK| NEWS"), Channel("c", "UK| NEWS"), Channel("b", "Other"));

        Assert.Equal([("News", 2), ("Other", 1)], Groups());
        _library.RenameGroup(_id, "News", "Headlines"); // renaming a renamed one
        Assert.Equal([("Headlines", 2), ("Other", 1)], Groups());
    }

    [Fact]
    public void Renaming_onto_an_existing_category_merges_them()
    {
        Load(Channel("a", "News HD"), Channel("b", "News"));

        _library.RenameGroup(_id, "News HD", "News");

        Assert.Equal([("News", 2)], Groups());
    }

    [Fact]
    public void Hidden_categories_stay_hidden_through_rename_and_refresh_and_can_come_back()
    {
        Load(Channel("a", "Shopping"), Channel("b", "News"), Channel("c", "Radio"));

        _library.SetGroupsHidden(_id, ["Shopping", "Radio"], true);
        _library.RenameGroup(_id, "Shopping", "Teleshopping");
        Load(Channel("a", "Shopping"), Channel("b", "News"), Channel("c", "Radio"));

        Assert.Equal(["b"], Names());
        Assert.Equal([("Teleshopping", true), ("News", false), ("Radio", true)],
            _library.Groups(_id).Select(g => (g.Name, g.Hidden)));
        _library.SetGroupsHidden(_id, ["Teleshopping"], false);
        Assert.Equal(["a", "b"], Names());
    }

    [Fact]
    public void A_category_or_one_channel_can_be_moved_between_live_and_vod()
    {
        Load(Channel("a", "Shows"), Channel("b", "Shows"), Channel("c", "News"));

        _library.SetGroupKind(_id, "Shows", ChannelKind.Vod);
        _library.SetChannelKind(_id, Row("c").Key, ChannelKind.Vod);
        Load(Channel("a", "Shows"), Channel("b", "Shows"), Channel("c", "News"), Channel("d", "Shows"));

        Assert.Equal(["a", "b", "c", "d"], Names(Section.Vod));
        _library.SetChannelKind(_id, Row("a").Key, ChannelKind.Live); // one channel against its category
        Assert.Equal(["a"], Names(Section.Live));
        _library.SetGroupKind(_id, "Shows", ChannelKind.Live); // the whole category again, exceptions forgotten
        Assert.Equal(["a", "b", "d"], Names(Section.Live));
    }

    [Fact]
    public void A_channel_can_be_moved_to_another_category_and_put_back()
    {
        Load(Channel("a", "Mixed"), Channel("b", "Mixed"));

        _library.MoveChannel(_id, Row("a").Key, "My picks");
        Load(Channel("a", "Mixed"), Channel("b", "Mixed"));

        Assert.Equal([("My picks", 1), ("Mixed", 1)], Groups());
        _library.RenameGroup(_id, "My picks", "Best");
        Assert.Equal("Best", Row("a").Group);
        _library.ResetChannel(_id, Row("a").Key);
        Assert.Equal([("Mixed", 2)], Groups());
    }

    [Fact]
    public void Reset_brings_back_the_playlists_own_categories()
    {
        Load(Channel("a", "One"), Channel("b", "Two", vod: true));
        _library.RenameGroup(_id, "One", "Renamed");
        _library.SetGroupKind(_id, "Two", ChannelKind.Live);

        _library.ResetCategories(_id);

        Assert.Equal([("One", 1), ("Two", 1)], Groups());
        Assert.Equal(["b"], Names(Section.Vod));
    }

    [Theory]
    [InlineData("http://h/movie/u/p/1", false, false)] // a film that ended is not started again
    [InlineData("http://h/movie/u/p/1", true, true)]
    public void A_recording_is_only_retried_when_it_breaks(string url, bool failed, bool expected) =>
        Assert.Equal(expected, ReconnectPolicy.Applies(url, failed, vod: true));
}
