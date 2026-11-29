using System.Security.Cryptography;
using System.Text;

namespace QuackTV.Core.Playlists;

/// <summary>
/// An Xtream Codes login. It is stored as an ordinary playlist source, <c>server/player_api.php?username=&amp;password=</c>,
/// so it needs nothing of its own in the library or in a backup.
/// </summary>
/// <param name="Server">Scheme, host, port and any path, without a closing slash.</param>
public sealed record XtreamAccount(string Server, string User, string Password)
{
    private const string Api = "/player_api.php";

    /// <returns>Null when the source is anything else, including a get.php M3U link.</returns>
    public static XtreamAccount? Parse(string source)
    {
        if (!Web(source, out var uri) || !uri.AbsolutePath.EndsWith(Api, StringComparison.OrdinalIgnoreCase)) return null;
        var user = "";
        var password = "";
        foreach (var pair in uri.Query.TrimStart('?').Split('&'))
        {
            var eq = pair.IndexOf('=');
            if (eq <= 0) continue;
            var value = Uri.UnescapeDataString(pair[(eq + 1)..].Replace('+', ' '));
            if (pair[..eq] == "username") user = value;
            else if (pair[..eq] == "password") password = value;
        }
        return user.Length == 0 || password.Length == 0 ? null
            : new XtreamAccount(uri.GetLeftPart(UriPartial.Path)[..^Api.Length], user, password);
    }

    /// <summary>From what a person typed. "host:port" is enough for the server; so is a pasted API or M3U link.</summary>
    public static XtreamAccount? From(string server, string user, string password)
    {
        server = server.Trim();
        if (server.Length == 0 || user.Length == 0 || password.Length == 0) return null;
        if (!server.Contains("://")) server = "http://" + server;
        if (!Web(server, out var uri)) return null;
        var path = uri.GetLeftPart(UriPartial.Path);
        foreach (var file in new[] { Api, "/get.php", "/xmltv.php" })
            if (path.EndsWith(file, StringComparison.OrdinalIgnoreCase)) path = path[..^file.Length];
        return new XtreamAccount(path.TrimEnd('/'), user, password);
    }

    private static bool Web(string address, out Uri uri) =>
        Uri.TryCreate(address, UriKind.Absolute, out uri!) && uri.Scheme is "http" or "https" && uri.Host.Length > 0;

    private string Query => $"username={Uri.EscapeDataString(User)}&password={Uri.EscapeDataString(Password)}";
    private string Path => $"{Uri.EscapeDataString(User)}/{Uri.EscapeDataString(Password)}";

    public string Source => $"{Server}{Api}?{Query}";
    public string Guide => $"{Server}/xmltv.php?{Query}";
    public string Call(string? action) => action is null ? Source : $"{Source}&action={action}";

    public string Live(string id) => $"{Server}/live/{Path}/{id}.ts";
    /// <param name="kind">"movie" or "series".</param>
    public string Recording(string kind, string id, string extension) => $"{Server}/{kind}/{Path}/{id}.{extension}";
    /// <summary>The recording's address without the login: what its resume point is kept under.</summary>
    public string ResumeAs(string kind, string id, string extension) => $"{Server}/{kind}/{id}.{extension}";

    /// <summary>
    /// A channel key that does not change with the password. The port is always written; the Android app must derive
    /// the same text.
    /// </summary>
    /// <param name="kind">"live", "movie", "series" or "episode".</param>
    public string Key(string kind, string id)
    {
        var uri = new Uri(Server);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"xtream\n{uri.Host.ToLowerInvariant()}:{uri.Port}\n{kind}\n{id}")), 0, 16);
    }
}
