using QuackTV.Core.ViewModels;
using QuackTV.Core.Playlists;
using QuackTV.Core.Settings;

namespace QuackTV.Tests;

public class ProtectedChannelTests
{
    [Fact]
    public void A_protected_channel_explains_itself_and_is_never_loaded()
    {
        // No window and no engine: choosing a protected channel must not need either.
        using var player = new PlayerViewModel(() => throw new InvalidOperationException("engine started"), new AppSettings(), () => { }, () => { });

        player.Play(new ChannelEntry("RTP 1", "http://h/a.mpd") { IsProtected = true });

        Assert.True(player.HasNotice);
        Assert.Equal("RTP 1 is protected (DRM)", player.NoticeTitle);
        Assert.Contains("can't play", player.Status);
        Assert.False(player.ShowPause);

        player.Stop.Execute(null);
        Assert.False(player.HasNotice);
    }
}
