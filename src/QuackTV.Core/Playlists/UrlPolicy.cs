namespace QuackTV.Core.Playlists;

/// <summary>Gate for every address handed to the player: mpv also understands edl://, lavfi://, memory:// and friends.</summary>
public static class UrlPolicy
{
    private static readonly HashSet<string> Network = new(StringComparer.OrdinalIgnoreCase)
        { "http", "https", "rtsp", "rtmp", "rtmps", "udp", "rtp", "mms" };

    /// <param name="allowLocal">False for anything that came from a remote source (UNC paths leak Windows credentials).</param>
    public static bool IsAllowed(string? url, bool allowLocal = true)
    {
        if (string.IsNullOrWhiteSpace(url) || url.Any(char.IsControl)) return false;
        var sep = url.IndexOf("://", StringComparison.Ordinal);
        if (sep < 0) return allowLocal && Path.IsPathFullyQualified(url);
        var scheme = url[..sep];
        if (Network.Contains(scheme)) return url.Length > sep + 3;
        return allowLocal && scheme.Equals("file", StringComparison.OrdinalIgnoreCase);
    }
}
