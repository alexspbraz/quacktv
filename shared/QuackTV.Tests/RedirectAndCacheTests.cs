using QuackTV.Core.Net;
using System.Net;

namespace QuackTV.Tests;

public class RedirectAndCacheTests
{
    private sealed class Stub(Func<Uri, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var response = answer(request.RequestUri!);
            response.RequestMessage = request;
            return Task.FromResult(response);
        }
    }

    private static HttpResponseMessage Redirect(string to)
    {
        var response = new HttpResponseMessage(HttpStatusCode.Found);
        response.Headers.Location = new Uri(to, UriKind.RelativeOrAbsolute);
        return response;
    }

    [Fact]
    public async Task Follows_https_to_http_and_relative_redirects()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var http = new HttpClient(new Stub(u => u.AbsoluteUri switch
        {
            "https://host/a" => Redirect("http://other/b"),
            "http://other/b" => Redirect("/c"),
            "http://other/c" => new HttpResponseMessage { Content = new StringContent("list") },
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        }));
        var file = Path.Combine(folder, "out");

        var result = await Downloader.ToFileAsync(http, "https://host/a", file, 100);

        Assert.Equal("http://other/c", result.FinalAddress.AbsoluteUri);
        Assert.Equal("list", File.ReadAllText(file));
    }

    [Theory]
    [InlineData("file:///etc/passwd")]
    [InlineData("https://host/loop")]
    public async Task Refuses_redirects_to_files_and_endless_loops(string location)
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var http = new HttpClient(new Stub(_ => Redirect(location)));
        await Assert.ThrowsAsync<IOException>(() =>
            Downloader.ToFileAsync(http, "https://host/loop", Path.Combine(folder, "out"), 100));
    }

    [Fact]
    public void Trim_removes_old_partial_files_then_the_oldest_logos()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        string Make(string name, int size, int hoursAgo)
        {
            var path = Path.Combine(folder, name);
            File.WriteAllBytes(path, new byte[size]);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(-hoursAgo));
            return path;
        }
        var stale = Make("a.part", 10, 2);
        var fresh = Make("b.part", 10, 0);
        var oldest = Make("1", 100, 30);
        var newer = Make("2", 100, 20);

        new LogoCache(new HttpClient(), folder).Trim(150);

        Assert.False(File.Exists(stale));
        Assert.True(File.Exists(fresh));
        Assert.False(File.Exists(oldest));
        Assert.True(File.Exists(newer));
    }
}
