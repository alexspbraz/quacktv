using System.Text.Json;
using QuackTV.Core.Logging;
using QuackTV.Core.Playlists;
using QuackTV.Core.Settings;

namespace QuackTV.Core.Net;

/// <summary>Asks GitHub whether a newer release exists. Only when the user has switched it on, at most once a day.</summary>
public static class UpdateCheck
{
    /// <summary>The only address ever opened: nothing from the answer is used but version numbers.</summary>
    public const string Page = "https://github.com/alexspbraz/quacktv/releases";
    private const string List = "https://api.github.com/repos/alexspbraz/quacktv/releases?per_page=30";

    /// <param name="line">The tag prefix of this app's releases, such as "desktop-v".</param>
    /// <returns>The newest published version above <paramref name="current"/>, or null.</returns>
    public static Version? Newer(string json, string line, Version current)
    {
        var mine = new Version(current.Major, current.Minor, Math.Max(0, current.Build));
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array) return null;
            Version? newest = null;
            foreach (var release in document.RootElement.EnumerateArray())
            {
                if (release.ValueKind != JsonValueKind.Object || Flag(release, "draft") || Flag(release, "prerelease")) continue;
                if (!release.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String) continue;
                var name = tag.GetString()!;
                if (!name.StartsWith(line, StringComparison.Ordinal) || !Version.TryParse(name[line.Length..], out var found) || found.Build < 0) continue;
                if (found > mine && (newest is null || found > newest)) newest = found;
            }
            return newest;
        }
        catch (JsonException)
        {
            return null;
        }

        static bool Flag(JsonElement release, string property) =>
            release.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.True;
    }

    public static bool Due(AppSettings settings, DateTimeOffset now) =>
        settings.CheckForUpdates && (settings.LastUpdateCheck is not { } last || now - last >= TimeSpan.FromDays(1) || last > now);

    /// <summary>The newer version, if a check is due and finds one. A failure only goes to the log.</summary>
    public static async Task<Version?> RunAsync(AppSettings settings, string line, Version current)
    {
        if (!Due(settings, DateTimeOffset.UtcNow)) return null;
        settings.LastUpdateCheck = DateTimeOffset.UtcNow;
        try
        {
            using var http = PlaylistService.CreateHttpClient();
            http.MaxResponseContentBufferSize = 4 * 1024 * 1024;
            return Newer(await http.GetStringAsync(List), line, current);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Log.Warn($"update check failed: {ex.Message}");
            return null;
        }
    }
}
