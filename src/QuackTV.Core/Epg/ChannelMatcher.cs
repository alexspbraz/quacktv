using System.Text;
using System.Text.RegularExpressions;

namespace QuackTV.Core.Epg;

public sealed record MatchChannel(string Key, string? TvgId, string? TvgName, string Name);

/// <summary>Pairs playlist channels with guide channels: exact tvg-id first, then the cleaned-up name.</summary>
public static partial class ChannelMatcher
{
    private static readonly HashSet<string> Quality =
        ["hd", "fhd", "uhd", "sd", "4k", "hevc", "h264", "h265", "raw", "fullhd", "1080p", "720p", "576p", "480p"];

    /// <returns>Channel key to guide channel id, only for channels that matched.</returns>
    public static Dictionary<string, string> Match(IEnumerable<MatchChannel> channels, IEnumerable<EpgChannel> guide)
    {
        var byId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var byName = new Dictionary<string, List<string>>();
        foreach (var g in guide)
        {
            byId.TryAdd(g.Id, g.Id);
            foreach (var name in g.Names.Select(Clean).Where(n => n.Length > 0).Distinct())
            {
                if (!byName.TryGetValue(name, out var ids)) byName[name] = ids = [];
                ids.Add(g.Id);
            }
        }

        var result = new Dictionary<string, string>();
        foreach (var c in channels)
        {
            var id = c.TvgId is not null && byId.TryGetValue(c.TvgId, out var exact) ? exact
                : ByName(c.TvgName, c.TvgId, byName) ?? ByName(c.Name, c.TvgId, byName);
            if (id is not null) result[c.Key] = id;
        }
        return result;
    }

    private static string? ByName(string? name, string? tvgId, Dictionary<string, List<string>> byName)
    {
        if (name is null || !byName.TryGetValue(Clean(name), out var candidates)) return null;
        var country = Country(tvgId);
        if (country is null) return candidates[0];
        // Namesakes in other countries have other schedules.
        return candidates.FirstOrDefault(id => Country(id) == country) ?? candidates.FirstOrDefault(id => Country(id) is null);
    }

    private static string? Country(string? id) =>
        id is { Length: > 3 } && id[^3] == '.' && char.IsAsciiLetter(id[^2]) && char.IsAsciiLetter(id[^1])
            ? id[^2..].ToLowerInvariant() : null;

    /// <summary>"PT: SIC Notícias FHD [Geo]" becomes "sicnoticias".</summary>
    private static string Clean(string name)
    {
        var text = Prefix().Replace(Bracketed().Replace(TextFold.Fold(name), " ").Trim(), "");
        var result = new StringBuilder();
        // "+1" is a different schedule, not a quality tag, so the plus survives.
        foreach (var token in Separators().Split(text.Replace("+", " plus ")))
            if (!Quality.Contains(token)) result.Append(token);
        return result.ToString();
    }

    [GeneratedRegex(@"\[[^\]]*\]|\([^)]*\)")]
    private static partial Regex Bracketed();

    // "uk:", "|us|", "pt - "
    [GeneratedRegex(@"^(\|[a-z]{2,3}\|\s*|[a-z]{2,3}\s*[:|]\s*|[a-z]{2}\s+-\s+)")]
    private static partial Regex Prefix();

    [GeneratedRegex(@"[^\p{L}\p{Nd}]+")]
    private static partial Regex Separators();
}
