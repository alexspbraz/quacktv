using System.Text.Json;
using System.Text.Json.Serialization;

namespace QuackTV.Core.Settings;

/// <summary>What is remembered between runs. Stored as settings.json; nothing secret goes here.</summary>
public sealed class AppSettings
{
    public double Volume { get; set; } = 100;
    public bool Muted { get; set; }
    /// <summary>The playlist that was open when the app closed.</summary>
    public long? LastPlaylist { get; set; }
    /// <summary>Seconds of stream to collect before showing it; 0 lets the player decide.</summary>
    public int BufferSeconds { get; set; }
    public bool AlwaysOnTop { get; set; }

    /// <summary>"en", "pt-PT" or "System" (Windows' display language); applied at start.</summary>
    public string Language { get; set; } = "System";
    /// <summary>"Dark", "Light" or "System"; applied at start.</summary>
    public string Theme { get; set; } = "Dark";
    /// <summary>mpv's hwdec value.</summary>
    public string Hwdec { get; set; } = "auto-safe";
    /// <summary>Graphics card by name; empty lets Windows choose.</summary>
    public string Adapter { get; set; } = "";
    /// <summary>mpv audio device name; empty for the Windows default.</summary>
    public string AudioDevice { get; set; } = "";
    /// <summary>Preferred languages such as "por,pt"; empty for the stream's own choice.</summary>
    public string AudioLanguage { get; set; } = "";
    public string SubtitleLanguage { get; set; } = "";
    public bool SubtitlesOff { get; set; }
    public bool ShowLogos { get; set; } = true;
    /// <summary>Films and series as a grid of posters rather than a list.</summary>
    public bool PosterGrid { get; set; } = true;
    public int SubtitlePercent { get; set; } = 100;
    public bool AutoReconnect { get; set; } = true;
    /// <summary>Refuse streams whose server certificate does not check out. Not part of a backup: a restore must not switch it off.</summary>
    public bool VerifyCertificates { get; set; } = true;
    public bool SortByName { get; set; }
    public int GuideOffsetHours { get; set; }
    public bool PlayLastOnStart { get; set; }
    public bool StartFullscreen { get; set; }
    /// <summary>Off unless the user switches it on: it contacts GitHub. Not part of a backup.</summary>
    public bool CheckForUpdates { get; set; }
    public DateTimeOffset? LastUpdateCheck { get; set; }

    /// <summary>"por, pt eng" as the player wants it: "por,pt,eng".</summary>
    public static string LanguageList(string text) =>
        string.Join(',', text.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries));

    /// <summary>The player options these settings ask for; a change means the engine has to be restarted.</summary>
    public Dictionary<string, string> EngineOptions()
    {
        var options = new Dictionary<string, string>();
        // Elsewhere "automatic" is left to the player's own choice (NVDEC, then VA-API, never Vulkan), and a
        // Direct3D choice copied over from Windows means nothing.
        if (OperatingSystem.IsWindows() || Hwdec != "auto-safe" && !Hwdec.StartsWith("d3d11", StringComparison.Ordinal)) options["hwdec"] = Hwdec is "nvdec" || !OperatingSystem.IsWindows() && Hwdec is "vaapi" ? $"{Hwdec},{Hwdec}-copy" : Hwdec;
        if (!VerifyCertificates) options["tls-verify"] = "no";
        if (Adapter.Length > 0) options["d3d11-adapter"] = Adapter;
        if (AudioDevice.Length > 0) options["audio-device"] = AudioDevice;
        if (AudioLanguage.Length > 0) options["alang"] = AudioLanguage;
        if (SubtitleLanguage.Length > 0) options["slang"] = SubtitleLanguage;
        if (SubtitlesOff) options["sid"] = "no";
        if (SubtitlePercent != 100)
            options["sub-scale"] = (Math.Clamp(SubtitlePercent, 50, 300) / 100.0).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return options;
    }
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public bool Maximized { get; set; }
    public double? LibraryWidth { get; set; }

    /// <summary>A missing or damaged file gives the defaults: settings are never worth failing to start over.</summary>
    public static AppSettings Load(string path)
    {
        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize(File.ReadAllText(path), SettingsJson.Default.AppSettings) ?? new AppSettings()
                : new AppSettings();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new AppSettings();
        }
    }

    public void Save(string path)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, SettingsJson.Default.AppSettings));
        File.Move(temp, path, overwrite: true); // never leaves a half-written file behind
    }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(AppSettings))]
internal partial class SettingsJson : JsonSerializerContext;
