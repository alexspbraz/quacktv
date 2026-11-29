using QuackTV.Core.Localization;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace QuackTV.Core.Playlists;

/// <summary>The numbers are stored in the library.</summary>
public enum ChannelKind { Live = 0, Vod = 1, Radio = 2 }

public sealed record ChannelEntry(string Name, string Url)
{
    public string? TvgId { get; init; }
    public string? TvgName { get; init; }
    public string? Logo { get; init; }
    public string? Group { get; init; }
    public string? Language { get; init; }
    public string? Country { get; init; }
    public double Shift { get; init; }
    public string? ChannelNumber { get; init; }
    public string? UserAgent { get; init; }
    public string? Referrer { get; init; }
    /// <summary>"Name: value" lines.</summary>
    public string? Headers { get; init; }
    /// <summary>Live TV, a recording (film, episode), or radio and music.</summary>
    public ChannelKind Kind { get; init; }
    /// <summary>The playlist marks it as DRM-protected, which is not supported.</summary>
    public bool IsProtected { get; init; }
    /// <summary>The user's licensed playback settings for the playlist, filled in when a stored channel is played.</summary>
    public Playback.DrmSettings? Drm { get; init; }
    /// <summary>The channel key, where the address must not decide it (an Xtream address holds the password).</summary>
    public string? Key { get; init; }
    /// <summary>What the resume point is kept under instead of the address, for the same reason.</summary>
    public string? ResumeAs { get; init; }
    // Xtream shows and episodes only; M3U episodes are worked out from the name by the library.
    public string? Series { get; init; }
    public int? Season { get; init; }
    public int? Episode { get; init; }
    public string? SeriesId { get; init; }
}

/// <summary>Streaming M3U / extended M3U reader. Everything in the file is untrusted text.</summary>
public sealed class M3uParser(UrlSource source, Uri baseAddress)
{
    private const int MaxLineBytes = 64 * 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public string? EpgUrl { get; private set; }
    /// <summary>Entries dropped because their address is not allowed.</summary>
    public int Rejected { get; private set; }

    private sealed class Pending
    {
        public readonly Dictionary<string, string> Attributes = new(StringComparer.OrdinalIgnoreCase);
        public readonly SortedDictionary<string, string> Headers = new(StringComparer.Ordinal);
        public string Title = "";
        public bool HasInfo;
        public bool Protected;
        public double Duration;
        public string? Group, UserAgent, Referrer;
    }

    public IEnumerable<ChannelEntry> Parse(Stream stream)
    {
        var pending = new Pending();
        var globalShift = 0d;
        var first = true;

        foreach (var raw in ReadLines(stream))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (first && line[0] == '<') throw new InvalidDataException(L.T("This is a web page, not a playlist."));
            first = false;

            if (line[0] != '#')
            {
                var entry = CreateEntry(line, pending, globalShift);
                pending = new Pending();
                if (entry is not null) yield return entry;
            }
            else if (line.StartsWith("#EXT-X-TARGETDURATION", StringComparison.Ordinal) ||
                     line.StartsWith("#EXT-X-STREAM-INF", StringComparison.Ordinal))
                throw new InvalidDataException(L.T("This is a single stream, not a channel list. Play its address instead."));
            else if (StartsWith(line, "#EXTM3U", out var header))
            {
                var attributes = new Pending();
                ParseAttributes("0 " + header, attributes);
                EpgUrl = attributes.Attributes.GetValueOrDefault("url-tvg") ?? attributes.Attributes.GetValueOrDefault("x-tvg-url");
                globalShift = Number(attributes.Attributes.GetValueOrDefault("tvg-shift"));
            }
            else if (StartsWith(line, "#EXTINF:", out var info))
            {
                if (pending.HasInfo) pending = new Pending(); // the previous entry never got an address
                ParseAttributes(info, pending);
                pending.HasInfo = true;
            }
            else if (StartsWith(line, "#EXTGRP:", out var group)) pending.Group = group.Trim();
            else if (StartsWith(line, "#EXTVLCOPT:", out var option)) ParseVlcOption(option, pending);
            else if (StartsWith(line, "#EXTHTTP:", out var json)) ParseHttpJson(json, pending);
            // Only the fact is noted; licence addresses and keys are not read or kept.
            else if (StartsWith(line, "#KODIPROP:", out var property) &&
                     (property.Contains(".license_", StringComparison.OrdinalIgnoreCase) || property.Contains(".drm", StringComparison.OrdinalIgnoreCase)))
                pending.Protected = true;
        }
    }

    private ChannelEntry? CreateEntry(string line, Pending pending, double globalShift)
    {
        var url = line;
        var pipe = url.IndexOf('|');
        if (pipe > 0 && url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            // Kodi style: address|User-Agent=...&Referer=...
            foreach (var pair in url[(pipe + 1)..].Split('&'))
            {
                var eq = pair.IndexOf('=');
                if (eq > 0) SetHeader(pending, pair[..eq], Uri.UnescapeDataString(pair[(eq + 1)..]));
            }
            url = url[..pipe];
        }

        // A relative address only makes sense after #EXTINF; otherwise stray text would become channels.
        if (!url.Contains("://") && !Path.IsPathFullyQualified(url) && pending.HasInfo &&
            Uri.TryCreate(baseAddress, url, out var resolved))
            url = resolved is { IsFile: true, IsUnc: false } ? resolved.LocalPath : resolved.AbsoluteUri;

        if (!UrlPolicy.IsAllowed(url, source))
        {
            Rejected++;
            return null;
        }

        var a = pending.Attributes;
        var name = pending.Title.Length > 0 ? pending.Title : Value(a, "tvg-name") ?? NameFromUrl(url);
        return new ChannelEntry(name, url)
        {
            TvgId = Value(a, "tvg-id"),
            TvgName = Value(a, "tvg-name"),
            Logo = Value(a, "tvg-logo"),
            Group = Value(a, "group-title") ?? pending.Group,
            Language = Value(a, "tvg-language"),
            Country = Value(a, "tvg-country"),
            Shift = a.ContainsKey("tvg-shift") ? Number(a["tvg-shift"]) : globalShift,
            ChannelNumber = Value(a, "tvg-chno"),
            UserAgent = pending.UserAgent,
            Referrer = pending.Referrer,
            Headers = pending.Headers.Count == 0 ? null : string.Join('\n', pending.Headers.Select(h => $"{h.Key}: {h.Value}")),
            Kind = Classify(url, pending),
            IsProtected = pending.Protected,
        };
    }

    /// <summary>"-1 key="value" key=value,Title". Tolerates unclosed quotes and stray tokens.</summary>
    private static void ParseAttributes(string s, Pending into)
    {
        var i = 0;
        while (i < s.Length && s[i] != ',' && !char.IsWhiteSpace(s[i])) i++; // duration
        into.Duration = double.TryParse(s.AsSpan(0, i), CultureInfo.InvariantCulture, out var seconds) ? seconds : 0;

        while (i < s.Length)
        {
            if (char.IsWhiteSpace(s[i])) { i++; continue; }
            if (s[i] == ',') { into.Title = s[(i + 1)..].Trim(); return; }

            var keyStart = i;
            while (i < s.Length && s[i] != '=' && s[i] != ',' && !char.IsWhiteSpace(s[i])) i++;
            if (i >= s.Length || s[i] != '=') continue;
            var key = s[keyStart..i];
            i++;

            if (i < s.Length && s[i] == '"')
            {
                var end = s.IndexOf('"', i + 1);
                if (end < 0)
                {
                    var comma = s.LastIndexOf(',');
                    if (comma > i)
                    {
                        into.Attributes[key] = s[(i + 1)..comma];
                        into.Title = s[(comma + 1)..].Trim();
                    }
                    return;
                }
                into.Attributes[key] = s[(i + 1)..end];
                i = end + 1;
            }
            else
            {
                var start = i;
                while (i < s.Length && s[i] != ',' && !char.IsWhiteSpace(s[i])) i++;
                into.Attributes[key] = s[start..i];
            }
        }
    }

    private static readonly string[] VideoFiles = [".mp4", ".mkv", ".avi", ".mov", ".wmv", ".flv", ".webm", ".mpg", ".mpeg", ".m4v"];

    private static readonly string[] AudioFiles = [".mp3", ".aac", ".m4a", ".ogg", ".opus", ".flac", ".wma"];

    // Only signs the playlist or address gives. A group called "Movies" may well hold live film channels.
    private static ChannelKind Classify(string url, Pending pending)
    {
        var a = pending.Attributes;
        var type = (Value(a, "tvg-type") ?? Value(a, "type"))?.ToLowerInvariant();
        var path = url.Split('?', '#')[0];
        if (string.Equals(Value(a, "radio"), "true", StringComparison.OrdinalIgnoreCase) || type is "radio" or "music"
            || AudioFiles.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase))) return ChannelKind.Radio;
        var recording = type is "movie" or "movies" or "series" or "vod"
            || string.Equals(Value(a, "media"), "true", StringComparison.OrdinalIgnoreCase) || pending.Duration > 0
            || path.Contains("/movie/", StringComparison.OrdinalIgnoreCase) || path.Contains("/series/", StringComparison.OrdinalIgnoreCase)
            || VideoFiles.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));
        return recording ? ChannelKind.Vod : ChannelKind.Live;
    }

    private static void ParseVlcOption(string option, Pending pending)
    {
        var eq = option.IndexOf('=');
        if (eq <= 0) return;
        var key = option[..eq].Trim();
        if (key.StartsWith("http-", StringComparison.OrdinalIgnoreCase)) SetHeader(pending, key[5..], option[(eq + 1)..].Trim());
    }

    private static void ParseHttpJson(string json, Pending pending)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return;
            foreach (var property in document.RootElement.EnumerateObject())
                if (property.Value.ValueKind == JsonValueKind.String)
                    SetHeader(pending, property.Name, property.Value.GetString()!);
        }
        catch (JsonException)
        {
            // malformed options are ignored; the channel itself is still usable
        }
    }

    // The only things a playlist may influence about a request.
    private static void SetHeader(Pending pending, string name, string value)
    {
        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"') value = value[1..^1];
        if (value.Length == 0 || value.Any(char.IsControl)) return;
        switch (name.ToLowerInvariant())
        {
            case "user-agent": pending.UserAgent = value; break;
            case "referrer" or "referer": pending.Referrer = value; break;
            // mpv takes extra headers as a comma separated list, so a comma would start a new header.
            case "origin" when !value.Contains(','): pending.Headers["Origin"] = value; break;
            case "cookie" when !value.Contains(','): pending.Headers["Cookie"] = value; break;
        }
    }

    private static string? Value(Dictionary<string, string> attributes, string key) =>
        attributes.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;

    private static double Number(string? text) =>
        double.TryParse(text, CultureInfo.InvariantCulture, out var n) && Math.Abs(n) <= 24 ? n : 0;

    private static string NameFromUrl(string url)
    {
        var path = url.Split('?', '#')[0].TrimEnd('/', '\\');
        var name = Path.GetFileNameWithoutExtension(path[(path.LastIndexOfAny(['/', '\\']) + 1)..]);
        return name.Length > 0 ? name : "Channel";
    }

    private static bool StartsWith(string line, string prefix, out string rest)
    {
        var match = line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        rest = match ? line[prefix.Length..] : "";
        return match;
    }

    // Own line splitting: a hostile file without line breaks must not be buffered whole, and encodings get mixed.
    private static IEnumerable<string> ReadLines(Stream stream)
    {
        var buffer = new byte[64 * 1024];
        var line = new MemoryStream();
        var tooLong = false;
        var firstLine = true;
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            var start = 0;
            while (start < read)
            {
                var newline = Array.IndexOf(buffer, (byte)'\n', start, read - start);
                var count = (newline < 0 ? read : newline) - start;
                if (!tooLong && line.Length + count <= MaxLineBytes) line.Write(buffer, start, count);
                else tooLong = true;
                if (newline < 0) break;

                if (!tooLong) yield return Decode(line, ref firstLine);
                line.SetLength(0);
                tooLong = false;
                start = newline + 1;
            }
        }
        if (!tooLong && line.Length > 0) yield return Decode(line, ref firstLine);
    }

    private static string Decode(MemoryStream line, ref bool firstLine)
    {
        var bytes = line.GetBuffer().AsSpan(0, (int)line.Length);
        if (firstLine && bytes.StartsWith("﻿"u8)) bytes = bytes[3..];
        firstLine = false;
        try { return StrictUtf8.GetString(bytes); }
        catch (DecoderFallbackException) { return Encoding.Latin1.GetString(bytes); }
    }
}
