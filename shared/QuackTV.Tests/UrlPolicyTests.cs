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
    public void Allows_stream_urls(string url) => Assert.True(UrlPolicy.IsAllowed(url));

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

    public static TheoryData<string> LocalFiles() => OperatingSystem.IsWindows()
        ? [@"C:\videos\a.mkv", "file:///C:/videos/a.mkv"]
        : ["/home/me/a.mkv", "file:///home/me/a.mkv"];

    public static TheoryData<string> Shares() => OperatingSystem.IsWindows()
        ? [@"\\nas\share\a.ts", "file://nas/share/a.ts"]
        : ["file://nas/share/a.ts"];

    [Theory]
    [MemberData(nameof(Shares))]
    public void Typed_addresses_may_use_network_shares(string url) => Assert.True(UrlPolicy.IsAllowed(url, UrlSource.Typed));

    // A downloaded .m3u opened from disk is still untrusted: a share path would send Windows credentials out.
    [Theory]
    [InlineData(@"\\attacker\share\a.ts")]
    [InlineData("//attacker/share/a.ts")]
    [InlineData(@"\\?\UNC\attacker\share\a.ts")]
    [InlineData("file://attacker/share/a.ts")]
    [InlineData("file:////attacker/share/a.ts")]
    [InlineData("smb://attacker/share/a.ts")]
    public void Playlists_never_reach_network_shares(string url)
    {
        Assert.False(UrlPolicy.IsAllowed(url, UrlSource.LocalPlaylist));
        Assert.False(UrlPolicy.IsAllowed(url, UrlSource.RemotePlaylist));
    }

    [Fact]
    public void An_escaped_share_path_is_refused_on_Windows() => Assert.Equal(!OperatingSystem.IsWindows(),
        UrlPolicy.IsAllowed("file:///%5C%5Cattacker/share/a.ts", UrlSource.LocalPlaylist));

    [Theory]
    [MemberData(nameof(LocalFiles))]
    public void Only_local_playlists_may_point_at_local_files(string url)
    {
        Assert.True(UrlPolicy.IsAllowed(url));
        Assert.True(UrlPolicy.IsAllowed(url, UrlSource.LocalPlaylist));
        Assert.False(UrlPolicy.IsAllowed(url, UrlSource.RemotePlaylist));
    }

    [Fact]
    public void Remote_playlists_may_use_network_streams() =>
        Assert.True(UrlPolicy.IsAllowed("http://host/1.ts", UrlSource.RemotePlaylist));
}