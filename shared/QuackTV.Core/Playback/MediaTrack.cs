using QuackTV.Core.Localization;
using System.Text.Json;

namespace QuackTV.Core.Playback;

/// <summary>An audio or subtitle track of what is playing.</summary>
public sealed record MediaTrack(string Type, int Id, string Label, bool Selected)
{
    /// <summary>Reads mpv's "track-list" property.</summary>
    public static IReadOnlyList<MediaTrack> Parse(string? json)
    {
        if (string.IsNullOrEmpty(json)) return [];
        try
        {
            using var document = JsonDocument.Parse(json);
            var result = new List<MediaTrack>();
            foreach (var t in document.RootElement.EnumerateArray())
            {
                var type = Text(t, "type");
                if (type is not ("audio" or "sub") || !t.TryGetProperty("id", out var id)) continue;
                var (title, language) = (Text(t, "title"), Text(t, "lang"));
                var label = title is null ? language ?? L.F("Track {0}", id.GetInt32()) : language is null ? title : $"{title} ({language})";
                result.Add(new MediaTrack(type, id.GetInt32(), label, t.TryGetProperty("selected", out var s) && s.GetBoolean()));
            }
            return result;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return [];
        }
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
