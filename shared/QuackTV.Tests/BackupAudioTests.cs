using QuackTV.Core.Settings;
using QuackTV.Core.Storage;

namespace QuackTV.Tests;

public class BackupAudioTests
{
    [Fact]
    public void The_audio_language_travels_in_the_backup()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var library = new Library(Path.Combine(dir, "db"));
        var json = Backup.Export(library, new AppSettings { AudioLanguage = "por,eng" }, includeAddresses: false);

        var restored = new AppSettings();
        Backup.Import(library, restored, json);

        Assert.Contains("\"audioLanguage\"", json);
        Assert.Equal("por,eng", restored.AudioLanguage);
    }
}
