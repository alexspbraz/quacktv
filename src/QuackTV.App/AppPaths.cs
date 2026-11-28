using System.IO;
using QuackTV.Core.Net;

namespace QuackTV.App;

/// <summary>Where this installation keeps its data.</summary>
public sealed record AppPaths(string Data, LogoCache Logos)
{
    public string SettingsFile => Path.Combine(Data, "settings.json");
    public string LogFolder => Path.Combine(Data, "logs");
    public string LogoFolder => Path.Combine(Data, "logos");
}
