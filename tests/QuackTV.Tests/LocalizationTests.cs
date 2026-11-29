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
        return Path.Combine(dir!.FullName, "src");
    }

    private static IEnumerable<string> Files(string pattern) => Directory.EnumerateFiles(Source, pattern, SearchOption.AllDirectories)
        .Where(f => !f.Contains(@"\obj\") && !f.Contains(@"\bin\"));

    private static IEnumerable<string> UsedKeys()
    {
        foreach (var file in Files("*.cs"))
            foreach (Match m in CodeKey().Matches(File.ReadAllText(file)))
                yield return Regex.Unescape(m.Groups[1].Value);
        foreach (var file in Files("*.xaml"))
            foreach (Match m in XamlKey().Matches(File.ReadAllText(file)))
                yield return System.Net.WebUtility.HtmlDecode(m.Groups[1].Value).Replace("\\'", "'");
    }

    [Fact]
    public void Every_text_has_a_Portuguese_version_with_the_same_placeholders()
    {
        var used = UsedKeys().Distinct().ToList();
        Assert.True(used.Count > 200, $"only {used.Count} texts found: the scan is not seeing the source");

        Assert.Equal([], used.Where(k => !Portuguese.Table.ContainsKey(k)).ToArray());
        var wrong = Portuguese.Table.Where(p => !Placeholders(p.Key).SequenceEqual(Placeholders(p.Value))).Select(p => p.Key);
        Assert.Empty(wrong);

        static IEnumerable<string> Placeholders(string text) => Placeholder().Matches(text).Select(m => m.Value).Order();
    }

    // The product name, and language names written in their own language.
    private static readonly string[] Untranslated = ["QuackTV", "_Language / Idioma", "Language / Idioma", "English", "Português (Portugal)"];

    [Fact]
    public void No_view_has_text_typed_straight_into_it()
    {
        var literal = from file in Files("*.xaml")
                      from Match m in LiteralText().Matches(File.ReadAllText(file))
                      let value = System.Net.WebUtility.HtmlDecode(m.Groups[2].Value)
                      where !Untranslated.Contains(value) && Word().IsMatch(value)
                      select $"{Path.GetFileName(file)}: {value}";

        Assert.Empty(literal);
    }

    [Fact]
    public void English_is_the_text_itself_and_unknown_text_falls_back()
    {
        Assert.Equal("Add playlist", L.T("Add playlist"));
        Assert.Equal("Move to VOD", L.F("Move to {0}", "VOD"));
        Assert.Equal("never translated", Portuguese.Table.GetValueOrDefault("never translated", "never translated"));
    }

    [GeneratedRegex("""\bL\.[TF]\(\s*"((?:[^"\\]|\\.)*)"\s*[,)]""")]
    private static partial Regex CodeKey();

    [GeneratedRegex("""\{l:T '((?:[^'\\]|\\.)*)'\}""")]
    private static partial Regex XamlKey();

    [GeneratedRegex("""\s(Text|Content|ToolTip|Title|Header|AutomationProperties\.Name)="([^"{][^"]*)"[\s/>]""")]
    private static partial Regex LiteralText();

    [GeneratedRegex("[A-Za-z]{2}")]
    private static partial Regex Word();

    [GeneratedRegex(@"\{\d+(:[^}]*)?\}")]
    private static partial Regex Placeholder();
}
