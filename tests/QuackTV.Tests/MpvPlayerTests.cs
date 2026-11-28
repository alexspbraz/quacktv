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
        WriteSilence(wav, seconds: 1);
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

    internal static void WriteSilence(string path, int seconds)
    {
        const int rate = 8000;
        using var w = new BinaryWriter(File.Create(path));
        var bytes = rate * seconds * 2;
        w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVEfmt "u8);
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(bytes); w.Write(new byte[bytes]);
    }
}

