using System.Text.Json;
using System.Text.Json.Serialization;

namespace QuackTV.Core.Settings;

/// <summary>What is remembered between runs. Stored as settings.json; nothing secret goes here.</summary>
public sealed class AppSettings
{
    public double Volume { get; set; } = 100;
    public bool Muted { get; set; }
    /// <summary>Seconds of stream to collect before showing it; 0 lets the player decide.</summary>
    public int BufferSeconds { get; set; }
    public bool AlwaysOnTop { get; set; }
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
