using System.Text.RegularExpressions;

namespace QuackTV.Core.Logging;

/// <summary>
/// Strips credentials before anything is written. IPTV addresses carry the account password in the user part,
/// the query or the path, and no pattern can tell which path segments are secret, so addresses keep only
/// scheme, host and extension.
/// </summary>
public static partial class Redactor
{
    public static string Redact(string text)
    {
        text = Address().Replace(text, m =>
        {
            var authority = m.Groups[2].Value;
            authority = authority[(authority.LastIndexOf('@') + 1)..];
            var rest = m.Groups[3].Value;
            var trailing = rest.Length > 0 && rest[^1] is ':' or '.' or ',' or ')' ? rest[^1].ToString() : "";
            var extension = Extension().Match(rest[..(rest.Length - trailing.Length)].Split('?', '#')[0]).Value;
            return m.Groups[1].Value + authority + (rest.Length > 1 ? "/…" + extension : "") + trailing;
        });
        text = AccountPath().Replace(text, "/$1/…");
        text = Header().Replace(text, "$1: …");
        return Secret().Replace(text, "$1=…");
    }

    [GeneratedRegex("""\b([a-z][a-z0-9+.-]*://)([^\s/?#"']*)([^\s"']*)""", RegexOptions.IgnoreCase)]
    private static partial Regex Address();

    [GeneratedRegex(@"\.(m3u8?|ts|mp4|mkv|avi|mpd|xml|gz)$", RegexOptions.IgnoreCase)]
    private static partial Regex Extension();

    // The same paths without a scheme, as network libraries print them.
    [GeneratedRegex("""/(live|movie|series|timeshift)/[^\s"']+""", RegexOptions.IgnoreCase)]
    private static partial Regex AccountPath();

    [GeneratedRegex(@"\b(cookie|set-cookie|authorization|proxy-authorization)\s*:\s*[^\r\n]+", RegexOptions.IgnoreCase)]
    private static partial Regex Header();

    [GeneratedRegex("""\b(user(?:name)?|u|pass(?:word)?|pwd|p|token|key|auth|apikey|api_key|sig|signature)=[^&\s"']+""", RegexOptions.IgnoreCase)]
    private static partial Regex Secret();
}
