using System.Text.Json;
using QuackTV.Core.Localization;
using QuackTV.Core.Playlists;

namespace QuackTV.Core.Playback;

/// <summary>
/// Licensed playback for one playlist, as the user typed it: which system, the provider's license server and the
/// headers it wants. Nothing here ever comes from a playlist's own tags, and no content keys are accepted.
/// </summary>
/// <param name="System">"widevine" or "playready".</param>
/// <param name="Headers">"Name: value" lines, sent with license requests only.</param>
public sealed record DrmSettings(string System, string License, string Headers = "")
{
    [global::System.Text.Json.Serialization.JsonIgnore]
    public string SystemName => System == "playready" ? "PlayReady" : "Widevine";

    /// <summary>The channels of the playlist that go to the protected player: those marked protected, and DASH.</summary>
    public static bool Handles(ChannelEntry channel) =>
        channel.IsProtected || channel.Url.Split('?', '#')[0].EndsWith(".mpd", StringComparison.OrdinalIgnoreCase);

    /// <returns>What is wrong with the settings, or null.</returns>
    public string? Problem()
    {
        if (System is not ("widevine" or "playready")) return L.T("Choose Widevine or PlayReady.");
        if (!Uri.TryCreate(License, UriKind.Absolute, out var uri) || uri.Scheme != "https")
            return L.T("The license server must be an https address.");
        foreach (var line in Lines())
        {
            var colon = line.IndexOf(':');
            if (colon <= 0 || line[..colon].Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')) || line.Any(char.IsControl))
                return L.T("Write each header on its own line as Name: value.");
        }
        return null;
    }

    public Dictionary<string, string> HeaderValues()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in Lines())
            if (line.IndexOf(':') is var colon and > 0) result[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        return result;
    }

    private IEnumerable<string> Lines() => (Headers ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0);

    public string ToJson() => JsonSerializer.Serialize(this);

    public static DrmSettings? FromJson(string? json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try { return JsonSerializer.Deserialize<DrmSettings>(json) is { } read && read.Problem() is null ? read : null; }
        catch (JsonException) { return null; }
    }
}

/// <param name="Kind">"playing", "paused", "buffering", "ended" or "error".</param>
/// <param name="Code">For errors: "license", "unsupported", "network", "runtime", "insecure" or "other".</param>
public sealed record ProtectedState(string Kind, double Position = 0, double Duration = 0, string? Code = null);

/// <summary>A second player for licensed streams, where the platform has one. The app's controls drive it.</summary>
public interface IProtectedPlayer
{
    void Play(DrmSettings drm, string url, double volume, bool muted);
    void SetPaused(bool paused);
    void SetVolume(double volume, bool muted);
    void Seek(double seconds);
    void Stop();
    event Action<ProtectedState>? State;
}
