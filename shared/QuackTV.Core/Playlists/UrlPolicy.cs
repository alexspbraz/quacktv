using System.Text.RegularExpressions;

namespace QuackTV.Core.Playlists;

/// <summary>Where an address came from, which decides how far it is trusted.</summary>
public enum UrlSource { Typed, LocalPlaylist, RemotePlaylist }

/// <summary>Gate for every address handed to the player: mpv also understands edl://, lavfi://, memory:// and friends.</summary>
public static partial class UrlPolicy
{
    private static readonly HashSet<string> Network = new(StringComparer.OrdinalIgnoreCase)
        { "http", "https", "rtsp", "rtmp", "rtmps", "udp", "rtp", "mms" };

    /// <summary>"C:\..." or "file:///C:/...": a drive letter, so never a UNC share (which leaks Windows credentials).</summary>
    [GeneratedRegex(@"^(file:///)?[a-z]:[\\/]", RegexOptions.IgnoreCase)]
    private static partial Regex DrivePath();

    /// <summary>"/..." or "file:///...": one leading slash, so never "//server/share".</summary>
    [GeneratedRegex(@"^(file://)?/(?!/)", RegexOptions.IgnoreCase)]
    private static partial Regex UnixPath();

    public static bool IsAllowed(string? url, UrlSource source = UrlSource.Typed)
    {
        if (string.IsNullOrWhiteSpace(url) || url.Any(char.IsControl)) return false;
        var sep = url.IndexOf("://", StringComparison.Ordinal);
        if (sep >= 0)
        {
            var scheme = url[..sep];
            if (Network.Contains(scheme)) return url.Length > sep + 3;
            if (!scheme.Equals("file", StringComparison.OrdinalIgnoreCase)) return false;
        }
        return source switch
        {
            UrlSource.Typed => sep >= 0 || Path.IsPathFullyQualified(url),
            UrlSource.LocalPlaylist => (OperatingSystem.IsWindows() ? DrivePath() : UnixPath()).IsMatch(url),
            _ => false,
        };
    }
}
