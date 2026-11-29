using System.Text.Json;

namespace QuackTV.Tests;

internal static class SharedData
{
    /// <summary>The repository, found from the test's output folder.</summary>
    public static string Root { get; } = Find();

    public static JsonElement Read(string name)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "shared", "testdata", name)));
        return document.RootElement.Clone();
    }

    private static string Find()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "QuackTV.slnx"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
