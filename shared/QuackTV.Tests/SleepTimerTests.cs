using QuackTV.Core.Settings;
using QuackTV.Core.ViewModels;

namespace QuackTV.Tests;

public class SleepTimerTests
{
    [Fact]
    public void Counts_down_and_stops_playback_when_the_time_is_up()
    {
        using var player = new PlayerViewModel(() => 0, new AppSettings(), () => { }, () => { });
        Assert.Equal(0, player.SleepMinutesLeft);

        player.SleepMinutes = 30;
        Assert.Equal(30, player.SleepMinutesLeft);

        player.FallAsleep();
        Assert.Equal((0, 0), (player.SleepMinutes, player.SleepMinutesLeft));
        Assert.Equal("Stopped by the sleep timer.", player.Status);
    }
}
