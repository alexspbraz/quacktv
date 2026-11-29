using QuackTV.Core.Logging;
using QuackTV.Core.Net;

namespace QuackTV.Core;

/// <summary>Where this installation keeps its data.</summary>
public sealed record AppPaths(string Data, LogoCache Logos)
{
    public string SettingsFile => Path.Combine(Data, "settings.json");
    public string LogFolder => Path.Combine(Data, "logs");
    public string LogoFolder => Path.Combine(Data, "logos");

    /// <returns>How many cached logos were removed.</returns>
    public int ClearLogos()
    {
        var removed = 0;
        if (Directory.Exists(LogoFolder))
            foreach (var file in Directory.GetFiles(LogoFolder))
                try
                {
                    File.Delete(file);
                    removed++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // in use right now; it stays
                }
        return removed;
    }

    /// <summary>QUACKTV_DATA overrides; a portable.txt beside the program keeps data there instead of the user profile.</summary>
    public static string DataDirectory() =>
        Environment.GetEnvironmentVariable("QUACKTV_DATA") is { Length: > 0 } custom ? custom
        : File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.txt")) ? Path.Combine(AppContext.BaseDirectory, "data")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "QuackTV");

    // A crash during a download leaves the file behind, and a playlist file holds the account password.
    // Only old ones: a second running copy may be downloading right now.
    public static void RemoveLeftovers(string temp)
    {
        if (!Directory.Exists(temp)) return;
        foreach (var file in Directory.GetFiles(temp, "*.download"))
            try
            {
                if (DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TimeSpan.FromMinutes(10)) File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"could not remove a temporary file: {ex.Message}");
            }
    }
}
