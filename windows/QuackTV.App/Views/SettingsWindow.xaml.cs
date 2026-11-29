using QuackTV.Core;
using QuackTV.Core.Localization;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using QuackTV.Core.ViewModels;
using QuackTV.Core.Logging;
using QuackTV.Core.Playback;
using QuackTV.Core.Settings;

namespace QuackTV.App.Views;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly AppPaths _paths;
    private readonly PlayerViewModel _player;
    private readonly LibraryViewModel? _library;

    public SettingsWindow(AppSettings settings, AppPaths paths, PlayerViewModel player, LibraryViewModel? library)
    {
        InitializeComponent();
        (_settings, _paths, _player, _library) = (settings, paths, player, library);
        HistoryButton.IsEnabled = library is not null;

        HwdecBox.SelectedValue = settings.Hwdec;
        Fill(AdapterBox, L.T("Chosen by Windows"), GraphicsCards().Select(n => KeyValuePair.Create(n, n)), settings.Adapter);
        Fill(AudioBox, L.T("Windows default"), AudioDevices(), settings.AudioDevice);
        BufferBox.SelectedValue = settings.BufferSeconds.ToString();
        AudioLanguageBox.Text = settings.AudioLanguage;
        SubtitleLanguageBox.Text = settings.SubtitleLanguage;
        SubtitlesOffBox.IsChecked = settings.SubtitlesOff;
        // Each language is named in itself, so it can be found from any other.
        LanguageBox.ItemsSource = L.Available().Select(l => KeyValuePair.Create(l.Name, l.Code))
            .Prepend(KeyValuePair.Create("English", L.English))
            .Prepend(KeyValuePair.Create(L.T("Same as Windows"), "System")).ToList();
        LanguageBox.SelectedValue = settings.Language;
        ThemeBox.SelectedValue = settings.Theme;
        LogosBox.IsChecked = settings.ShowLogos;
        PlayLastBox.IsChecked = settings.PlayLastOnStart;
        FullscreenBox.IsChecked = settings.StartFullscreen;
        TopmostBox.IsChecked = settings.AlwaysOnTop;
    }

    private static void Fill(ComboBox box, string automatic, IEnumerable<KeyValuePair<string, string>> choices, string current)
    {
        var items = choices.Prepend(KeyValuePair.Create(automatic, "")).ToList();
        // A device that is unplugged today stays selectable, so saving does not silently forget it.
        if (items.All(i => i.Value != current)) items.Add(KeyValuePair.Create(L.F("{0} (not found)", current), current));
        box.ItemsSource = items;
        box.SelectedValue = current;
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        _settings.Hwdec = HwdecBox.SelectedValue as string ?? "auto-safe";
        _settings.Adapter = AdapterBox.SelectedValue as string ?? "";
        _settings.AudioDevice = AudioBox.SelectedValue as string ?? "";
        _player.BufferSeconds = int.Parse(BufferBox.SelectedValue as string ?? "0");
        _settings.AudioLanguage = Languages(AudioLanguageBox.Text);
        _settings.SubtitleLanguage = Languages(SubtitleLanguageBox.Text);
        _settings.SubtitlesOff = SubtitlesOffBox.IsChecked == true;
        _settings.Language = LanguageBox.SelectedValue as string ?? "System";
        _settings.Theme = ThemeBox.SelectedValue as string ?? "Dark";
        _settings.ShowLogos = LogosBox.IsChecked == true;
        _settings.PlayLastOnStart = PlayLastBox.IsChecked == true;
        _settings.StartFullscreen = FullscreenBox.IsChecked == true;
        _settings.AlwaysOnTop = TopmostBox.IsChecked == true;
        DialogResult = true;
    }

    private static string Languages(string text) =>
        string.Join(',', text.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries));

    private void OnOpenData(object sender, RoutedEventArgs e) => OpenFolder(_paths.Data);
    private void OnOpenLogs(object sender, RoutedEventArgs e) => OpenFolder(_paths.LogFolder);

    private void OpenFolder(string folder)
    {
        Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
    }

    private void OnCopyDiagnostics(object sender, RoutedEventArgs e)
    {
        var text = string.Join(Environment.NewLine,
            $"QuackTV {App.Version}",
            $"Windows {Environment.OSVersion.Version}, .NET {Environment.Version}",
            $"graphics: {string.Join("; ", GraphicsCards())}",
            _player.Diagnostics(),
            $"hardware decoding: {_settings.Hwdec}, theme {_settings.Theme}, buffer {_settings.BufferSeconds}");
        try
        {
            Clipboard.SetText(Redactor.Redact(text));
            Result.Text = L.T("Copied.");
        }
        catch (COMException)
        {
            Result.Text = L.T("The clipboard is in use by another program. Try again.");
        }
    }

    private void OnClearLogos(object sender, RoutedEventArgs e)
    {
        var removed = 0;
        if (Directory.Exists(_paths.LogoFolder))
            foreach (var file in Directory.GetFiles(_paths.LogoFolder))
                try
                {
                    File.Delete(file);
                    removed++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // in use right now; it stays
                }
        Result.Text = L.F("Removed {0} cached logos.", removed);
    }

    private async void OnClearHistory(object sender, RoutedEventArgs e)
    {
        if (_library is null || MessageBox.Show(this, L.T("Forget which channels were watched?"), L.T("Clear watch history"),
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await _library.ForgetHistoryAsync();
        Result.Text = L.T("Watch history cleared.");
    }

    // A throwaway engine with no window, only to ask which outputs exist.
    private static IEnumerable<KeyValuePair<string, string>> AudioDevices()
    {
        try
        {
            using var probe = new MpvPlayer(0, new Dictionary<string, string> { ["vo"] = "null" });
            using var devices = JsonDocument.Parse(probe.Get("audio-device-list") ?? "[]");
            return devices.RootElement.EnumerateArray()
                .Select(d => KeyValuePair.Create(d.GetProperty("description").GetString() ?? "", d.GetProperty("name").GetString() ?? ""))
                .Where(d => d.Value != "auto")
                .ToList();
        }
        catch (Exception ex) when (ex is DllNotFoundException or InvalidOperationException or JsonException or KeyNotFoundException)
        {
            return [];
        }
    }

    private static IReadOnlyList<string> GraphicsCards()
    {
        var names = new List<string>();
        var device = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
        for (var i = 0u; EnumDisplayDevices(null, i, ref device, 0); i++)
            if (!names.Contains(device.Description)) names.Add(device.Description);
        return names;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string? device, uint index, ref DisplayDevice info, uint flags);
}
