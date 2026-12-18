using System.Text;
using QuackTV.Core.Epg;
using QuackTV.Core.Playlists;
using QuackTV.Core.Settings;
using QuackTV.Core.Storage;
using QuackTV.Core.ViewModels;

namespace QuackTV.Tests;

/// <summary>The examples shared with the Android app.</summary>
public class EpisodeNameTests
{
    public static TheoryData<string, string?, int, int> Examples()
    {
        var data = new TheoryData<string, string?, int, int>();
        foreach (var e in SharedData.Read("episode-names.json").EnumerateArray())
            data.Add(e.GetProperty("name").GetString()!, e.GetProperty("show").GetString(),
                e.GetProperty("season").GetInt32(), e.GetProperty("episode").GetInt32());
        return data;
    }

    [Theory]
    [MemberData(nameof(Examples))]
    public void Reads_show_season_and_episode(string name, string? show, int season, int episode) =>
        Assert.Equal(show is null ? null : (show, season, episode), EpisodeName.Parse(name));
}

public sealed class SeriesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("quacktv-series-").FullName;
    private readonly Library _library;
    private readonly PlaylistService _service;
    private readonly LibraryViewModel _model;
    private readonly List<ChannelEntry> _played = [];

    public SeriesTests()
    {
        _library = new Library(Path.Combine(_dir, "test.db"));
        var http = PlaylistService.CreateHttpClient();
        _service = new PlaylistService(_library, http, _dir);
        _model = new LibraryViewModel(_library, _service, new EpgService(_library, http, _dir), _played.Add);
    }

    public void Dispose() => TestFolder.Delete(_dir);

    private const string List = """
        #EXTM3U
        #EXTINF:-1,News S01E01
        http://h/live/1.ts
        #EXTINF:-1 radio="true",Radio S01E01
        http://h/r.mp3
        #EXTINF:-1 group-title="Films",Apollo 13
        http://h/v/apollo.mp4
        #EXTINF:-1 group-title="Comedy",The Show S02E01
        http://h/v/s2e1.mp4
        #EXTINF:-1 group-title="Comedy",The Show S01E02
        http://h/v/s1e2.mp4
        #EXTINF:-1 group-title="Comedy",the show S01E01 - Pilot
        http://h/v/s1e1.mp4
        #EXTINF:-1 group-title="Drama",Other_S01E01
        http://h/v/o.mp4
        """;

    private async Task<long> AddList()
    {
        var path = Path.Combine(_dir, "list.m3u");
        File.WriteAllText(path, List);
        var id = _library.AddPlaylist("A", path, 0);
        await _service.RefreshAsync(id);
        return id;
    }

    private static string[] Names(IEnumerable<ChannelRow> rows) => rows.Select(r => r.Name).ToArray();

    [Fact]
    public async Task Films_and_series_are_listed_apart()
    {
        var id = await AddList();

        Assert.True(_library.HasSeries(id));
        Assert.Equal(["Apollo 13"], Names(_library.Channels(id, ChannelFilter.All, null, Section.Vod, VodPart.Films)));
        Assert.Equal(["The Show", "Other"], Names(_library.Shows(id, null)));
        Assert.Equal(["Other"], Names(_library.Shows(id, "Drama")));
        var show = _library.Shows(id, null)[0];
        Assert.Equal(["Season 1", "Season 2"], Names(_library.Seasons(id, show)));
        Assert.Equal(["the show S01E01 - Pilot", "The Show S01E02"], Names(_library.Episodes(id, show, 1)));
        // Live and radio entries are never grouped.
        Assert.Equal(["News S01E01"], Names(_library.Channels(id, ChannelFilter.All, null, Section.Live)));
        Assert.DoesNotContain(_library.Shows(id, null), s => s.Name is "News" or "Radio");
        // A film list and the groups of each part.
        Assert.Equal(["Films 1"], _library.Groups(id, Section.Vod, VodPart.Films).Select(g => $"{g.Name} {g.Count}"));
        Assert.Equal(["Comedy 1", "Drama 1"], _library.Groups(id, Section.Vod, VodPart.Series).Select(g => $"{g.Name} {g.Count}"));
        // Search still finds episodes.
        Assert.Equal(["the show S01E01 - Pilot"], Names(_library.Channels(id, ChannelFilter.All, "pilot")));
    }

    [Fact]
    public async Task A_channel_moved_into_VOD_is_grouped_and_leaves_again()
    {
        var id = await AddList();
        var news = _library.Channels(id, ChannelFilter.All, "News S01").Single();

        _library.SetChannelKind(id, news.Key, ChannelKind.Vod);
        Assert.Contains("News", Names(_library.Shows(id, null)));

        _library.SetChannelKind(id, news.Key, ChannelKind.Live);
        Assert.DoesNotContain("News", Names(_library.Shows(id, null)));

        _library.SetGroupKind(id, "Comedy", ChannelKind.Live);
        Assert.Equal(["Other"], Names(_library.Shows(id, null)));
        Assert.DoesNotContain(_library.Groups(id, Section.Vod, VodPart.Series), g => g.Name == "Comedy");
    }

    [Fact]
    public async Task Browsing_goes_from_shows_to_seasons_to_episodes_and_back()
    {
        var id = await AddList();
        await _model.StartAsync();
        _model.Section = Section.Vod;
        await _model.Loading;
        Assert.True(_model.HasSeries);
        Assert.Equal(["Apollo 13"], Names(_model.Channels));

        _model.SeriesView = true;
        await _model.Loading;
        Assert.Equal(["The Show", "Other"], Names(_model.Channels));
        Assert.False(_model.CanGoBack);
        _model.Zap(1); // folders are not channels
        Assert.Empty(_played);

        _model.Play(_model.Channels[0]);
        await _model.Loading;
        Assert.Equal(["Season 1", "Season 2"], Names(_model.Channels));
        _model.Play(_model.Channels[0]);
        await _model.Loading;
        Assert.Equal(["the show S01E01 - Pilot", "The Show S01E02"], Names(_model.Channels));
        Assert.Equal("The Show › Season 1", _model.SeriesPath);

        var episode = _model.Channels[1];
        _model.Play(episode);
        await _model.HistorySaved;
        Assert.Equal("http://h/v/s1e2.mp4", _played.Single().Url);
        await _model.ToggleFavouriteAsync(episode);
        _library.SaveResume("http://h/v/s1e2.mp4", 100, 1000);

        await _model.BackAsync();
        Assert.Equal(["Season 1", "Season 2"], Names(_model.Channels));
        await _model.BackAsync();
        Assert.Equal(["The Show", "Other"], Names(_model.Channels));

        foreach (var filter in new[] { FilterKind.Favourites, FilterKind.Recent, FilterKind.Continue })
        {
            _model.SelectedFilter = _model.Filters.First(f => f.Filter.Kind == filter);
            await _model.Loading;
            Assert.Equal(["The Show S01E02"], Names(_model.Channels));
        }
        _model.SeriesView = false;
        await _model.Loading;
        Assert.Equal(["Apollo 13"], Names(_model.Channels));
    }

    [Fact]
    public async Task Posters_are_handed_out_in_rows()
    {
        await AddList();
        await _model.StartAsync();
        Assert.False(_model.ShowGrid); // not in the VOD section
        _model.Section = Section.Vod;
        await _model.Loading; // two loads at once: the one awaited below could give up early
        _model.SeriesView = true;
        await _model.Loading;

        Assert.True(_model.ShowGrid);
        _model.PosterColumns = 3;
        Assert.Equal([2], _model.PosterRows.Select(r => r.Count));
        _model.PosterColumns = 1;
        Assert.Equal([1, 1], _model.PosterRows.Select(r => r.Count));
        _model.PosterGrid = false;
        Assert.False(_model.ShowGrid);
        Assert.Empty(_model.PosterRows);
    }

    [Fact]
    public async Task Arrow_keys_stay_inside_the_grid()
    {
        var path = Path.Combine(_dir, "films.m3u");
        File.WriteAllText(path, "#EXTM3U\n" + string.Concat(Enumerable.Range(1, 5).Select(i => $"#EXTINF:-1,Film {i}\nhttp://h/v/{i}.mp4\n")));
        await _service.RefreshAsync(_library.AddPlaylist("F", path, 0));
        await _model.StartAsync();
        _model.Section = Section.Vod;
        await _model.Loading;
        _model.PosterColumns = 2; // rows: 1 2, 3 4, 5

        string Move(int across, int down) => _model.MoveInGrid(across, down)!.Name;
        Assert.Equal("Film 1", Move(1, 0)); // nothing selected yet
        Assert.Equal("Film 1", Move(0, -1));
        Assert.Equal("Film 1", Move(-1, 0));
        Assert.Equal("Film 2", Move(1, 0));
        Assert.Equal("Film 4", Move(0, 1));
        Assert.Equal("Film 5", Move(0, 1)); // the last row is short
        Assert.Equal("Film 5", Move(0, 1));
        Assert.Equal("Film 1", Move(0, -100));
        Assert.Equal("Film 5", Move(int.MaxValue, 0));
        Assert.True(_model.SelectedChannel!.IsSelected);
        Assert.Single(_model.Channels, c => c.IsSelected);
    }

    [Fact]
    public void A_very_long_hostile_name_is_read_quickly()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Null(EpisodeName.Parse("a" + new string(' ', 60_000) + "S1"));
        Assert.Null(EpisodeName.Parse("Show S٠١E٠٢")); // other scripts' digits are not numbers here
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"{watch.Elapsed}");
    }

    [Fact]
    public void The_grid_choice_is_in_backups_and_defaults_to_on()
    {
        var settings = new AppSettings();
        Assert.True(settings.PosterGrid);
        settings.PosterGrid = false;
        var json = Backup.Export(_library, settings, includeAddresses: false);

        var restored = new AppSettings();
        Backup.Import(_library, restored, json);
        Assert.False(restored.PosterGrid);

        restored = new AppSettings();
        Backup.Import(_library, restored, """{"version":1,"playlists":[],"settings":{}}""");
        Assert.True(restored.PosterGrid);
    }
}

public sealed class XtreamSeriesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("quacktv-xseries-").FullName;
    private readonly Library _library;
    private readonly PlaylistService _service;
    private readonly LibraryViewModel _model;
    private readonly List<ChannelEntry> _played = [];
    private readonly WebFake _web;
    private readonly Dictionary<string, string> _answers = new()
    {
        [""] = """{"user_info":{"auth":1,"status":"Active"}}""",
        ["get_live_categories"] = "[]",
        ["get_live_streams"] = """[{"name":"Live","stream_id":1}]""",
        ["get_vod_categories"] = "[]",
        ["get_vod_streams"] = "[]",
        ["get_series_categories"] = """[{"category_id":"20","category_name":"Comedy"}]""",
        ["get_series"] = """
            [{"num":1,"name":"The Fake Show","series_id":"300","cover":"/poster.png","category_id":"20"},
             {"name":"Empty Show","series_id":301,"cover":null,"category_id":null}]
            """,
        ["get_series_info&series_id=300"] = """
            {"info":{"name":"The Fake Show"},"episodes":{
              "2":[{"id":"403","episode_num":1,"season":2,"title":"Two one","container_extension":"mp4","info":[]}],
              "1":[{"id":"402","episode_num":"2","season":1,"title":"One two","container_extension":"mkv","info":{"movie_image":"/still.png"}},
                   {"id":"401","episode_num":1,"title":null,"info":{"plot":null}}, {"episode_num":3}]}}
            """,
        ["get_series_info&series_id=301"] = """{"info":[],"episodes":[]}""",
    };

    public XtreamSeriesTests()
    {
        _library = new Library(Path.Combine(_dir, "test.db"));
        var http = PlaylistService.CreateHttpClient();
        _service = new PlaylistService(_library, http, _dir);
        _model = new LibraryViewModel(_library, _service, new EpgService(_library, http, _dir), _played.Add);
        _web = new WebFake(path =>
        {
            var query = path.Contains('?') ? path[(path.IndexOf('?') + 1)..] : "";
            var at = query.IndexOf("action=", StringComparison.Ordinal);
            var action = at < 0 ? "" : query[(at + 7)..];
            return path.StartsWith("/player_api.php?") && _answers.TryGetValue(action, out var answer)
                ? (200, Encoding.UTF8.GetBytes(answer), null) : (500, [], null);
        });
    }

    public void Dispose()
    {
        _web.Dispose();
        TestFolder.Delete(_dir);
    }

    private async Task<long> Add()
    {
        var id = _library.AddPlaylist("X", XtreamAccount.From(_web.Address, "u", "p")!.Source, 0);
        await _service.RefreshAsync(id);
        return id;
    }

    private static string[] Names(IEnumerable<ChannelRow> rows) => rows.Select(r => r.Name).ToArray();

    private int Calls => _web.Requests.Count(r => r.Contains("get_series_info"));

    [Fact]
    public async Task A_show_is_one_row_until_it_is_opened()
    {
        var id = await Add();

        Assert.Equal(["The Fake Show", "Empty Show"], Names(_library.Shows(id, null)));
        Assert.Equal(["Live", "The Fake Show", "Empty Show"], Names(_library.Channels(id, ChannelFilter.All, null)));
        Assert.Equal(0, Calls);
        var show = _library.Shows(id, null)[0];
        Assert.Equal(($"{_web.Address}/poster.png", "Comedy", true), (show.Logo, show.Group, show.IsFolder));

        await _model.StartAsync();
        _model.Section = Section.All;
        await _model.Loading;
        _model.Play(_model.Channels.Single(c => c.Name == "The Fake Show")); // from anywhere: opens the show
        await _model.Loading;

        Assert.Empty(_played);
        Assert.Equal((Section.Vod, true, "The Fake Show"), (_model.Section, _model.SeriesView, _model.SeriesPath));
        Assert.Equal(["Season 1", "Season 2"], Names(_model.Channels));
        _model.Play(_model.Channels[0]);
        await _model.Loading;
        Assert.Equal(["The Fake Show - S01E01", "One two"], Names(_model.Channels));
        Assert.Equal(1, Calls);

        _model.Play(_model.Channels[1]);
        var episode = _played.Single();
        Assert.Equal($"{_web.Address}/series/u/p/402.mkv", episode.Url);
        Assert.Equal($"{_web.Address}/series/402.mkv", episode.ResumeAs);
        Assert.Equal(XtreamAccount.From(_web.Address, "u", "p")!.Key("episode", "402"), episode.Key);
        Assert.Equal(($"{_web.Address}/still.png", "Comedy"), (episode.Logo, episode.Group));
        // Episodes are found by search once fetched, and do not crowd the list of everything.
        Assert.Equal(["One two"], Names(_library.Channels(id, ChannelFilter.All, "one two")));
        Assert.Equal(3, _library.Channels(id, ChannelFilter.All, null).Count);

        // Opening again uses what is stored.
        await _model.BackAsync();
        await _model.BackAsync();
        _model.Play(_model.Channels[0]);
        await _model.Loading;
        Assert.Equal(1, Calls);
    }

    [Fact]
    public async Task A_null_season_comes_from_the_list_it_is_in_and_the_timeline_has_no_folders()
    {
        _answers["get_series_info&series_id=300"] = """{"episodes":{"4":[{"id":"9","season":null,"episode_num":1}]}}""";
        var id = await Add();
        await _service.LoadEpisodesAsync(id, "300");

        Assert.Equal(["Season 4"], Names(_library.Seasons(id, _library.Shows(id, null)[0])));

        await _model.StartAsync();
        _model.Section = Section.All;
        await _model.Loading;
        Assert.Contains(_model.Channels, c => c.IsFolder);
        Assert.Equal(["Live"], Names(_model.CreateTimeline()!.Channels));
    }

    [Fact]
    public async Task A_show_without_episodes_says_so()
    {
        await Add();
        await _model.StartAsync();
        _model.Section = Section.Vod;
        await _model.Loading; // two loads at once: the one awaited below could give up early
        _model.SeriesView = true;
        await _model.Loading;

        _model.Play(_model.Channels.Single(c => c.Name == "Empty Show"));
        await _model.Loading;

        Assert.Empty(_model.Channels);
        Assert.True(_model.CanGoBack);
    }

    [Theory]
    [InlineData("favourite")]
    [InlineData("history")]
    [InlineData("resume")]
    [InlineData("show")]
    public async Task A_refresh_refetches_only_shows_the_user_cares_about(string what)
    {
        var id = await Add();
        var show = _library.Shows(id, null)[0];
        await _service.LoadEpisodesAsync(id, show.ShowId!);
        var episode = _library.Episodes(id, show, 1)[1];
        if (what == "favourite") _library.SetFavourite(id, episode.Key, true);
        if (what == "history") _library.AddHistory(id, episode.Key);
        if (what == "resume") _library.SaveResume(_library.Get(episode.Id)!.ResumeAs!, 100, 1000);
        if (what == "show") _library.SetFavourite(id, show.Key, true);
        _web.Requests.Clear();

        await _service.RefreshAsync(id);

        Assert.Equal(1, Calls);
        Assert.Equal(2, _library.Episodes(id, _library.Shows(id, null)[0], 1).Count);
        var kept = what switch
        {
            "favourite" => _library.Channels(id, ChannelFilter.Favourites, null),
            "history" => _library.Channels(id, ChannelFilter.Recent, null),
            "resume" => _library.Channels(id, ChannelFilter.Continue, null),
            _ => _library.Channels(id, ChannelFilter.Favourites, null),
        };
        Assert.Equal([what == "show" ? "The Fake Show" : "One two"], Names(kept));
    }

    [Fact]
    public async Task A_refresh_drops_other_episodes_and_survives_a_show_that_fails()
    {
        var id = await Add();
        var show = _library.Shows(id, null)[0];
        await _service.LoadEpisodesAsync(id, show.ShowId!);

        await _service.RefreshAsync(id);
        Assert.Empty(_library.Seasons(id, _library.Shows(id, null)[0])); // fetched again when opened

        await _service.LoadEpisodesAsync(id, show.ShowId!);
        _library.SetFavourite(id, _library.Episodes(id, show, 2)[0].Key, true);
        _answers.Remove("get_series_info&series_id=300");

        var result = await _service.RefreshAsync(id);

        Assert.Equal(["The Fake Show"], result.FailedShows);
        Assert.Equal(["Two one"], Names(_library.Channels(id, ChannelFilter.Favourites, null)));

        // The provider drops the show: its episodes go with it.
        _answers["get_series"] = "[]";
        await _service.RefreshAsync(id);
        Assert.False(_library.HasSeries(id));
        Assert.Empty(_library.Channels(id, ChannelFilter.Favourites, null));
    }
}
