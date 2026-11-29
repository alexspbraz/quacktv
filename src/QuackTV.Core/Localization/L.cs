using System.Globalization;

namespace QuackTV.Core.Localization;

/// <summary>
/// The app's text. The English sentence is the key, so code reads normally and anything untranslated appears in
/// English. The language is chosen once, at start.
/// </summary>
public static class L
{
    public const string English = "en", PortuguesePortugal = "pt-PT";

    private static IReadOnlyDictionary<string, string>? _table;

    /// <param name="language">"en", "pt-PT", or anything else to follow Windows' display language.</param>
    /// <returns>The language now in use.</returns>
    public static string Use(string language)
    {
        if (language != English && language != PortuguesePortugal)
            language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "pt" ? PortuguesePortugal : English;
        _table = language == PortuguesePortugal ? Portuguese.Table : null;
        return language;
    }

    public static string T(string english) => _table is not null && _table.TryGetValue(english, out var text) ? text : english;

    /// <summary>A sentence with {0} placeholders; numbers follow the current culture.</summary>
    public static string F(string english, params object?[] args) => string.Format(CultureInfo.CurrentCulture, T(english), args);
}
