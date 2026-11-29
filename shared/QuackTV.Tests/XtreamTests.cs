using System.Diagnostics;
using System.Text;
using QuackTV.Core.Epg;
using QuackTV.Core.Logging;
using QuackTV.Core.Playlists;
using QuackTV.Core.Storage;
using Xunit.Abstractions;

namespace QuackTV.Tests;

[Collection("Memory and timing")] // measured one at a time
public sealed class XtreamTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("quacktv-xtream-").FullName;
    private readonly Library _library;
    private readonly PlaylistService _service;
    private readonly ITestOutputHelper _output;
    private readonly WebFake _web;
    /// <summary>Answers by action ("" for the login), untidy the way real panels are.</summary>
    private readonly Dictionary<string, string> _answers = new()
    {
        [""] = """{"user_info":{"auth":"1","status":"Active","exp_date":null},"server_info":{}}""",
        ["get_live_categories"] = """[{"category_id":"1","category_name":"News"},{"category_id":2,"category_name":"Sport"}]""",
        ["get_live_streams"] = """
            [{"num":1,"name":"Fake News","stream_id":101,"stream_icon":"","epg_channel_id":"news.fake","category_id":"1"},
             {"num":"2","name":"Fake Sport","stream_id":"102","stream_icon":null,"epg_channel_id":null,"category_id":2},
             {"name":"No Number","stream_id":103,"category_id":"99"},
             {"name":"No Id"}, null, 5, {"name":null,"stream_id":104,"stream_icon":"http://logo/4.png"},
             {"name":"Hostile id","stream_id":"../../x"}]
            """,
        ["get_vod_categories"] = """[{"category_id":"10","category_name":"Action"}]""",
        ["get_vod_streams"] = """
            [{"num":1,"name":"Film One","stream_id":201,"stream_icon":"/poster.png","category_id":"10","container_extension":"mkv"},
             {"num":2,"name":"Film Two","stream_id":"202","category_id":null}]
            """,
        ["get_series_categories"] = "[]",
        ["get_series"] = "[]",
    };

    public XtreamTests(ITestOutputHelper output)
    {
        _output = output;
        _library = new Library(Path.Combine(_dir, "test.db"));
        _service = new PlaylistService(_library, PlaylistService.CreateHttpClient(), _dir);
        _web = new WebFake(path =>
        {
            var query = path.Contains('?') ? path[(path.IndexOf('?') + 1)..] : "";
            var action = query.Split('&').FirstOrDefault(p => p.StartsWith("action="))?[7..] ?? "";
            return path.StartsWith("/player_api.php?") && _answers.TryGetValue(action, out var answer)
                ? (200, Encoding.UTF8.GetBytes(answer), null) : (404, [], null);
        });
    }

    public void Dispose()
    {
        _web.Dispose();
        TestFolder.Delete(_dir);
    }

    private string Source(string password = "p&ss word") => XtreamAccount.From(_web.Address, "me@x", password)!.Source;

    private async Task<long> Add(string password = "p&ss word")
    {
        var id = _library.AddPlaylist("X", Source(password), 0);
        await _service.RefreshAsync(id);
        return id;
    }

    private ChannelRow Row(long id, string name) => _library.Channels(id, ChannelFilter.All, null).Single(c => c.Name == name);

    [Fact]
    public void Reads_and_writes_the_source_address()
    {
        var account = XtreamAccount.From(" example.com:8080/panel/ ", "me@x", "a b&c=d/e?")!;
        Assert.Equal("http://example.com:8080/panel/player_api.php?username=me%40x&password=a%20b%26c%3Dd%2Fe%3F", account.Source);
        Assert.Equal(account, XtreamAccount.Parse(account.Source));
        Assert.Equal(("http://example.com:8080/panel", "me@x", "a b&c=d/e?"), (account.Server, account.User, account.Password));
        Assert.Equal("http://example.com:8080/panel/live/me%40x/a%20b%26c%3Dd%2Fe%3F/7.ts", account.Live("7"));
        Assert.Equal("http://example.com:8080/panel/xmltv.php?username=me%40x&password=a%20b%26c%3Dd%2Fe%3F", account.Guide);

        // A pasted link to the API or the M3U is enough for the server field.
        Assert.Equal("https://h.tv", XtreamAccount.From("https://h.tv/get.php?username=u&password=p&type=m3u_plus", "u", "p")!.Server);
        Assert.Equal("https://h.tv", XtreamAccount.From("https://h.tv/player_api.php", "u", "p")!.Server);

        Assert.Null(XtreamAccount.Parse("http://h/get.php?username=u&password=p&type=m3u_plus")); // stays an M3U playlist
        Assert.Null(XtreamAccount.Parse("http://h/player_api.php?username=u"));
        Assert.Null(XtreamAccount.Parse(@"C:\player_api.php"));
        Assert.Null(XtreamAccount.From("", "u", "p"));
        Assert.Null(XtreamAccount.From("file://c/x", "u", "p"));
        Assert.Null(XtreamAccount.From("h.tv", "", "p"));
        Assert.Null(XtreamAccount.From("h.tv", "u", ""));
    }

    // The Android app derives the same keys, so favourites survive a backup moved between them.
    [Fact]
    public void Channel_keys_depend_on_server_kind_and_id_only()
    {
        Assert.Equal("7D384AFFB4FE2690D83E15885F11A266", XtreamAccount.From("http://EXAMPLE.com", "u", "p")!.Key("live", "101"));
        Assert.Equal("C3EEA2A4119622314496B2574C4F2432", XtreamAccount.From("https://example.com:8080/x", "v", "q")!.Key("episode", "401"));
    }

    [Fact]
    public async Task Imports_live_channels_and_films()
    {
        var id = await Add();
        var server = _web.Address;

        var rows = _library.Channels(id, ChannelFilter.All, null);
        Assert.Equal(["Fake News", "Fake Sport", "No Number", "104", "Film One", "Film Two"], rows.Select(r => r.Name));
        Assert.Equal(["News", "Sport", "", "", "Action", ""], rows.Select(r => r.Group));
        Assert.Equal(["1", "2", null, null, "1", "2"], rows.Select(r => r.Number));
        Assert.Equal($"{server}/poster.png", Row(id, "Film One").Logo);
        Assert.Equal([ChannelKind.Live, ChannelKind.Vod], _library.Kinds(id).Order());

        var news = _library.Get(Row(id, "Fake News").Id)!;
        Assert.Equal(($"{server}/live/me%40x/p%26ss%20word/101.ts", "news.fake"), (news.Url, news.TvgId));
        Assert.Equal($"{server}/movie/me%40x/p%26ss%20word/201.mkv", _library.Get(Row(id, "Film One").Id)!.Url);
        Assert.EndsWith("/202.mp4", _library.Get(Row(id, "Film Two").Id)!.Url);

        var playlist = _library.Playlists().Single();
        Assert.Equal([$"{server}/xmltv.php?username=me%40x&password=p%26ss%20word"], EpgService.Sources(playlist));
        _library.SetGuideSettings(id, "http://mine/epg.xml", 12);
        Assert.Equal(["http://mine/epg.xml"], EpgService.Sources(_library.Playlists().Single()));
    }

    [Fact]
    public async Task A_new_password_keeps_favourites_and_resume_points()
    {
        var id = await Add("old");
        _library.SetFavourite(id, Row(id, "Fake News").Key, true);
        var film = _library.Get(Row(id, "Film One").Id)!;
        Assert.DoesNotContain("old", film.ResumeAs);
        _library.SaveResume(film.ResumeAs!, 100, 1000);

        _library.UpdatePlaylist(id, "X", Source("new"), 0);
        await _service.RefreshAsync(id);

        Assert.True(Row(id, "Fake News").Favourite);
        film = _library.Get(Row(id, "Film One").Id)!;
        Assert.Contains("/new/", film.Url);
        Assert.Equal(100, _library.ResumeAt(film.ResumeAs!));
        Assert.Equal(["Film One"], _library.Channels(id, ChannelFilter.Continue, null).Select(c => c.Name));
    }

    [Theory]
    [InlineData("""{"user_info":{"auth":0}}""", "refused")]
    [InlineData("""{"user_info":{"auth":1,"status":"Expired","exp_date":"1000000000"}}""", "expired")]
    [InlineData("""{"user_info":{"auth":"1","status":"Active","exp_date":1000000000}}""", "expired")]
    [InlineData("""{"user_info":{"auth":1,"status":"Banned"}}""", "refused")]
    [InlineData("""[]""", "refused")]
    [InlineData("<html>maintenance</html>", "Xtream")]
    public async Task A_refused_or_expired_login_says_so_and_keeps_the_channels(string answer, string expected)
    {
        var id = await Add();
        _answers[""] = answer;

        var error = await Assert.ThrowsAnyAsync<Exception>(() => _service.RefreshAsync(id));

        Assert.Contains(expected, error.Message);
        Assert.DoesNotContain("127.0.0.1", error.ToString());
        Assert.DoesNotContain("me%40x", error.ToString());
        Assert.Equal(6, _library.Channels(id, ChannelFilter.All, null).Count);
    }

    [Theory]
    [InlineData("""[{"name":"A","stream_id":1},{"name":""")] // cut off
    [InlineData("<html>busy</html>")]
    [InlineData("""{"user_info":{"auth":0}}""")]
    public async Task An_unreadable_list_keeps_the_channels(string films)
    {
        var id = await Add();
        _answers["get_vod_streams"] = films;

        var error = await Assert.ThrowsAnyAsync<Exception>(() => _service.RefreshAsync(id));

        Assert.DoesNotContain("127.0.0.1", error.Message);
        Assert.Equal(6, _library.Channels(id, ChannelFilter.All, null).Count);
        Assert.Empty(Directory.GetFiles(_dir, "*.download"));
    }

    [Theory]
    [InlineData("false")]
    [InlineData("{}")]
    [InlineData("null")]
    public async Task A_provider_without_films_may_say_so_in_several_ways(string films)
    {
        _answers["get_vod_streams"] = films;
        var id = await Add();
        Assert.Equal(4, _library.Channels(id, ChannelFilter.All, null).Count);
    }

    [Fact]
    public void Lists_are_read_as_they_are_needed()
    {
        var file = Path.Combine(_dir, "list.json");
        File.WriteAllText(file, "[{\"name\":\"A\"}," + string.Concat(Enumerable.Repeat("{\"name\":\"B\"},", 5_000)) + "junk"); // well past one read buffer

        using var items = XtreamReader.List(file).GetEnumerator();

        Assert.True(items.MoveNext()); // a reader that loads everything first fails here
        Assert.Equal("A", items.Current.GetProperty("name").GetString());
        Assert.Throws<InvalidDataException>(() => { while (items.MoveNext()) { } });
    }

    [Theory]
    [InlineData("http://host/player_api.php?username=alice&password=hunter2")]
    [InlineData("http://host:8080/xmltv.php?username=alice&password=hunter2")]
    [InlineData("http://host/live/alice/hunter2/101.ts")]
    [InlineData("http://host/panel/movie/alice/hunter2/201.mkv")]
    [InlineData("failed to open http://host/series/alice/hunter2/401.mp4: error")]
    [InlineData("GET /movie/alice/hunter2/201.mp4")]
    public void Credentials_never_reach_a_log(string line)
    {
        var redacted = Redactor.Redact(line);
        Assert.DoesNotContain("alice", redacted);
        Assert.DoesNotContain("hunter2", redacted);
    }

    [Fact]
    public async Task A_large_list_is_read_without_holding_it_in_memory()
    {
        var films = new StringBuilder("[");
        var plot = new string('x', 300);
        for (var i = 1; i <= 100_000; i++)
            films.Append($$"""{"num":{{i}},"name":"Film {{i}}","stream_id":{{i}},"category_id":"10","plot":"{{plot}}"},""");
        films[^1] = ']';
        _answers["get_vod_streams"] = films.ToString();
        var size = films.Length / (1024 * 1024);

        var process = Process.GetCurrentProcess();
        long Memory() => OperatingSystem.IsWindows() ? process.PrivateMemorySize64 : process.WorkingSet64;
        var id = _library.AddPlaylist("Big", Source(), 0);
        GC.Collect();
        process.Refresh();
        long before = Memory(), peak = before;
        using var done = new CancellationTokenSource();
        var sampling = Task.Run(async () =>
        {
            while (!done.IsCancellationRequested)
            {
                process.Refresh();
                peak = Math.Max(peak, Memory());
                await Task.Delay(50);
            }
        });
        var watch = Stopwatch.StartNew();
        var result = await _service.RefreshAsync(id);
        done.Cancel();
        await sampling;

        _output.WriteLine($"{size} MB, {result.Channels} channels, {watch.Elapsed.TotalSeconds:F1} s, +{(peak - before) / 1024 / 1024} MB");
        Assert.Equal(100_004, result.Channels);
        Assert.InRange((peak - before) / 1024 / 1024, 0, 250);
    }
}
