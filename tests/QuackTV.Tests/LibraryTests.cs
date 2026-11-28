using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Data.Sqlite;
using QuackTV.Core.Playlists;
using QuackTV.Core.Storage;
using Xunit.Abstractions;

namespace QuackTV.Tests;

public sealed class LibraryTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("quacktv-test-").FullName;
    private readonly Library _library;
    private readonly PlaylistService _service;
    private readonly ITestOutputHelper _output;

    public LibraryTests(ITestOutputHelper output)
    {
        _output = output;
        _library = new Library(Path.Combine(_dir, "test.db"));
        _service = new PlaylistService(_library, PlaylistService.CreateHttpClient(), _dir);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, recursive: true);
    }

    private string WriteList(string text)
    {
        var path = Path.Combine(_dir, "list.m3u");
        File.WriteAllText(path, text);
        return path;
    }

    private static string List(params (string Name, string Group)[] channels) => "#EXTM3U\n" + string.Concat(channels.Select(c =>
        $"#EXTINF:-1 tvg-id=\"{c.Name}\" group-title=\"{c.Group}\",{c.Name}\nhttp://host/{Uri.EscapeDataString(c.Name)}\n"));

    private string[] Names(long id, ChannelFilter filter, string? search = null) =>
        _library.Channels(id, filter, search).Select(c => c.Name).ToArray();

    [Fact]
    public async Task Imports_filters_and_searches()
    {
        var id = _library.AddPlaylist("A", WriteList(List(("Télé Un", "FR"), ("BBC One", "UK"), ("100% Hits", "Music"))), 0);

        Assert.Equal(3, (await _service.RefreshAsync(id)).Channels);

        Assert.Equal(["Télé Un", "BBC One", "100% Hits"], Names(id, ChannelFilter.All));
        Assert.Equal(["BBC One"], Names(id, ChannelFilter.InGroup("UK")));
        Assert.Equal(["Télé Un"], Names(id, ChannelFilter.All, "TELE"));
        Assert.Equal(["100% Hits"], Names(id, ChannelFilter.All, "0%"));
        Assert.Equal(["FR", "UK", "Music"], _library.Groups(id).Select(g => g.Name));
        Assert.NotNull(_library.Playlists().Single().Refreshed);
    }

    [Fact]
    public async Task Favourites_hidden_and_history_survive_a_refresh()
    {
        var id = _library.AddPlaylist("A", WriteList(List(("One", "G"), ("Two", "G"), ("Three", "H"))), 0);
        await _service.RefreshAsync(id);
        var rows = _library.Channels(id, ChannelFilter.All, null);

        _library.SetFavourite(id, rows[1].Key, true);
        _library.SetHidden(id, rows[0].Key, true);
        _library.SetGroupHidden(id, "H", true);
        _library.AddHistory(id, rows[1].Key);
        WriteList(List(("New", "G"), ("Three", "H"), ("Two", "G"), ("One", "G")));
        await _service.RefreshAsync(id);

        Assert.Equal(["New", "Two"], Names(id, ChannelFilter.All));
        Assert.Equal(["Two"], Names(id, ChannelFilter.Favourites));
        Assert.Equal(["Two"], Names(id, ChannelFilter.Recent));
        Assert.Equal(["Three", "One"], Names(id, ChannelFilter.Hidden));
        Assert.True(_library.Channels(id, ChannelFilter.Favourites, null)[0].Favourite);
        Assert.True(_library.Groups(id).Single(g => g.Name == "H").Hidden);
    }

    [Fact]
    public async Task Recent_is_newest_first_without_repeats()
    {
        var id = _library.AddPlaylist("A", WriteList(List(("One", "G"), ("Two", "G"))), 0);
        await _service.RefreshAsync(id);
        var rows = _library.Channels(id, ChannelFilter.All, null);

        _library.AddHistory(id, rows[0].Key);
        _library.AddHistory(id, rows[1].Key);
        _library.AddHistory(id, rows[0].Key);

        Assert.Equal(["One", "Two"], Names(id, ChannelFilter.Recent));
    }

    [Fact]
    public async Task A_failed_or_empty_refresh_keeps_the_old_channels()
    {
        var path = WriteList(List(("One", "G")));
        var id = _library.AddPlaylist("A", path, 0);
        await _service.RefreshAsync(id);

        File.WriteAllText(path, "<html>Service unavailable</html>");
        await Assert.ThrowsAsync<InvalidDataException>(() => _service.RefreshAsync(id));
        File.WriteAllText(path, "#EXTM3U\n");
        await Assert.ThrowsAsync<InvalidDataException>(() => _service.RefreshAsync(id));

        Assert.Equal(["One"], Names(id, ChannelFilter.All));
    }

    [Fact]
    public async Task Stream_details_are_returned_for_playback()
    {
        var id = _library.AddPlaylist("A", WriteList("#EXTM3U url-tvg=\"http://epg/x?password=p\"\n#EXTINF:-1,A\n#EXTVLCOPT:http-user-agent=UA\nhttp://host/1\n"), 0);
        await _service.RefreshAsync(id);

        var channel = _library.Get(_library.Channels(id, ChannelFilter.All, null)[0].Id)!;

        Assert.Equal(("http://host/1", "UA"), (channel.Url, channel.UserAgent));
        Assert.Equal("http://epg/x?password=p", _library.Playlists().Single().EpgUrl);
    }

    [Fact]
    public void Refuses_a_database_from_a_newer_version()
    {
        var path = Path.Combine(_dir, "newer.db");
        using (var db = new SqliteConnection($"Data Source={path}"))
        {
            db.Open();
            var command = db.CreateCommand();
            command.CommandText = "PRAGMA user_version=99";
            command.ExecuteNonQuery();
        }

        Assert.Throws<InvalidOperationException>(() => new Library(path));
    }

    [Fact]
    public void Addresses_with_credentials_are_not_stored_readably()
    {
        _library.AddPlaylist("A", "http://host/get.php?username=alice&password=hunter2secret", 12);
        SqliteConnection.ClearAllPools();

        var bytes = Directory.GetFiles(_dir, "test.db*").SelectMany(File.ReadAllBytes).ToArray();

        Assert.DoesNotContain("hunter2secret", Encoding.Latin1.GetString(bytes));
        Assert.Contains("hunter2secret", _library.Playlists().Single().Source);
    }

    [Fact]
    public async Task Removing_a_playlist_removes_everything_it_owns()
    {
        var id = _library.AddPlaylist("A", WriteList(List(("One", "G"))), 0);
        await _service.RefreshAsync(id);
        _library.SetFavourite(id, _library.Channels(id, ChannelFilter.All, null)[0].Key, true);

        _library.RemovePlaylist(id);

        Assert.Empty(_library.Playlists());
        Assert.Empty(_library.Channels(id, ChannelFilter.All, null));
    }

    [Fact]
    public async Task Downloads_a_remote_playlist_and_never_echoes_its_address_in_errors()
    {
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var origin = $"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}";
        var serving = Task.Run(async () =>
        {
            foreach (var (status, body) in new[] { ("200 OK", "#EXTM3U\n#EXTINF:-1,A\nlive/1.ts\n#EXTINF:-1,B\nfile:///C:/x\n"), ("403 Forbidden", "") })
            {
                using var client = await server.AcceptTcpClientAsync();
                var stream = client.GetStream();
                _ = await stream.ReadAsync(new byte[4096]);
                await stream.WriteAsync(Encoding.ASCII.GetBytes(
                    $"HTTP/1.1 {status}\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}"));
            }
        });
        var id = _library.AddPlaylist("A", $"{origin}/user/secretpass/tv.m3u", 0);

        var result = await _service.RefreshAsync(id);
        var error = await Assert.ThrowsAnyAsync<Exception>(() => _service.RefreshAsync(id));
        await serving;

        Assert.Equal((1, 1), (result.Channels, result.Rejected));
        Assert.Equal($"{origin}/user/secretpass/live/1.ts", _library.Get(_library.Channels(id, ChannelFilter.All, null)[0].Id)!.Url);
        Assert.Contains("403", error.Message);
        Assert.DoesNotContain("secretpass", error.ToString());
        Assert.Empty(Directory.GetFiles(_dir, "*.download"));
    }

    // Phase 2 acceptance: 50,000 channels import in under 5 s and search in under 100 ms.
    [Fact]
    public async Task Handles_fifty_thousand_channels_quickly()
    {
        var text = new StringBuilder("#EXTM3U\n");
        for (var i = 0; i < 50_000; i++)
            text.Append($"#EXTINF:-1 tvg-id=\"ch{i}.tv\" tvg-logo=\"http://logo/{i}.png\" group-title=\"Group {i % 200}\",Channel {i} HD\nhttp://host/live/user/pass/{i}.ts\n");
        var id = _library.AddPlaylist("Big", WriteList(text.ToString()), 0);

        var watch = Stopwatch.StartNew();
        await _service.RefreshAsync(id);
        var import = watch.ElapsedMilliseconds;
        watch.Restart();
        var found = _library.Channels(id, ChannelFilter.All, "channel 4999");
        var search = watch.ElapsedMilliseconds;
        watch.Restart();
        var all = _library.Channels(id, ChannelFilter.All, null);
        var list = watch.ElapsedMilliseconds;
        watch.Restart();
        await _service.RefreshAsync(id);
        var refresh = watch.ElapsedMilliseconds;

        _output.WriteLine($"import {import} ms, refresh {refresh} ms, search {search} ms, list all {list} ms");
        Assert.Equal((11, 50_000), (found.Count, all.Count));
        Assert.InRange(import, 0, 5000);
        Assert.InRange(search, 0, 100);
    }
}
