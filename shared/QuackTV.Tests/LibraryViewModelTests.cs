using System.IO;
using Microsoft.Data.Sqlite;
using QuackTV.Core.ViewModels;
using QuackTV.Core.Epg;
using QuackTV.Core.Playlists;
using QuackTV.Core.Storage;

namespace QuackTV.Tests;

public sealed class LibraryViewModelTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("quacktv-vm-").FullName;
    private readonly Library _library;
    private readonly LibraryViewModel _model;
    private readonly List<ChannelEntry> _played = [];

    public LibraryViewModelTests()
    {
        _library = new Library(Path.Combine(_dir, "test.db"));
        var http = PlaylistService.CreateHttpClient();
        _model = new LibraryViewModel(_library, new PlaylistService(_library, http, _dir), new EpgService(_library, http, _dir), _played.Add);
    }

    public void Dispose()
    {
        _model.HistorySaved.Wait(TimeSpan.FromSeconds(10));
        TestFolder.Delete(_dir);
    }

    private string WriteList(string name, params string[] channels)
    {
        var path = Path.Combine(_dir, name + ".m3u");
        File.WriteAllText(path, string.Concat(channels.Select(c => $"#EXTINF:-1 group-title=\"G\",{c}\nhttp://host/{c}\n")));
        return path;
    }

    private string[] Shown => _model.Channels.Select(c => c.Name).ToArray();

    // Filter and playlist setters load in the background.
    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(20);
        Assert.True(condition());
    }

    private void Select(FilterKind kind) => _model.SelectedFilter = _model.Filters.First(f => f.Filter.Kind == kind);

    [Fact]
    public async Task Last_channel_goes_back_to_the_one_before_and_then_returns()
    {
        await _model.OpenPlaylistFileAsync(WriteList("tv", "one", "two", "three"));
        await Until(() => Shown.Length == 3);
        ChannelRow Row(string name) => _model.Channels.Single(c => c.Name == name);

        await _model.PlayLastChannelAsync(); // nothing before: nothing happens
        _model.Play(Row("one"));
        _model.Play(Row("two"));
        _model.Play(Row("two")); // the same one again is not a change

        await _model.PlayLastChannelAsync();
        await _model.PlayLastChannelAsync();

        Assert.Equal(["one", "two", "two", "one", "two"], _played.Select(c => c.Name));
    }

    [Fact]
    public async Task Opening_a_playlist_file_adds_it_once_and_reloads_it_without_losing_settings()
    {
        var path = WriteList("tv", "one");
        await _model.OpenPlaylistFileAsync(path);
        var added = Assert.Single(_model.Playlists);
        await _model.SaveAsync(added.Id, "My TV", path, 12);

        WriteList("tv", "one", "two");
        await _model.OpenPlaylistFileAsync(path);

        var playlist = Assert.Single(_model.Playlists);
        Assert.Equal(("My TV", 12), (playlist.Name, playlist.RefreshHours));
        Assert.Equal(["one", "two"], Shown);
    }

    [Fact]
    public async Task Favourite_hide_and_play_update_the_list()
    {
        await _model.OpenPlaylistFileAsync(WriteList("tv", "one", "two"));

        await _model.ToggleFavouriteAsync(_model.Channels[1]);
        await _model.ToggleHiddenAsync(_model.Channels[0]);
        Assert.Equal(["two"], Shown);
        Select(FilterKind.Favourites);
        await Until(() => Shown.SequenceEqual(["two"]));

        _model.Play(_model.Channels[0]);
        Assert.Equal("http://host/two", Assert.Single(_played).Url);

        await _model.SetGroupHiddenAsync("G", true);
        Assert.Empty(Shown);
        Assert.DoesNotContain(_model.Filters, f => f.Label == "G");
        Select(FilterKind.Hidden);
        await Until(() => Shown.Length == 2);
    }

    [Fact]
    public async Task The_guide_shows_on_rows_and_in_the_upcoming_list()
    {
        string At(int hours) => DateTimeOffset.UtcNow.AddHours(hours).ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture) + " +0000";
        var guide = Path.Combine(_dir, "guide.xml");
        File.WriteAllText(guide, $"<tv><channel id=\"g1\"><display-name>one</display-name></channel>"
            + $"<programme channel=\"g1\" start=\"{At(-1)}\" stop=\"{At(1)}\"><title>On now</title></programme>"
            + $"<programme channel=\"g1\" start=\"{At(1)}\" stop=\"{At(2)}\"><title>Later</title></programme></tv>");

        await _model.SaveAsync(null, "tv", WriteList("tv", "one", "two"), 0, guide, 12);
        await Until(() => _model.Channels.Count == 2 && _model.Channels[0].Now is not null);

        Assert.Equal("On now", _model.Channels[0].Now!.Title);
        Assert.Null(_model.Channels[1].Now);
        _model.SelectedChannel = _model.Channels[0];
        await Until(() => _model.Upcoming.Count == 2);
        Assert.Equal("On now", _model.SelectedProgramme!.Title);

        await _model.SetMappingAsync(_model.Channels[1], "g1");
        Assert.Equal("On now", _model.Channels[1].Now!.Title);
    }

    [Fact]
    public async Task Zapping_wraps_round_and_numbers_prefer_the_playlists_own()
    {
        var path = Path.Combine(_dir, "numbers.m3u");
        File.WriteAllText(path, "#EXTINF:-1 tvg-chno=\"7\",seven\nhttp://host/7\n#EXTINF:-1,plain\nhttp://host/p\n#EXTINF:-1 tvg-chno=\"2\",two\nhttp://host/2\n");
        await _model.OpenPlaylistFileAsync(path);
        string Last() => _played[^1].Name;

        _model.Zap(1);
        Assert.Equal("seven", Last());
        _model.Zap(-1);
        Assert.Equal("two", Last());
        _model.Zap(1);
        Assert.Equal("seven", Last());
        Assert.Equal("seven", _model.SelectedChannel!.Name);

        _model.TypeDigit(2);
        _model.PlayNumber();
        Assert.Equal("two", Last()); // its tvg-chno, although "plain" is second in the list
        _model.TypeDigit(1);
        _model.PlayNumber();
        Assert.Equal("seven", Last()); // no channel numbered 1: the first in the list
        _model.TypeDigit(9);
        Assert.Equal("98", _model.TypeDigit(8));
        string? announced = null;
        _model.Announce = text => announced = text;
        _model.PlayNumber();
        Assert.Equal("No channel 98.", announced);
        Assert.Equal("No channel 98.", _model.Message);
    }

    [Fact]
    public async Task Live_tv_and_vod_are_browsed_apart_and_categories_can_be_edited()
    {
        var path = Path.Combine(_dir, "mixed.m3u");
        File.WriteAllText(path, "#EXTINF:-1 group-title=\"TV\",news\nhttp://host/news\n#EXTINF:-1 group-title=\"Films\",film\nhttp://host/movie/a\n");
        await _model.OpenPlaylistFileAsync(path);
        await Until(() => Shown.SequenceEqual(["news"]));
        Assert.Equal(Section.Live, _model.Section);
        Assert.Equal((true, false), (_model.HasVod, _model.HasRadio));
        Assert.DoesNotContain(_model.Filters, f => f.Label == "Films");

        _model.Section = Section.Vod;
        await Until(() => Shown.SequenceEqual(["film"]));

        await _model.RenameGroupAsync("Films", "Cinema");
        Assert.Contains(_model.Filters, f => f.Label == "Cinema");
        await _model.SetGroupsKindAsync(["Cinema"], ChannelKind.Radio);
        // the VOD tab has nothing left, so it goes and everything is shown
        Assert.Equal((false, true, Section.All), (_model.HasVod, _model.HasRadio, _model.Section));
        await Until(() => Shown.Length == 2);
        await _model.SetGroupsHiddenAsync(["TV", "Cinema"], true);
        Assert.Empty(Shown);
        Assert.Equal(2, _model.AllGroups().Count(g => g.Hidden));
        Assert.Equal((false, false), (_model.HasVod, _model.HasRadio));
    }

    [Fact]
    public async Task Removing_the_last_playlist_empties_everything()
    {
        await _model.OpenPlaylistFileAsync(WriteList("tv", "one"));

        await _model.RemoveAsync(_model.Playlists[0]);

        Assert.Empty(_model.Playlists);
        Assert.Empty(_model.Channels);
        Assert.Equal("Add a playlist to get started.", _model.Message);
    }

    [Fact]
    public async Task A_failed_load_is_reported_and_keeps_the_channels()
    {
        var path = WriteList("tv", "one");
        await _model.OpenPlaylistFileAsync(path);

        File.Delete(path);
        await _model.RefreshAsync(_model.Playlists[0].Id);

        Assert.Equal(["one"], Shown);
        Assert.Contains("not found", _model.Message);
    }
}
