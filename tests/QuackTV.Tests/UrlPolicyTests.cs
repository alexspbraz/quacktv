using QuackTV.Core.Playlists;

namespace QuackTV.Tests;

public class UrlPolicyTests
{
    [Theory]
    [InlineData("http://host/live/1.ts")]
    [InlineData("HTTPS://host/index.m3u8?token=a")]
    [InlineData("rtsp://host/stream")]
    [InlineData("rtmps://host/app")]
    [InlineData("udp://@239.0.0.1:1234")]
    [InlineData("rtp://239.0.0.1:5000")]
    [InlineData(@"C:\videos\a.mkv")]
    [InlineData("file:///C:/videos/a.mkv")]
    public void Allows_stream_urls_and_local_files(string url) => Assert.True(UrlPolicy.IsAllowed(url));

    [Theory]
    [InlineData("")]
    [InlineData("javascript:alert(1)")]
    [InlineData("edl://x")]
    [InlineData("lavfi://testsrc")]
    [InlineData("av://lavfi:testsrc")]
    [InlineData("memory://#EXTM3U")]
    [InlineData("-o=/tmp/x")]
    [InlineData("relative/path.ts")]
    [InlineData("http://host/a\nb")]
    public void Rejects_everything_else(string url) => Assert.False(UrlPolicy.IsAllowed(url));

    [Theory]
    [InlineData(@"C:\secret.txt")]
    [InlineData(@"\attacker\share\a.ts")]
    [InlineData("file://attacker/share/a.ts")]
    public void Remote_sources_cannot_reach_local_or_unc_paths(string url) =>
        Assert.False(UrlPolicy.IsAllowed(url, allowLocal: false));
}
