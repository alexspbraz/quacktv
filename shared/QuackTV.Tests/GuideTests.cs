using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Data.Sqlite;
using QuackTV.Core.Epg;
using QuackTV.Core.Playlists;
using QuackTV.Core.Storage;
using Xunit.Abstractions;

namespace QuackTV.Tests;

[Collection("Memory and timing")] // measured one at a time
public sealed class GuideTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("quacktv-epg-").FullName;
    private readonly Library _library;
    private readonly PlaylistService _playlists;
    private readonly EpgService _epg;
    private readonly ITestOutputHelper _output;
    private readonly DateTimeOffset _now = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    public GuideTests(ITestOutputHelper output)
    {
        _output = output;
        _library = new Library(Path.Combine(_dir, "test.db"));
        var http = PlaylistService.CreateHttpClient();
        _playlists = new PlaylistService(_library, http, _dir);
        _epg = new EpgService(_library, http, _dir);
    }

    public void Dispose()
    {
        TestFolder.Delete(_dir);
    }

    private string Time(double hoursFromNow) =>
        _now.AddHours(hoursFromNow).ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + " +0000";

    private string Programme(string channel, double from, double to, string title) =>
        $"<programme channel=\"{channel}\" start=\"{Time(from)}\" stop=\"{Time(to)}\"><title>{title}</title><desc>About {title}</desc></programme>";

    private static string Guide(params string[] programmes) =>
        "<tv><channel id=\"one.pt\"><display-name>One</display-name></channel><channel id=\"two.pt\"><display-name>Two TV</display-name></channel>"
        + string.Concat(programmes) + "</tv>";

    private async Task<long> Playlist(string guide, string extraAttributes = "")
    {
        var list = Path.Combine(_dir, "list.m3u");
        File.WriteAllText(list, $"#EXTM3U\n#EXTINF:-1 tvg-id=\"one.pt\" {extraAttributes},One\nhttp://host/1\n#EXTINF:-1,Second\nhttp://host/2\n");
        var file = Path.Combine(_dir, "guide.xml");
        File.WriteAllText(file, guide);
        var id = _library.AddPlaylist("A", list, 0);
        _library.SetGuideSettings(id, file, 12);
        await _playlists.RefreshAsync(id);
        return id;
    }

    private string Key(long id, string name) => _library.Channels(id, ChannelFilter.All, null).Single(c => c.Name == name).Key;

    [Fact]
    public async Task Shows_what_is_on_and_what_follows_within_the_kept_window()
    {
        var id = await Playlist(Guide(
            Programme("one.pt", -72, -71, "Long gone"), Programme("one.pt", -1, 1, "Current"),
            Programme("one.pt", 1, 2, "Next"), Programme("one.pt", 24 * 30, 24 * 30 + 1, "Next month")));

        var result = await _epg.RefreshAsync(id);

        Assert.Equal((2, 1), (result.Programmes, result.Matched));
        var current = _library.OnAir(id, _now)[Key(id, "One")];
        Assert.Equal(("Current", _now.AddHours(-1), 0.5), (current.Title, current.Start, current.Progress(_now)));
        var upcoming = _library.Upcoming(id, Key(id, "One"), _now, 10);
        Assert.Equal(["Current", "Next"], upcoming.Select(a => a.Title));
        Assert.Equal("About Current", upcoming[0].Description);
    }

    [Fact]
    public async Task Finds_programmes_by_word_start_ignoring_accents()
    {
        var id = await Playlist(Guide(
            Programme("one.pt", -3, -2, "Finished cinema"), Programme("one.pt", -1, 1, "Cinéma Paradiso"),
            Programme("one.pt", 1, 2, "O &quot;grande&quot; cinema"), Programme("two.pt", 1, 2, "Cinema on a channel nobody has")));
        await _epg.RefreshAsync(id);
        string[] Find(string text) => _library.SearchProgrammes(id, text, _now).Select(h => h.Airing.Title).ToArray();

        Assert.Equal(["Cinéma Paradiso", "O \"grande\" cinema"], Find("CINE"));
        Assert.Equal(["Cinéma Paradiso"], Find("para cinema"));
        Assert.Equal(["O \"grande\" cinema"], Find("\"grande"));
        Assert.Empty(Find("  "));
        Assert.Empty(Find("NOT OR * ("));
        Assert.Equal("One", _library.SearchProgrammes(id, "paradiso", _now).Single().ChannelName);
        Assert.Equal(["Cinéma Paradiso"], _library.Schedule(id, Key(id, "One"), _now, _now.AddMinutes(30)).Select(a => a.Title));

        var one = Key(id, "One");
        _library.SetHidden(id, one, true);
        Assert.Empty(Find("cinema"));
        _library.SetHidden(id, one, false);
        _library.RemovePlaylist(id);
        Assert.Empty(Find("cinema"));
    }

    [Fact]
    public async Task Applies_the_playlist_time_shift()
    {
        var id = await Playlist(Guide(Programme("one.pt", -3, -1, "Earlier")), "tvg-shift=\"2\"");
        await _epg.RefreshAsync(id);

        Assert.Equal(_now.AddHours(-1), _library.OnAir(id, _now)[Key(id, "One")].Start);
    }

    [Fact]
    public async Task Manual_choice_survives_rematching_and_can_be_undone()
    {
        var id = await Playlist(Guide(Programme("one.pt", -1, 1, "From one"), Programme("two.pt", -1, 1, "From two")));
        await _epg.RefreshAsync(id);
        var second = Key(id, "Second");
        Assert.False(_library.OnAir(id, _now).ContainsKey(second));

        _library.SetMapping(id, second, "two.pt");
        _library.SetMapping(id, Key(id, "One"), "");
        await _playlists.RefreshAsync(id);
        await _epg.RefreshAsync(id);

        Assert.Equal("From two", _library.OnAir(id, _now)[second].Title);
        Assert.False(_library.OnAir(id, _now).ContainsKey(Key(id, "One")));

        _library.SetMapping(id, Key(id, "One"), null);
        Assert.Equal("From one", _library.OnAir(id, _now)[Key(id, "One")].Title);
        Assert.Equal(["One", "Two TV"], _library.GuideChannels(id).Select(c => c.Name));
    }

    [Fact]
    public async Task A_bad_download_keeps_the_stored_guide()
    {
        var id = await Playlist(Guide(Programme("one.pt", -1, 1, "Kept")));
        await _epg.RefreshAsync(id);

        File.WriteAllText(Path.Combine(_dir, "guide.xml"), "<tv><programme");
        await Assert.ThrowsAnyAsync<Exception>(() => _epg.RefreshAsync(id));
        File.WriteAllText(Path.Combine(_dir, "guide.xml"), "<tv></tv>");
        await Assert.ThrowsAsync<InvalidDataException>(() => _epg.RefreshAsync(id));

        Assert.Equal("Kept", _library.OnAir(id, _now)[Key(id, "One")].Title);
    }

    [Fact]
    public void Playlist_advertised_addresses_are_limited_to_web_ones()
    {
        static Playlist With(string? header, string? mine = null) => new(1, "A", "x", 0, null, header, mine);

        Assert.Equal(["https://h/a.xml.xz", "https://h/b.xml.gz"], EpgService.Sources(With(@"C:\secret.xml,https://h/a.xml.xz, https://h/b.xml.gz")));
        Assert.Empty(EpgService.Sources(With(@"\\share\guide.xml,file:///C:/x.xml")));
        Assert.Equal([@"D:\mine.xml"], EpgService.Sources(With("https://h/b.xml", @"D:\mine.xml")));
    }

    [Fact]
    public async Task Asks_the_server_whether_the_guide_changed()
    {
        var guide = Guide(Programme("one.pt", -1, 1, "Remote"));
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var requests = new List<string>();
        var serving = Task.Run(async () =>
        {
            foreach (var response in new[]
            {
                $"HTTP/1.1 200 OK\r\nETag: \"v1\"\r\nContent-Length: {Encoding.UTF8.GetByteCount(guide)}\r\nConnection: close\r\n\r\n{guide}",
                "HTTP/1.1 304 Not Modified\r\nConnection: close\r\n\r\n",
            })
            {
                using var client = await server.AcceptTcpClientAsync();
                var stream = client.GetStream();
                var buffer = new byte[4096];
                var read = await stream.ReadAsync(buffer);
                requests.Add(Encoding.ASCII.GetString(buffer, 0, read));
                await stream.WriteAsync(Encoding.UTF8.GetBytes(response));
            }
        });
        var id = await Playlist(guide);
        _library.SetGuideSettings(id, $"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}/epg", 12);

        Assert.False((await _epg.RefreshAsync(id)).NotModified);
        Assert.True((await _epg.RefreshAsync(id)).NotModified);
        await serving;

        Assert.Contains("If-None-Match: \"v1\"", requests[1]);
        Assert.Equal("Remote", _library.OnAir(id, _now)[Key(id, "One")].Title);
    }

    [Fact]
    public void Upgrades_a_version_1_library_without_losing_playlists()
    {
        var path = Path.Combine(_dir, "old.db");
        var id = new Library(path).AddPlaylist("Old", @"C:\x.m3u", 0);
        SqliteConnection.ClearAllPools();
        using (var db = new SqliteConnection($"Data Source={path}"))
        {
            db.Open();
            var command = db.CreateCommand();
            command.CommandText = """
                DROP TABLE reminder; DROP TABLE epg_source; ALTER TABLE favourite DROP COLUMN sort; DROP TABLE resume; DROP TABLE group_edit; DROP TABLE channel_edit; ALTER TABLE channel DROP COLUMN source_grp;
                ALTER TABLE channel DROP COLUMN detected_vod; ALTER TABLE channel DROP COLUMN vod; ALTER TABLE channel DROP COLUMN protected; ALTER TABLE channel DROP COLUMN resume_as;
                ALTER TABLE channel DROP COLUMN series; ALTER TABLE channel DROP COLUMN season; ALTER TABLE channel DROP COLUMN episode; ALTER TABLE channel DROP COLUMN series_id;
                DROP TABLE programme_search; DROP INDEX programme_by_start; DROP TABLE epg_map; DROP TABLE programme; DROP TABLE epg_channel;
                ALTER TABLE playlist DROP COLUMN epg_user; ALTER TABLE playlist DROP COLUMN epg_hours;
                ALTER TABLE playlist DROP COLUMN epg_etag; ALTER TABLE playlist DROP COLUMN epg_modified;
                ALTER TABLE playlist DROP COLUMN epg_updated; ALTER TABLE playlist DROP COLUMN drm; PRAGMA user_version=1;
                """;
            command.ExecuteNonQuery();
        }

        var upgraded = new Library(path);

        Assert.Equal((id, "Old", 12), upgraded.Playlists().Select(p => (p.Id, p.Name, p.EpgHours)).Single());
        Assert.Empty(upgraded.GuideChannels(id));
    }

    // Phase 3 acceptance: a 200 MB guide, gzipped, imports in under 90 s without the memory growing with it.
    [Fact]
    public async Task Imports_a_two_hundred_megabyte_guide()
    {
        var id = await Playlist(Guide(Programme("one.pt", -1, 1, "x")));
        var file = Path.Combine(_dir, "big.xml.gz");
        var description = string.Concat(Enumerable.Repeat("A fairly ordinary description sentence. ", 14));
        long bytes = 0;
        using (var writer = new StreamWriter(new GZipStream(File.Create(file), CompressionLevel.Fastest)))
        {
            writer.Write("<tv>");
            for (var c = 0; c < 500; c++) writer.Write($"<channel id=\"c{c}.pt\"><display-name>Channel {c}</display-name></channel>");
            for (var i = 0; bytes < 200L * 1024 * 1024; i++)
            {
                var start = -12 + i / 500 * 0.5 % 150;
                var line = $"<programme channel=\"c{i % 500}.pt\" start=\"{Time(start)}\" stop=\"{Time(start + 0.5)}\"><title>Show {i}</title><desc>{description}</desc></programme>";
                writer.Write(line);
                bytes += line.Length;
            }
            writer.Write("</tv>");
        }
        _library.SetGuideSettings(id, file, 12);

        var process = Process.GetCurrentProcess();
        // Linux counts reserved but untouched memory as private, so resident memory is what is comparable there.
        long Memory() => OperatingSystem.IsWindows() ? process.PrivateMemorySize64 : process.WorkingSet64;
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
        var result = await _epg.RefreshAsync(id);
        watch.Stop();
        done.Cancel();
        await sampling;

        _output.WriteLine($"{bytes / 1024 / 1024} MB, {result.Programmes} programmes, {watch.Elapsed.TotalSeconds:F1} s, +{(peak - before) / 1024 / 1024} MB");
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 90);
        Assert.InRange((peak - before) / 1024 / 1024, 0, 250);
    }
}
