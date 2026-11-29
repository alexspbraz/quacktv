using System.Text.RegularExpressions;

namespace QuackTV.Core.Epg;

/// <summary>The guide field holds several addresses; the Android app splits it the same way.</summary>
public static partial class GuideList
{
    public const int Max = 5;

    // A comma only separates when an address starts after it: queries are full of commas.
    [GeneratedRegex(@"[\r\n]+|,(?=\s*(?:https?|content)://)", RegexOptions.IgnoreCase)]
    private static partial Regex Separator();

    /// <summary>In order, without repeats, at most <paramref name="max"/>.</summary>
    public static IReadOnlyList<string> Split(string? field, int max = Max) =>
        Separator().Split(field ?? "").Select(a => a.Trim()).Where(a => a.Length > 0).Distinct().Take(max).ToArray();
}
