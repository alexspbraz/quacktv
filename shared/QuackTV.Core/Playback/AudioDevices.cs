using System.Text.Json;

namespace QuackTV.Core.Playback;

public static class AudioDevices
{
    /// <summary>Description and mpv name of each output, asked from a throwaway engine with no window.</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> List()
    {
        try
        {
            using var probe = new MpvPlayer(0, new Dictionary<string, string> { ["vo"] = "null" });
            using var devices = JsonDocument.Parse(probe.Get("audio-device-list") ?? "[]");
            return devices.RootElement.EnumerateArray()
                .Select(d => KeyValuePair.Create(d.GetProperty("description").GetString() ?? "", d.GetProperty("name").GetString() ?? ""))
                .Where(d => d.Value != "auto")
                .ToList();
        }
        catch (Exception ex) when (ex is DllNotFoundException or InvalidOperationException or JsonException or KeyNotFoundException)
        {
            return [];
        }
    }
}
