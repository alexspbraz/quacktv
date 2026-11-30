using System.Globalization;
using QuackTV.Core.Localization;

namespace QuackTV.Core.Playback;

/// <summary>Turns the engine's properties into text. Anything the engine does not know is left out.</summary>
public static class StreamInfo
{
    public static string Properties(Func<string, string?> get)
    {
        var size = get("video-params/w") is { } w && get("video-params/h") is { } h ? $"{w} × {h}" : null;
        var sound = Join(get("audio-codec"), Number(get("audio-params/samplerate"), "0", " Hz"),
            Number(get("audio-params/channel-count"), "0", " ch"), Rate(get("audio-bitrate")));
        var decoder = get("hwdec-current");
        return Lines(
            (L.T("Format"), get("file-format")),
            (L.T("Video"), Join(get("video-codec"), get("video-params/hw-pixelformat") ?? get("video-params/pixelformat"), Rate(get("video-bitrate")))),
            (L.T("Resolution"), size),
            (L.T("Frame rate"), Number(get("container-fps") ?? get("estimated-vf-fps"), "0.##", " fps")),
            (L.T("Audio"), sound),
            (L.T("Encoder"), get("metadata/by-key/encoder")),
            (L.T("Decoding"), decoder is null or "" or "no" ? L.T("Software decoding") : decoder));
    }

    public static string Statistics(Func<string, string?> get) => Lines(
        (L.T("Frame rate"), Number(get("estimated-vf-fps"), "0.00", " fps")),
        (L.T("Dropped frames"), get("frame-drop-count")),
        (L.T("Frames dropped by the decoder"), get("decoder-frame-drop-count")),
        (L.T("Late frames"), get("vo-delayed-frame-count")),
        (L.T("Audio/video offset"), Number(get("avsync"), "+0.000;-0.000;0.000", " s")),
        (L.T("Buffered"), Number(get("demuxer-cache-duration"), "0.0", " s")));

    private static string Lines(params (string Label, string? Value)[] lines) =>
        string.Join('\n', lines.Where(l => !string.IsNullOrEmpty(l.Value)).Select(l => $"{l.Label}: {l.Value}"));

    private static string Join(params string?[] parts) => string.Join(", ", parts.Where(p => !string.IsNullOrEmpty(p)));

    private static double? Parse(string? text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static string? Number(string? text, string format, string unit) =>
        Parse(text) is { } value ? value.ToString(format, CultureInfo.InvariantCulture) + unit : null;

    private static string? Rate(string? bits) =>
        Parse(bits) is { } value && value > 0 ? (value / 1000).ToString("0", CultureInfo.InvariantCulture) + " kbit/s" : null;
}
