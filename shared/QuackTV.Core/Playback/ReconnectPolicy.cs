namespace QuackTV.Core.Playback;

/// <summary>mpv does not reconnect a live stream by itself; this decides whether and when to load it again.</summary>
public sealed class ReconnectPolicy
{
    private static readonly int[] DelaySeconds = [1, 2, 4, 8, 8];
    private static readonly TimeSpan StableAfter = TimeSpan.FromMinutes(2);
    private static readonly string[] Recordings = [".mp4", ".mkv", ".avi", ".mov", ".webm", ".wmv", ".flv", ".mpg", ".mpeg", ".m4v", ".mp3"];
    private DateTimeOffset? _playingSince;

    /// <summary>A stream that never opened is tried once more; one that played and dropped gets every attempt.</summary>
    public int Limit => Played ? DelaySeconds.Length : 1;
    /// <summary>The picked stream has opened at least once.</summary>
    public bool Played { get; private set; }
    public int Attempt { get; private set; }

    /// <param name="failed">True for an error, false for a normal end of stream.</param>
    /// <param name="vod">Known to be a recording, whatever its address looks like.</param>
    public static bool Applies(string url, bool failed, bool vod = false)
    {
        var sep = url.IndexOf("://", StringComparison.Ordinal);
        if (sep < 0 || url.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return false;
        // A live channel has no real end. A film does: do not start it over when it finishes.
        var path = url.Split('?', '#')[0];
        return failed || !vod && !Recordings.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>For a channel the user picked.</summary>
    public void Reset()
    {
        Attempt = 0;
        Played = false;
        _playingSince = null;
    }

    public void Playing(DateTimeOffset now) => (Played, _playingSince) = (true, now);

    /// <returns>How long to wait before the next attempt, or null to give up.</returns>
    public TimeSpan? Next(DateTimeOffset now)
    {
        // Only a stream that held for two minutes starts over: one that keeps dying sooner is given up.
        if (_playingSince is { } since && now - since >= StableAfter) Attempt = 0;
        _playingSince = null;
        return Attempt < Limit ? TimeSpan.FromSeconds(DelaySeconds[Attempt++]) : null;
    }
}
