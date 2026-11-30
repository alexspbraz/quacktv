using QuackTV.Core.Playback;
using QuackTV.Core.Settings;

namespace QuackTV.Tests;

public class PlaybackLogicTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("http://h/live/1.ts", false, true)]
    [InlineData("https://h/index.m3u8?t=1", false, true)]
    [InlineData("udp://@239.0.0.1:1234", false, true)]
    [InlineData("rtsp://h/cam", true, true)]
    [InlineData("http://h/films/a.mp4", false, false)] // a film that reached its end
    [InlineData("http://h/films/a.mkv?token=1", false, false)]
    [InlineData("http://h/films/a.mp4", true, true)]   // a film that broke off
    [InlineData(@"C:\videos\a.ts", true, false)]
    [InlineData("file:///C:/videos/a.ts", true, false)]
    public void Reconnects_streams_but_not_finished_recordings_or_local_files(string url, bool failed, bool expected) =>
        Assert.Equal(expected, ReconnectPolicy.Applies(url, failed));

    [Fact]
    public void Backs_off_and_gives_up()
    {
        var policy = new ReconnectPolicy();
        policy.Playing(Start);
        var delays = Enumerable.Range(0, 6).Select(_ => policy.Next(Start)?.TotalSeconds).ToArray();
        Assert.Equal([1, 2, 4, 8, 8, null], delays);
    }

    [Fact]
    public void A_stream_that_keeps_dying_after_a_minute_is_given_up()
    {
        var policy = new ReconnectPolicy();
        var now = Start;
        var attempts = 0;
        for (; attempts < 20; attempts++)
        {
            policy.Playing(now);
            now = now.AddSeconds(60);
            if (policy.Next(now) is null) break;
        }
        Assert.Equal(5, attempts);
    }

    [Fact]
    public void A_stream_that_never_opened_is_tried_once_more_and_then_given_up()
    {
        var policy = new ReconnectPolicy();
        Assert.Equal(1, policy.Next(Start)!.Value.TotalSeconds);
        Assert.Null(policy.Next(Start.AddMinutes(1)));

        policy.Playing(Start);
        policy.Reset(); // another channel: what played before does not count for it
        Assert.NotNull(policy.Next(Start));
        Assert.Null(policy.Next(Start));
    }

    [Fact]
    public void Only_a_stream_that_stayed_up_earns_a_fresh_set_of_attempts()
    {
        var policy = new ReconnectPolicy();
        policy.Playing(Start);
        policy.Next(Start);
        policy.Next(Start);

        policy.Playing(Start);
        Assert.Equal(4, policy.Next(Start.AddSeconds(5))!.Value.TotalSeconds); // dropped again at once

        policy.Playing(Start);
        Assert.Equal(1, policy.Next(Start.AddMinutes(5))!.Value.TotalSeconds);
        Assert.Equal(1, policy.Attempt);
    }

    [Fact]
    public void Reads_the_track_list()
    {
        const string json = """
            [{"id":1,"type":"video","selected":true},
             {"id":1,"type":"audio","lang":"por","title":"Original","selected":true},
             {"id":2,"type":"audio","lang":"eng"},
             {"id":1,"type":"sub","codec":"dvb_subtitle"}]
            """;

        var tracks = MediaTrack.Parse(json);

        Assert.Equal([("audio", 1, "Original (por)", true), ("audio", 2, "eng", false), ("sub", 1, "Track 1", false)],
            tracks.Select(t => (t.Type, t.Id, t.Label, t.Selected)));
        Assert.Empty(MediaTrack.Parse(null));
        Assert.Empty(MediaTrack.Parse("not json"));
    }

    [Fact]
    public void Settings_round_trip_and_survive_a_damaged_file()
    {
        var dir = Directory.CreateTempSubdirectory("quacktv-set-").FullName;
        try
        {
            var path = Path.Combine(dir, "settings.json");
            Assert.Equal(100, AppSettings.Load(path).Volume);
            new AppSettings { Volume = 35, Muted = true, WindowWidth = 900, BufferSeconds = 5 }.Save(path);

            var loaded = AppSettings.Load(path);
            Assert.Equal((35d, true, 900d, 5), (loaded.Volume, loaded.Muted, loaded.WindowWidth, loaded.BufferSeconds));

            File.WriteAllText(path, "{ broken");
            Assert.Equal(100, AppSettings.Load(path).Volume);
        }
        finally { Directory.Delete(dir, true); }
    }
}
