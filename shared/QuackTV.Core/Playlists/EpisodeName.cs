using System.Globalization;
using System.Text.RegularExpressions;

namespace QuackTV.Core.Playlists;

/// <summary>"Show S01E02" in a recording's name. The Android app reads the same names (shared/testdata).</summary>
public static partial class EpisodeName
{
    // NonBacktracking: names are untrusted and can be very long. [0-9]: \d also takes other scripts' digits.
    [GeneratedRegex(@"^(.*?)[\s._-]+S([0-9]{1,2})[\s._-]*E([0-9]{1,4})\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Pattern();

    public static (string Show, int Season, int Episode)? Parse(string name)
    {
        var match = Pattern().Match(name);
        if (!match.Success) return null;
        var show = match.Groups[1].Value.Trim(' ', '\t', '.', '_', '-');
        return show.Length == 0 ? null
            : (show, int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture), int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture));
    }
}
