using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace QuackTV.Core.Localization;

/// <summary>A language the app can show. <paramref name="Strings"/> maps the English text to the translation.</summary>
public sealed record Language(string Code, string Name, IReadOnlyDictionary<string, string> Strings);

/// <summary>
/// The app's text. The English sentence is the key, so code reads normally and anything untranslated appears in
/// English. Each other language is one JSON file in Localization\Languages (see docs\TRANSLATING.md); files in a
/// "languages" folder beside the program are read too, so a translation can be tried without building.
/// </summary>
public static class L
{
    public const string English = "en";
    private const string Prefix = "lang.";

    private static IReadOnlyDictionary<string, string>? _table;

    public static IReadOnlyList<Language> Available(string? folder = null)
    {
        var found = new SortedDictionary<string, Language>(StringComparer.OrdinalIgnoreCase);
        var assembly = Assembly.GetExecutingAssembly();
        foreach (var resource in assembly.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var reader = new StreamReader(stream);
            Add(resource[Prefix.Length..^".json".Length], reader.ReadToEnd());
        }
        folder ??= Path.Combine(AppContext.BaseDirectory, "languages");
        if (Directory.Exists(folder))
            foreach (var file in Directory.GetFiles(folder, "*.json"))
                try { Add(Path.GetFileNameWithoutExtension(file), File.ReadAllText(file)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return found.Values.ToList();

        void Add(string code, string json)
        {
            if (code != "template" && Parse(code, json) is { } language) found[code] = language;
        }
    }

    /// <returns>The language, or null if the file is not a usable translation.</returns>
    public static Language? Parse(string code, string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var name = document.RootElement.GetProperty("name").GetString();
            var strings = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var entry in document.RootElement.GetProperty("strings").EnumerateObject())
                if (entry.Value.GetString() is { Length: > 0 } text) strings[entry.Name] = text; // empty: not done yet
            return string.IsNullOrWhiteSpace(name) ? null : new Language(code, name, strings);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <param name="setting">A language code, "en", or anything else to follow Windows' display language.</param>
    /// <returns>The code now in use.</returns>
    public static string Use(string setting, string? folder = null)
    {
        var all = Available(folder);
        var chosen = all.FirstOrDefault(l => l.Code.Equals(setting, StringComparison.OrdinalIgnoreCase));
        if (chosen is null && setting != English)
        {
            var windows = CultureInfo.CurrentUICulture;
            chosen = all.FirstOrDefault(l => l.Code.Equals(windows.Name, StringComparison.OrdinalIgnoreCase))
                ?? all.FirstOrDefault(l => l.Code.Split('-')[0].Equals(windows.TwoLetterISOLanguageName, StringComparison.OrdinalIgnoreCase));
        }
        _table = chosen?.Strings;
        return chosen?.Code ?? English;
    }

    public static string T(string english) => _table is not null && _table.TryGetValue(english, out var text) ? text : english;

    /// <summary>A sentence with {0} placeholders; numbers follow the current culture.</summary>
    public static string F(string english, params object?[] args)
    {
        try
        {
            return string.Format(CultureInfo.CurrentCulture, T(english), args);
        }
        catch (FormatException)
        {
            return string.Format(CultureInfo.CurrentCulture, english, args); // a mistake in a translation
        }
    }
}
