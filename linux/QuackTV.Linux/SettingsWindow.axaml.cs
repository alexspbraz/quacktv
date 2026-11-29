using System.ComponentModel;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input.Platform;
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
        FullscreenBox.IsChecked = settings.StartFullscreen;
        TopmostBox.IsChecked = settings.AlwaysOnTop;

        SaveButton.Click += (_, _) => Save();
        CancelButton.Click += (_, _) => Close(false);
        DataButton.Click += (_, _) => OpenFolder(_paths.Data);
        LogsButton.Click += (_, _) => OpenFolder(_paths.LogFolder);
        DiagnosticsButton.Click += async (_, _) => await CopyDiagnostics();
        ClearLogosButton.Click += (_, _) => Result.Text = L.F("Removed {0} cached logos.", _paths.ClearLogos());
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

    private void Save()
    {
        // A decoder that only Windows offers is left alone unless the user picked "Off".
        var decoding = Chosen(HwdecBox, "auto-safe");
        if (decoding == "no" || _settings.Hwdec is "no" or "auto-safe") _settings.Hwdec = decoding;
        _settings.AudioDevice = Value(AudioBox, "");
        _player.BufferSeconds = int.Parse(Chosen(BufferBox, "0"));
        _settings.AudioLanguage = AppSettings.LanguageList(AudioLanguageBox.Text ?? "");
        _settings.SubtitleLanguage = AppSettings.LanguageList(SubtitleLanguageBox.Text ?? "");
        _settings.SubtitlesOff = SubtitlesOffBox.IsChecked == true;
        _settings.Language = Value(LanguageBox, "System");
        _settings.Theme = Chosen(ThemeBox, "Dark");
        _settings.ShowLogos = LogosBox.IsChecked == true;
        _settings.PlayLastOnStart = PlayLastBox.IsChecked == true;
        _settings.StartFullscreen = FullscreenBox.IsChecked == true;
        _settings.AlwaysOnTop = TopmostBox.IsChecked == true;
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
            _player.Diagnostics(),
            $"hardware decoding: {_settings.Hwdec}, theme {_settings.Theme}, buffer {_settings.BufferSeconds}");
        if (Clipboard is null) return;
        await Clipboard.SetTextAsync(Redactor.Redact(text));
        Result.Text = L.T("Copied.");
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
