using System.Globalization;
using QuackTV.Core.Localization;

namespace QuackTV.Core.Playback;

/// <summary>What is playing and how it is going, from the engine's properties. Anything it does not know is left out.</summary>
public static class StreamInfo
{
    public static IReadOnlyList<(string Label, string Value)> Rows(Func<string, string?> get)
    {
        var size = get("video-params/w") is { } w && get("video-params/h") is { } h ? $"{w} × {h}" : null;
        // The short codec names: a long one would wrap and break the columns.
        var picture = Join(get("video-format") ?? get("video-codec"),
            get("video-params/hw-pixelformat") ?? get("video-params/pixelformat"), Rate(get("video-bitrate")));
        var sound = Join(get("audio-codec-name") ?? get("audio-codec"), Number(get("audio-params/samplerate"), "0", " Hz"),
            Number(get("audio-params/channel-count"), "0", " ch"), Rate(get("audio-bitrate")));
        var stated = Number(get("container-fps"), "0.##", " fps");
        var measured = Number(get("estimated-vf-fps"), "0.00", " fps");
        var frames = stated is not null && measured is not null ? L.F("{0} (now {1})", stated, measured) : stated ?? measured;
        var decoder = get("hwdec-current");
        var dropped = get("frame-drop-count") is { } screen ? L.F("{0} (decoder {1})", screen, get("decoder-frame-drop-count") ?? "0") : null;

        (string Label, string? Value)[] rows =
        [
            (L.T("Format"), get("file-format")?.Split(',')[0]),
            (L.T("Video"), picture),
            (L.T("Resolution"), size),
            (L.T("Frame rate"), frames),
            (L.T("Audio"), sound),
            (L.T("Encoder"), get("metadata/by-key/encoder")),
            (L.T("Decoding"), decoder is null or "" or "no" ? L.T("Software decoding") : decoder),
            (L.T("Dropped frames"), dropped),
            (L.T("Late frames"), get("vo-delayed-frame-count")),
            (L.T("Audio/video offset"), Number(get("avsync"), "+0.000;-0.000;0.000", " s")),
            (L.T("Buffered"), Number(get("demuxer-cache-duration"), "0.0", " s")),
        ];
        return rows.Where(r => !string.IsNullOrEmpty(r.Value)).Select(r => (r.Label, r.Value!)).ToList();
    }

    /// <summary>Two columns; they line up in a fixed-width font.</summary>
    public static string Columns(IReadOnlyList<(string Label, string Value)> rows)
    {
        var width = rows.Count == 0 ? 0 : rows.Max(r => r.Label.Length);
        return string.Join('\n', rows.Select(r => $"{r.Label.PadRight(width)}  {r.Value}"));
    }

    private static string Join(params string?[] parts) => string.Join(", ", parts.Where(p => !string.IsNullOrEmpty(p)));

    private static double? Parse(string? text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static string? Number(string? text, string format, string unit) =>
        Parse(text) is { } value ? value.ToString(format, CultureInfo.InvariantCulture) + unit : null;

    private static string? Rate(string? bits) =>
        Parse(bits) is { } value && value > 0 ? (value / 1000).ToString("0", CultureInfo.InvariantCulture) + " kbit/s" : null;
}
