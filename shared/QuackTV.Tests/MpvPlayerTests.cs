using QuackTV.Core.Playback;

namespace QuackTV.Tests;

/// <summary>Runs the real libmpv headless; fails if tools\fetch-libmpv.ps1 has not been run.</summary>
public class MpvPlayerTests
{
    private static readonly Dictionary<string, string> Headless = new() { ["vo"] = "null", ["ao"] = "null" };

    [Fact]
    public async Task Plays_a_file_and_reports_events_and_properties()
    {
        var wav = Path.Combine(Path.GetTempPath(), $"quacktv-{Guid.NewGuid():N}.wav");
        TestAudio.WriteSilence(wav, seconds: 1);
        try
        {
            var loaded = NewSignal<bool>();
            var ended = NewSignal<string?>();
            var tracks = NewSignal<string>();
            using var player = new MpvPlayer(0, Headless);
            player.FileLoaded += () => loaded.TrySetResult(true);
            player.Ended += error => ended.TrySetResult(error);
            player.PropertyChanged += (name, value) =>
            {
                if (name == "track-list" && value?.Contains("\"audio\"") == true) tracks.TrySetResult(value);
            };

            player.Load(wav);

            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Single(MediaTrack.Parse(await tracks.Task.WaitAsync(TimeSpan.FromSeconds(10))));
            Assert.Null(await ended.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        }
        finally { File.Delete(wav); }
    }

    [Fact]
    public async Task Missing_file_ends_with_an_error_message()
    {
        var ended = NewSignal<string?>();
        using var player = new MpvPlayer(0, Headless);
        player.Ended += error => ended.TrySetResult(error);

        player.Load(@"C:\does\not\exist.mkv");

        Assert.False(string.IsNullOrEmpty(await ended.Task.WaitAsync(TimeSpan.FromSeconds(10))));
    }

    // Most Linux builds leave this off by default. A misspelled option would be ignored without a word.
    [Fact]
    public void Certificates_are_checked_by_the_engine()
    {
        using var player = new MpvPlayer(0, Headless);
        Assert.Equal("yes", player.Get("tls-verify"));
    }

    [Theory]
    [InlineData("curl: TLS certificate verification failed.", true)] // Windows, Arch
    [InlineData("ffmpeg: tls: Peer certificate failed verification", true)] // Ubuntu, Debian
    [InlineData("curl: error: SSL peer certificate or SSH remote key was not OK", true)] // arrives before "ended"
    [InlineData("curl: error: SSL connect error", false)]
    [InlineData("curl: This usually means an outdated CA bundle, a self-signed certificate,", false)]
    public void Recognises_a_refused_certificate(string message, bool refused) =>
        Assert.Equal(refused, MpvPlayer.IsCertificateError(message));

    [Fact]
    public void Calls_after_dispose_are_ignored()
    {
        var player = new MpvPlayer(0, Headless);
        player.Dispose();
        player.Set("pause", "yes");
        player.Command("stop");
        player.Dispose();
    }

    // Without this the test would resume (and dispose the player) on the mpv event thread, which deadlocks.
    private static TaskCompletionSource<T> NewSignal<T>() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}

