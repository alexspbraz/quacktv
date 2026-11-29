using System.Net;
using System.Net.Sockets;
using System.Text;

namespace QuackTV.Tests;

/// <summary>A tiny web server on the loopback address. Answers 304 when the request carries the current ETag.</summary>
internal sealed class WebFake : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly Func<string, (int Status, byte[] Body, string? ETag)> _answer;

    /// <summary>Path and query of every request, in order, with " 304" added when nothing was sent.</summary>
    public List<string> Requests { get; } = [];

    public string Address { get; }

    public WebFake(Func<string, (int Status, byte[] Body, string? ETag)> answer)
    {
        _answer = answer;
        _listener.Start();
        Address = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";
        _ = Task.Run(Serve);
    }

    private async Task Serve()
    {
        try
        {
            while (true)
            {
                using var client = await _listener.AcceptTcpClientAsync();
                var stream = client.GetStream();
                var buffer = new byte[16384];
                var request = Encoding.ASCII.GetString(buffer, 0, await stream.ReadAsync(buffer));
                var target = request.Split(' ')[1];
                var (status, body, etag) = _answer(target);
                if (etag is not null && request.Contains($"If-None-Match: {etag}")) (status, body) = (304, []);
                lock (Requests) Requests.Add(status == 304 ? target + " 304" : target);
                var head = $"HTTP/1.1 {status} X\r\nContent-Length: {body.Length}\r\nConnection: close\r\n"
                           + (etag is null ? "" : $"ETag: {etag}\r\n") + "\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
                await stream.WriteAsync(body);
            }
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException or IOException)
        {
            // the test is over
        }
    }

    public void Dispose() => _listener.Stop();
}
