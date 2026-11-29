using System.Net;
using System.Net.Sockets;
using System.Text;
using QuackTV.Core.Playback;

namespace QuackTV.Tests;

/// <summary>
/// A channel address can itself return a playlist, which mpv expands without passing through UrlPolicy.
/// These pin down that a remote playlist cannot make mpv open local or pseudo-protocol sources.
/// </summary>
public class MpvPlaylistSafetyTests
{
    // Control: proves the server and mpv's playlist expansion work, so the refusals below mean something.
    [Fact]
    public async Task Remote_playlist_can_open_an_http_entry() => Assert.True(await Loads("list.m3u", "{origin}/a.wav"));

    [Theory]
    [InlineData("list.m3u", "{path}")]
    [InlineData("list.m3u", "{fileUrl}")]
    [InlineData("list.m3u", "lavfi://sine=duration=1")]
    [InlineData("list.m3u", "av://lavfi:sine=duration=1")]
    [InlineData("list.m3u", "edl://{path}")]
    [InlineData("hls.m3u8", "#EXT-X-TARGETDURATION:2\n#EXTINF:2,\n{fileUrl}\n#EXT-X-ENDLIST")]
    public async Task Remote_playlist_cannot_open_local_or_pseudo_sources(string name, string entry) =>
        Assert.False(await Loads(name, entry), $"mpv opened an entry from a remote playlist: {entry}");

    private static async Task<bool> Loads(string name, string entry)
    {
        var wav = Path.Combine(Path.GetTempPath(), $"quacktv-{Guid.NewGuid():N}.wav");
        MpvPlayerTests.WriteSilence(wav, seconds: 1);
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var origin = $"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}";
        var body = "#EXTM3U\n" + entry.Replace("{path}", wav).Replace("{fileUrl}", new Uri(wav).AbsoluteUri).Replace("{origin}", origin) + "\n";
        var serving = Serve(server, body, File.ReadAllBytes(wav));
        try
        {
            var loaded = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var player = new MpvPlayer(0, new Dictionary<string, string> { ["vo"] = "null", ["ao"] = "null" });
            player.FileLoaded += () => loaded.TrySetResult(true);

            player.Load($"{origin}/{name}");

            var first = await Task.WhenAny(loaded.Task, Task.Delay(TimeSpan.FromSeconds(3)));
            return first == loaded.Task;
        }
        finally
        {
            server.Stop();
            await serving;
            File.Delete(wav);
        }
    }

    private static async Task Serve(TcpListener server, string playlist, byte[] wav)
    {
        try
        {
            while (true)
            {
                using var client = await server.AcceptTcpClientAsync();
                var stream = client.GetStream();
                var request = new byte[4096];
                var read = await stream.ReadAsync(request);
                var content = Encoding.ASCII.GetString(request, 0, read).StartsWith("GET /a.wav") ? wav : Encoding.UTF8.GetBytes(playlist);
                var head = $"HTTP/1.1 200 OK\r\nContent-Length: {content.Length}\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
                await stream.WriteAsync(content);
            }
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException or IOException or InvalidOperationException)
        {
            // listener stopped, or mpv dropped the connection
        }
    }
}
