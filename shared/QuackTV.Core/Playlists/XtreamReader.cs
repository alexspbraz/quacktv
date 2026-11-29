using System.Globalization;
using System.Text.Json;
using QuackTV.Core.Localization;

namespace QuackTV.Core.Playlists;

/// <summary>The provider did not accept the account.</summary>
public sealed class LoginRefusedException(string message) : IOException(message);

/// <summary>
/// Reads the API's answers. They are untrusted and untidy: numbers arrive as strings, fields are null or missing.
/// Lists can be tens of megabytes, so they are read one element at a time.
/// </summary>
public static class XtreamReader
{
    /// <summary>Checks the answer to the login call.</summary>
    public static void CheckLogin(Stream answer, DateTimeOffset now)
    {
        JsonDocument document;
        try { document = JsonDocument.Parse(answer); }
        catch (JsonException) { throw new InvalidDataException(L.T("This server does not answer like an Xtream server.")); }
        using (document)
        {
            var info = Property(document.RootElement, "user_info") ?? default;
            var status = Text(info, "status") ?? "";
            if (Text(info, "auth") == "1"
                && (status.Equals("Expired", StringComparison.OrdinalIgnoreCase)
                    || long.TryParse(Text(info, "exp_date"), out var expires) && expires > 0 && expires < now.ToUnixTimeSeconds()))
                throw new LoginRefusedException(L.T("This account has expired."));
            if (Text(info, "auth") != "1" || status.Equals("Banned", StringComparison.OrdinalIgnoreCase)
                || status.Equals("Disabled", StringComparison.OrdinalIgnoreCase))
                throw new LoginRefusedException(L.T("The server refused the login. Check the username and password."));
        }
    }

    /// <summary>The objects of a list answer. A provider with nothing may send false, null or {} instead.</summary>
    public static IEnumerable<JsonElement> List(string file)
    {
        using var stream = File.OpenRead(file);
        var start = new byte[4096];
        var text = System.Text.Encoding.UTF8.GetString(start, 0, stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false))
            .TrimStart('﻿', ' ', '\r', '\n', '\t');
        if (stream.Length <= start.Length && text.TrimEnd() is "" or "false" or "null" or "{}") yield break;
        if (text[0] != '[') throw Unreadable();
        stream.Position = 0;

        using var items = JsonSerializer.DeserializeAsyncEnumerable<JsonElement>(stream).ToBlockingEnumerable().GetEnumerator();
        while (true)
        {
            try
            {
                if (!items.MoveNext()) yield break;
            }
            catch (JsonException)
            {
                throw Unreadable();
            }
            if (items.Current.ValueKind == JsonValueKind.Object) yield return items.Current;
        }
    }

    public static InvalidDataException Unreadable() => new(L.T("The server sent an unreadable answer."));

    public static Dictionary<string, string> Categories(string file)
    {
        var names = new Dictionary<string, string>();
        foreach (var c in List(file))
            if (Id(c, "category_id") is { } id && Text(c, "category_name") is { } name) names[id] = name;
        return names;
    }

    /// <returns>Null when the element is not an object or has no such property.</returns>
    public static JsonElement? Property(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v : null;

    /// <summary>A string or number as text; null for anything else or an empty string.</summary>
    public static string? Text(JsonElement e, string name) => Property(e, name) switch
    {
        { ValueKind: JsonValueKind.String } v => v.GetString()!.Trim() is { Length: > 0 } s ? s : null,
        { ValueKind: JsonValueKind.Number } v => v.GetRawText(),
        _ => null,
    };

    /// <summary>An id goes into an address, so only letters, digits, _ and - are accepted.</summary>
    public static string? Id(JsonElement e, string name) =>
        Text(e, name) is { Length: <= 64 } id && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-') ? id : null;

    public static int Int(JsonElement e, string name) =>
        int.TryParse(Text(e, name), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;

    /// <summary>A picture address, which may be relative to the server. Web addresses only.</summary>
    public static string? Picture(XtreamAccount account, JsonElement e, string name) =>
        Text(e, name) is { } address && Uri.TryCreate(new Uri(account.Server + "/"), address, out var full)
        && full.Scheme is "http" or "https" ? full.AbsoluteUri : null;

    private static ChannelEntry Entry(XtreamAccount account, Dictionary<string, string> categories, JsonElement item, string id,
        string url, ChannelKind kind) => new(Text(item, "name") ?? id, url)
    {
        Logo = Picture(account, item, "stream_icon"),
        Group = Id(item, "category_id") is { } category ? categories.GetValueOrDefault(category) : null,
        ChannelNumber = Text(item, "num"),
        Kind = kind,
    };

    public static IEnumerable<ChannelEntry> Live(XtreamAccount account, Dictionary<string, string> categories, string file)
    {
        foreach (var item in List(file))
            if (Id(item, "stream_id") is { } id)
                yield return Entry(account, categories, item, id, account.Live(id), ChannelKind.Live) with
                {
                    TvgId = Text(item, "epg_channel_id"),
                    Key = account.Key("live", id),
                };
    }

    /// <summary>One row per show; its episodes are asked for only when needed.</summary>
    public static IEnumerable<ChannelEntry> Shows(XtreamAccount account, Dictionary<string, string> categories, string file)
    {
        foreach (var item in List(file))
            if (Id(item, "series_id") is { } id)
            {
                var show = Entry(account, categories, item, id, "", ChannelKind.Vod);
                yield return show with
                {
                    Logo = Picture(account, item, "cover"), ChannelNumber = null,
                    Series = show.Name, SeriesId = id, Key = account.Key("series", id),
                };
            }
    }

    /// <summary>
    /// The episodes in a get_series_info answer. "episodes" is an object keyed by season, or sometimes a list; a show
    /// without any may send [] or nothing.
    /// </summary>
    public static List<ChannelEntry> Episodes(XtreamAccount account, string showId, string show, string group, string? logo, Stream answer)
    {
        JsonDocument document;
        try { document = JsonDocument.Parse(answer); }
        catch (JsonException) { throw Unreadable(); }
        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object) throw Unreadable();
            var seasons = Property(document.RootElement, "episodes") switch
            {
                { ValueKind: JsonValueKind.Object } e => e.EnumerateObject().Select(p => (Season: p.Name, List: p.Value)),
                { ValueKind: JsonValueKind.Array } e => e.EnumerateArray().Select(v => (Season: "", List: v)),
                _ => [],
            };
            var result = new List<ChannelEntry>();
            foreach (var (key, list) in seasons)
                foreach (var item in list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().ToArray() : [list])
                {
                    if (Id(item, "id") is not { } id) continue;
                    var season = Text(item, "season") is not null ? Int(item, "season")
                        : int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;
                    var number = Int(item, "episode_num");
                    var extension = Id(item, "container_extension") ?? "mp4";
                    result.Add(new ChannelEntry(Text(item, "title") ?? $"{show} - S{season:00}E{number:00}", account.Recording("series", id, extension))
                    {
                        Logo = (Property(item, "info") is { } info ? Picture(account, info, "movie_image") : null) ?? logo,
                        Group = group, Kind = ChannelKind.Vod, Key = account.Key("episode", id),
                        ResumeAs = account.ResumeAs("series", id, extension),
                        Series = show, SeriesId = showId, Season = season, Episode = number,
                    });
                }
            return result;
        }
    }

    public static IEnumerable<ChannelEntry> Films(XtreamAccount account, Dictionary<string, string> categories, string file)
    {
        foreach (var item in List(file))
            if (Id(item, "stream_id") is { } id)
            {
                var extension = Id(item, "container_extension") ?? "mp4";
                yield return Entry(account, categories, item, id, account.Recording("movie", id, extension), ChannelKind.Vod) with
                {
                    Key = account.Key("movie", id),
                    ResumeAs = account.ResumeAs("movie", id, extension),
                };
            }
    }
}
