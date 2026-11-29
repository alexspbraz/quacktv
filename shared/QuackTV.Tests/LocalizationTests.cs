using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using QuackTV.Core.Localization;

namespace QuackTV.Tests;

/// <summary>Reads the source: new text without a translation, or typed straight into a view, fails here.</summary>
public partial class LocalizationTests
{
    private static readonly string Source = FindSource();

    private static string FindSource()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "QuackTV.slnx"))) dir = dir.Parent;
        return dir!.FullName;
    }

    // The app's own source: the shared code and each desktop interface. Android has its own check.
    private static IEnumerable<string> Files(string pattern) => new[] { "shared", "windows", "linux" }
        .Select(folder => Path.Combine(Source, folder)).Where(Directory.Exists)
        .SelectMany(folder => Directory.EnumerateFiles(folder, pattern, SearchOption.AllDirectories))
        .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(part => part is "obj" or "bin" || part.EndsWith(".Tests")));

    private static IEnumerable<string> Views() => Files("*.xaml").Concat(Files("*.axaml"));

    private static IEnumerable<string> UsedKeys()
    {
        foreach (var file in Files("*.cs"))
            foreach (Match m in CodeKey().Matches(File.ReadAllText(file)))
                yield return Regex.Unescape(m.Groups[1].Value);
        foreach (var file in Views())
            foreach (Match m in XamlKey().Matches(File.ReadAllText(file)))
                yield return System.Net.WebUtility.HtmlDecode(m.Groups[1].Value).Replace("\\'", "'");
    }

    // The product name, and the one label that is deliberately in two languages.
    private static readonly string[] Untranslated = ["QuackTV", "_Language / Idioma", "Language / Idioma", "Widevine", "PlayReady"]; // names stay as they are

    private static readonly string Languages = Path.Combine(Source, "shared", "QuackTV.Core", "Localization", "Languages");

    public static TheoryData<string> Translations() =>
        [.. Directory.GetFiles(Languages, "*.json").Select(f => Path.GetFileNameWithoutExtension(f)!).Where(c => c != "template")];

    private static Dictionary<string, string> Strings(string code)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(Languages, code + ".json")));
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in document.RootElement.GetProperty("strings").EnumerateObject())
            Assert.True(result.TryAdd(entry.Name, entry.Value.GetString()!), $"{code}: listed twice: {entry.Name}");
        return result;
    }

    // Runs on every contributed file. Unfinished is fine (it shows in English); wrong is not.
    [Theory]
    [MemberData(nameof(Translations))]
    public void A_translation_file_is_usable(string code)
    {
        _ = CultureInfo.GetCultureInfo(code, predefinedOnly: true); // the file name must be a real language code
        var language = L.Parse(code, File.ReadAllText(Path.Combine(Languages, code + ".json")));
        Assert.NotNull(language);
        Assert.NotEqual("Language name, written in that language", language.Name);

        var template = Strings("template");
        var strings = Strings(code);
        Assert.Equal([], strings.Keys.Where(k => !template.ContainsKey(k)).ToArray()); // text the app no longer has
        var broken = strings.Where(p => p.Value.Length > 0 && !Placeholders(p.Key).SequenceEqual(Placeholders(p.Value))).Select(p => p.Key);
        Assert.Equal([], broken.ToArray()); // {0}, {1} must all be there

        static IEnumerable<string> Placeholders(string text) => Placeholder().Matches(text).Select(m => m.Value).Order();
    }

    [Fact]
    public void The_template_lists_exactly_the_texts_the_app_shows()
    {
        var used = UsedKeys().Distinct().ToList();
        Assert.True(used.Count > 200, $"only {used.Count} texts found: the scan is not seeing the source");
        var template = Strings("template");

        Assert.Equal([], used.Where(k => !template.ContainsKey(k)).ToArray());
        Assert.Equal([], template.Keys.Except(used).ToArray());
        Assert.All(template.Values, v => Assert.Equal("", v));
    }

    // The language kept complete by the project itself.
    [Fact]
    public void Portuguese_is_complete() =>
        Assert.Equal([], Strings("template").Keys.Where(k => Strings("pt-PT").GetValueOrDefault(k) is null or "").ToArray());

    [Fact]
    public void No_view_has_text_typed_straight_into_it()
    {
        var literal = from file in Views()
                      from Match m in LiteralText().Matches(File.ReadAllText(file))
                      let value = System.Net.WebUtility.HtmlDecode(m.Groups[2].Value)
                      where !Untranslated.Contains(value) && Word().IsMatch(value)
                      select $"{Path.GetFileName(file)}: {value}";

        Assert.Empty(literal);
    }

    [Fact]
    public void A_dropped_in_file_works_and_a_mistake_in_it_does_no_harm()
    {
        var folder = Directory.CreateTempSubdirectory("quacktv-lang-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "fr-FR.json"),
                """{ "name": "Français", "strings": { "Play": "Lire", "Move to {0}": "Déplacer vers {9}", "Stop": "" } }""");
            File.WriteAllText(Path.Combine(folder, "broken.json"), "{ nope");

            var codes = L.Available(folder).Select(l => l.Code).ToArray();
            Assert.Contains("fr-FR", codes);
            Assert.Contains("pt-PT", codes);
            Assert.DoesNotContain("broken", codes);
            Assert.DoesNotContain("template", codes);

            var french = L.Available(folder).Single(l => l.Code == "fr-FR");
            Assert.Equal("Lire", french.Strings["Play"]);
            Assert.False(french.Strings.ContainsKey("Stop"));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void English_is_the_text_itself_and_unknown_text_falls_back()
    {
        Assert.Equal("Add playlist", L.T("Add playlist"));
        Assert.Equal("Move to VOD", L.F("Move to {0}", "VOD"));
    }

    [GeneratedRegex("""\bL\.[TF]\(\s*"((?:[^"\\]|\\.)*)"\s*[,)]""")]
    private static partial Regex CodeKey();

    [GeneratedRegex("""\{l:T '((?:[^'\\]|\\.)*)'\}""")]
    private static partial Regex XamlKey();

    [GeneratedRegex("""\s(Text|Content|ToolTip|ToolTip\.Tip|PlaceholderText|Watermark|Title|Header|AutomationProperties\.Name)="([^"{][^"]*)"[\s/>]""")]
    private static partial Regex LiteralText();

    [GeneratedRegex("[A-Za-z]{2}")]
    private static partial Regex Word();

    [GeneratedRegex(@"\{\d+(:[^}]*)?\}")]
    private static partial Regex Placeholder();
}
