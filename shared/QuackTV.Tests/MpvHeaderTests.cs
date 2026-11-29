using System.Net;
using System.Net.Sockets;
using System.Text;
using QuackTV.Core.Playback;

namespace QuackTV.Tests;

public class MpvHeaderTests
{
    [Fact]
    public async Task Channel_headers_are_sent_for_that_channel_only()
    {
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var origin = $"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}";
        using var player = new MpvPlayer(0, new Dictionary<string, string> { ["vo"] = "null", ["ao"] = "null" });

        player.Load($"{origin}/a.ts", "Agent (x, like y) é", "http://ref/", "Cookie: k=v\nOrigin: http://o");
        var first = await NextRequest(server);
        player.Load($"{origin}/b.ts");
        var second = await NextRequest(server);

        Assert.Contains("User-Agent: Agent (x, like y) é\r\n", first);
        Assert.Contains("Referer: http://ref/\r\n", first);
        Assert.Contains("Cookie: k=v\r\n", first);
        Assert.Contains("Origin: http://o\r\n", first);
        Assert.StartsWith("GET /b.ts", second);
        Assert.DoesNotContain("Agent (x", second);
        Assert.DoesNotContain("http://ref/", second);
        Assert.DoesNotContain("Cookie", second);
    }

    private static async Task<string> NextRequest(TcpListener server)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var client = await server.AcceptTcpClientAsync(limit.Token);
        var stream = client.GetStream();
        var buffer = new byte[8192];
        var read = await stream.ReadAsync(buffer, limit.Token);
        await stream.WriteAsync("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), limit.Token);
        return Encoding.UTF8.GetString(buffer, 0, read);
    }
}
