using System.ComponentModel;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using QuackTV.Core;
using QuackTV.Core.Localization;
using QuackTV.Core.Logging;
using QuackTV.Core.Playback;
using QuackTV.Core.Settings;
using QuackTV.Core.ViewModels;

namespace QuackTV.Linux;

/// <summary>The result is true when the settings were changed.</summary>
public sealed partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly AppPaths _paths;
    private readonly PlayerViewModel _player;
    private readonly LibraryViewModel _library;

    public SettingsWindow(AppSettings settings, AppPaths paths, PlayerViewModel player, LibraryViewModel library)
    {
        InitializeComponent();
        (_settings, _paths, _player, _library) = (settings, paths, player, library);

        Select(HwdecBox, settings.Hwdec);
        if (HwdecBox.SelectedIndex < 0) HwdecBox.SelectedIndex = 0; // a choice only Windows has
        var devices = AudioDevices.List().Prepend(KeyValuePair.Create(L.T("System default"), "")).ToList();
        // A device that is unplugged today stays selectable, so saving does not silently forget it.
        if (devices.All(d => d.Value != settings.AudioDevice))
            devices.Add(KeyValuePair.Create(L.F("{0} (not found)", settings.AudioDevice), settings.AudioDevice));
        Fill(AudioBox, devices, settings.AudioDevice);
        Select(BufferBox, settings.BufferSeconds.ToString());
        AudioLanguageBox.Text = settings.AudioLanguage;
        SubtitleLanguageBox.Text = settings.SubtitleLanguage;
        SubtitlesOffBox.IsChecked = settings.SubtitlesOff;
        Fill(LanguageBox, L.Available().Select(l => KeyValuePair.Create(l.Name, l.Code))
            .Prepend(KeyValuePair.Create("English", L.English))
            .Prepend(KeyValuePair.Create(L.T("Same as the system"), "System")).ToList(), settings.Language);
        Select(ThemeBox, settings.Theme);
        LogosBox.IsChecked = settings.ShowLogos;
        PlayLastBox.IsChecked = settings.PlayLastOnStart;
        UpdatesBox.IsChecked = settings.CheckForUpdates;
        FullscreenBox.IsChecked = settings.StartFullscreen;
        TopmostBox.IsChecked = settings.AlwaysOnTop;
        ReconnectBox.IsChecked = settings.AutoReconnect;
        CertificatesBox.IsChecked = settings.VerifyCertificates;
        SortBox.IsChecked = settings.SortByName;
        Choose(SizeBox, new[] { 75, 100, 125, 150, 200 }, settings.SubtitlePercent, v => $"{v} %");
        Choose(OffsetBox, Enumerable.Range(-12, 25), settings.GuideOffsetHours, v => L.F("{0} h", v > 0 ? $"+{v}" : $"{v}"));
        ExportButton.Click += async (_, _) => await Export();
        RestoreButton.Click += async (_, _) => await Restore();

        SaveButton.Click += (_, _) => Save();
        CancelButton.Click += (_, _) => Close(false);
        DataButton.Click += (_, _) => OpenFolder(_paths.Data);
        LogsButton.Click += (_, _) => OpenFolder(_paths.LogFolder);
        DiagnosticsButton.Click += async (_, _) => await CopyDiagnostics();
        ClearLogosButton.Click += (_, _) => Result.Text = L.F("Cached logos removed: {0}", _paths.ClearLogos());
        HistoryButton.Click += async (_, _) =>
        {
            var confirm = new PromptDialog(L.T("Clear watch history"), L.T("Forget which channels were watched?"));
            if (await confirm.ShowDialog<string?>(this) is null) return;
            await _library.ForgetHistoryAsync();
            Result.Text = L.T("Watch history cleared.");
        };
    }

    private static void Select(ComboBox box, string tag) =>
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string?)i.Tag == tag);

    private static string Chosen(ComboBox box, string fallback) => (box.SelectedItem as ComboBoxItem)?.Tag as string ?? fallback;

    private static void Fill(ComboBox box, List<KeyValuePair<string, string>> items, string current)
    {
        box.ItemsSource = items;
        box.SelectedIndex = Math.Max(0, items.FindIndex(i => i.Value == current));
    }

    private static string Value(ComboBox box, string fallback) =>
        box.SelectedItem is KeyValuePair<string, string> item ? item.Value : fallback;

    private static void Choose(ComboBox box, IEnumerable<int> values, int current, Func<int, string> label)
    {
        var items = values.Append(current).Distinct().Order().Select(v => KeyValuePair.Create(label(v), v)).ToList();
        box.ItemsSource = items;
        box.SelectedIndex = items.FindIndex(i => i.Value == current);
    }

    private static int Number(ComboBox box, int fallback) => box.SelectedItem is KeyValuePair<string, int> item ? item.Value : fallback;

    private async Task Export()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { SuggestedFileName = "quacktv-backup.json", DefaultExtension = "json" });
        if (file?.TryGetLocalPath() is not { } path) return;
        try
        {
            var json = await _library.ExportBackupAsync(_settings, AddressesBox.IsChecked == true);
            // Only the owner may read it: it can hold passwords.
            var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            await using var writer = new StreamWriter(path, options);
            await writer.WriteAsync(json);
            Result.Text = L.T("Backup saved.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Result.Text = ex.Message;
        }
    }

    private async Task Restore()
    {
        if (await UiPlatform.Current.PickFileAsync("JSON", new FileKind("JSON", "*.json"), new FileKind(L.T("All files"), "*.*")) is not { } path) return;
        IsEnabled = false;
        try
        {
            if (new FileInfo(path).Length > 8 * 1024 * 1024) throw new InvalidDataException(L.T("This is not a QuackTV backup."));
            var summary = await _library.ImportBackupAsync(await File.ReadAllTextAsync(path), _settings);
            await new PromptDialog("QuackTV", summary).ShowDialog<string?>(this);
            Close(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Result.Text = ex.Message;
        }
        finally
        {
            IsEnabled = true;
        }
    }

    private void Save()
    {
        // A decoder that only Windows offers is shown as "Automatic" and left alone unless something else is picked.
        var decoding = Chosen(HwdecBox, "auto-safe");
        if (decoding != "auto-safe" || HwdecBox.Items.OfType<ComboBoxItem>().Any(i => (string?)i.Tag == _settings.Hwdec))
            _settings.Hwdec = decoding;
        _settings.AudioDevice = Value(AudioBox, "");
        _player.BufferSeconds = int.Parse(Chosen(BufferBox, "0"));
        _settings.AudioLanguage = AppSettings.LanguageList(AudioLanguageBox.Text ?? "");
        _settings.SubtitleLanguage = AppSettings.LanguageList(SubtitleLanguageBox.Text ?? "");
        _settings.SubtitlesOff = SubtitlesOffBox.IsChecked == true;
        _settings.Language = Value(LanguageBox, "System");
        _settings.Theme = Chosen(ThemeBox, "Dark");
        _settings.ShowLogos = LogosBox.IsChecked == true;
        _settings.PlayLastOnStart = PlayLastBox.IsChecked == true;
        _settings.CheckForUpdates = UpdatesBox.IsChecked == true;
        _settings.StartFullscreen = FullscreenBox.IsChecked == true;
        _settings.AlwaysOnTop = TopmostBox.IsChecked == true;
        _settings.AutoReconnect = ReconnectBox.IsChecked == true;
        _settings.VerifyCertificates = CertificatesBox.IsChecked == true;
        _settings.SortByName = SortBox.IsChecked == true;
        _settings.SubtitlePercent = Number(SizeBox, 100);
        _settings.GuideOffsetHours = Number(OffsetBox, 0);
        Close(true);
    }

    private void OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            using var opened = Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true }); // xdg-open
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException)
        {
            Result.Text = folder; // no file manager to hand it to: show where it is
        }
    }

    private async Task CopyDiagnostics()
    {
        var text = string.Join(Environment.NewLine,
            $"QuackTV {typeof(App).Assembly.GetName().Version?.ToString(3)}",
            $"{Distribution()}, {Environment.OSVersion}, .NET {Environment.Version}",
            $"session: {Environment.GetEnvironmentVariable("XDG_SESSION_TYPE") ?? "-"}",
            $"graphics: {string.Join(", ", GraphicsCards())}",
            _player.Diagnostics(),
            $"hardware decoding: {_settings.Hwdec}, theme {_settings.Theme}, buffer {_settings.BufferSeconds}");
        if (Clipboard is null) return;
        await Clipboard.SetTextAsync(Redactor.Redact(text));
        Result.Text = L.T("Copied.");
    }

    // The makers of the cards the kernel lists, for problem reports.
    private static IEnumerable<string> GraphicsCards()
    {
        var found = new List<string>();
        try
        {
            foreach (var card in Directory.GetDirectories("/sys/class/drm", "card?"))
            {
                var vendor = Path.Combine(card, "device", "vendor");
                if (!File.Exists(vendor)) continue;
                var id = File.ReadAllText(vendor).Trim();
                found.Add(id switch { "0x10de" => "NVIDIA", "0x1002" => "AMD", "0x8086" => "Intel", _ => id });
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // not essential to a report
        }
        return found.Count > 0 ? found : ["-"];
    }

    private static string Distribution()
    {
        try
        {
            return File.ReadLines("/etc/os-release").FirstOrDefault(l => l.StartsWith("PRETTY_NAME="))?[12..].Trim('"') ?? "Linux";
        }
        catch (IOException)
        {
            return "Linux";
        }
    }
}
