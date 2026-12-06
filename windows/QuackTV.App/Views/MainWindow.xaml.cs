using QuackTV.Core;
using QuackTV.Core.Localization;
using QuackTV.Core.Net;
using System.Diagnostics;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using QuackTV.Core.ViewModels;
using QuackTV.Core.Epg;
using QuackTV.Core.Playlists;
using QuackTV.Core.Settings;
using QuackTV.Core.Storage;

namespace QuackTV.App.Views;

public partial class MainWindow : Window
{
    private readonly PlayerViewModel _player;
    private OverlayWindow? _overlay;
    private WindowState _stateBeforeFullscreen;
    private bool _fullscreen, _mini;
    private GridLength _libraryWidth;
    private Rect _beforeMini;
    private WindowState _stateBeforeMini;
    private readonly AppSettings _settings;
    private readonly AppPaths _paths;
    private Task _resumeWrites = Task.CompletedTask;
    private readonly LibraryViewModel _library;

    public MainWindow(Library library, PlaylistService playlists, EpgService epg, AppSettings settings, AppPaths paths, string? openOnStart)
    {
        InitializeComponent();
        (_settings, _paths) = (settings, paths);
        _player = new PlayerViewModel(() => Video.WindowHandle, _settings, ToggleFullscreen, ToggleMiniPlayer);
        RestoreWindow();
        Licensed.DataFolder = Path.Combine(paths.Data, "webview2");
        _player.Protected = Licensed;
        _player.PictureHidden = () => WindowState == WindowState.Minimized;
        Closed += (_, _) => Licensed.Close();
        DataContext = _player;
        var model = _library = new LibraryViewModel(library, playlists, epg, _player.Play);
        model.PreferredPlaylist = _settings.LastPlaylist;
        LibraryView.DataContext = GuideView.DataContext = model;
        model.Announce = _player.Announce;
        model.Reminders.Due += ShowReminder;
        (model.PosterGrid, model.PosterImages) = (settings.PosterGrid, settings.ShowLogos);
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LibraryViewModel.PosterGrid)) settings.PosterGrid = model.PosterGrid; // saved on exit
        };
        _player.AddPlaylistFile = path => _ = model.OpenPlaylistFileAsync(path);
        _player.ResumeAt = library.ResumeAt;
        _player.PlayLastChannel = () => _ = model.PlayLastChannelAsync();
        // Off the UI thread (a write waits while an import holds the database), in order, and finished before exit.
        _player.SaveResume = (url, position, duration) =>
            _resumeWrites = _resumeWrites.ContinueWith(_ => library.SaveResume(url, position, duration), TaskScheduler.Default);
        PreviewKeyDown += OnKey;
        SizeChanged += FitLibrary;
        // Over the video, which cannot raise WPF events itself.
        PreviewMouseDoubleClick += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left && OverVideo(e)) ToggleFullscreen();
        };
        PreviewMouseRightButtonUp += (_, e) =>
        {
            if (!OverVideo(e)) return;
            Bar.ShowOptions(Video, PlacementMode.MousePoint);
            e.Handled = true;
        };
        PreviewMouseWheel += (_, e) =>
        {
            if (!OverVideo(e)) return;
            _player.Volume += Math.Sign(e.Delta) * 5;
            e.Handled = true;
        };
        ContentRendered += async (_, _) =>
        {
            await model.StartAsync();
            if (openOnStart is not null) _player.OpenAddress(openOnStart);
            else if (_settings.PlayLastOnStart) model.PlayLastWatched();
            if (_settings.StartFullscreen) ToggleFullscreen();
            await OfferUpdateAsync();
        };
    }

    private async Task OfferUpdateAsync()
    {
        if (await UpdateCheck.RunAsync(_settings, "desktop-v", typeof(App).Assembly.GetName().Version!) is not { } newer) return;
        var answer = MessageBox.Show(this, L.F("QuackTV {0} is available. Open the download page?", newer), L.T("New version"),
            MessageBoxButton.YesNo, MessageBoxImage.Information, MessageBoxResult.No);
        if (answer == MessageBoxResult.Yes) Process.Start(new ProcessStartInfo(UpdateCheck.Page) { UseShellExecute = true });
    }

    // Owned by this window, so it stays above the fullscreen controls and the mini player.
    private void ShowReminder(Reminder reminder)
    {
        var active = IsActive || _overlay?.IsActive == true;
        var dialog = new ReminderDialog(L.F("{0} starts now on {1}", reminder.Title, reminder.Channel), () => _ = _library.WatchAsync(reminder))
        {
            Owner = this, ShowActivated = active,
        };
        dialog.Show();
        if (!active) ReminderDialog.Flash(this);
    }

    public void ShowSettings()
    {
        var window = new SettingsWindow(_settings, _paths, _player, _library) { Owner = this };
        if (window.ShowDialog() != true) return;
        Controls.Logo.Cache = _settings.ShowLogos ? _paths.Logos : null;
        Topmost = _mini || _settings.AlwaysOnTop;
        _player.ApplySettings();
        _ = _library.ApplySettingsAsync(_settings);
        try
        {
            _settings.Save(_paths.SettingsFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, L.F("Could not save the settings: {0}", ex.Message), "QuackTV");
        }
    }

    private bool OverVideo(MouseEventArgs e)
    {
        var p = e.GetPosition(Video);
        return p.X >= 0 && p.Y >= 0 && p.X < Video.ActualWidth && p.Y < Video.ActualHeight;
    }

    /// <summary>A small window with just the video and controls, kept above other windows.</summary>
    private void ToggleMiniPlayer()
    {
        if (_fullscreen) ToggleFullscreen();
        _mini = !_mini;
        var visibility = _mini ? Visibility.Collapsed : Visibility.Visible;
        AddressRow.Visibility = GuideView.Visibility = LibraryView.Visibility = Splitter.Visibility = visibility;
        Bar.Compact = _mini;
        if (_mini)
        {
            _stateBeforeMini = WindowState;
            WindowState = WindowState.Normal;
            _beforeMini = new Rect(Left, Top, Width, Height);
            _libraryWidth = LibraryColumn.Width;
            LibraryColumn.MinWidth = 0;
            LibraryColumn.Width = new GridLength(0);
            (MinWidth, MinHeight) = (420, 280);
            (Width, Height) = (480, 332);
            var screen = CurrentWorkArea();
            (Left, Top) = (screen.Right - Width - 16, screen.Bottom - Height - 16);
            Topmost = true;
        }
        else
        {
            LibraryColumn.Width = _libraryWidth;
            LibraryColumn.MinWidth = 300;
            (MinWidth, MinHeight) = (640, 450);
            (Left, Top, Width, Height) = (_beforeMini.Left, _beforeMini.Top, _beforeMini.Width, _beforeMini.Height);
            WindowState = _stateBeforeMini;
            Topmost = _settings.AlwaysOnTop;
        }
    }

    // A narrow window (half a screen) takes room from the list, so the video and its buttons stay inside.
    private void FitLibrary(object sender, SizeChangedEventArgs e)
    {
        if (_mini || _fullscreen) return;
        // The room the window gives, not ActualWidth: that is the content's own width, overflow included.
        var width = LayoutInformation.GetLayoutSlot((FrameworkElement)Content).Width;
        if (width <= 0) return;
        var current = LibraryColumn.Width.Value;
        if (_wantedLibrary is not null && current != _fittedLibrary) _wantedLibrary = null; // the user moved the splitter
        var goal = _wantedLibrary ?? current;
        var next = Math.Min(goal, Math.Max(LibraryColumn.MinWidth, width - 324));
        _wantedLibrary = next < goal ? goal : null; // comes back when the window is wide again
        _fittedLibrary = next;
        if (next != current) LibraryColumn.Width = new GridLength(next);
    }

    private double? _wantedLibrary;
    private double _fittedLibrary;

    /// <summary>The usable area of the monitor this window is on, in WPF units.</summary>
    private Rect CurrentWorkArea()
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        var monitor = MonitorFromWindow(new WindowInteropHelper(this).Handle, 2 /* nearest */);
        if (!GetMonitorInfo(monitor, ref info) || PresentationSource.FromVisual(this)?.CompositionTarget is not { } target)
            return SystemParameters.WorkArea;
        var area = info.Work;
        return new Rect(target.TransformFromDevice.Transform(new Point(area.Left, area.Top)),
            target.TransformFromDevice.Transform(new Point(area.Right, area.Bottom)));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public NativeRect Monitor, Work; public int Flags; }

    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint window, int flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    private void RestoreWindow()
    {
        Topmost = _settings.AlwaysOnTop;
        if (_settings.LibraryWidth is { } library) LibraryColumn.Width = new GridLength(Math.Clamp(library, 300, 1200));
        if (_settings is not { WindowLeft: { } left, WindowTop: { } top, WindowWidth: { } width, WindowHeight: { } height }) return;

        // A monitor may have gone since: only restore a window whose title bar would be reachable.
        var screens = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (!screens.IntersectsWith(new Rect(left + 40, top, Math.Max(1, width - 80), 30))) return;
        WindowStartupLocation = WindowStartupLocation.Manual;
        (Left, Top, Width, Height) = (left, top, width, height);
        if (_settings.Maximized) WindowState = WindowState.Maximized;
    }

    private void SaveSettings()
    {
        if (_fullscreen) ToggleFullscreen();
        if (_mini) ToggleMiniPlayer(); // remember the full-size window
        var bounds = RestoreBounds;
        if (!bounds.IsEmpty)
            (_settings.WindowLeft, _settings.WindowTop, _settings.WindowWidth, _settings.WindowHeight) =
                (bounds.Left, bounds.Top, bounds.Width, bounds.Height);
        _settings.LastPlaylist = _library.SelectedPlaylist?.Id;
        _settings.Maximized = WindowState == WindowState.Maximized;
        _settings.LibraryWidth = _wantedLibrary ?? LibraryColumn.ActualWidth;
        try
        {
            _settings.Save(_paths.SettingsFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // not worth blocking exit over
        }
    }

    private void ToggleFullscreen()
    {
        if (_mini) ToggleMiniPlayer();
        _fullscreen = !_fullscreen;
        AddressRow.Visibility = Bar.Visibility = GuideView.Visibility = LibraryView.Visibility = Splitter.Visibility =
            _fullscreen ? Visibility.Collapsed : Visibility.Visible;
        if (_fullscreen)
        {
            _libraryWidth = LibraryColumn.Width;
            LibraryColumn.MinWidth = 0;
            LibraryColumn.Width = new GridLength(0);
        }
        else
        {
            LibraryColumn.Width = _libraryWidth;
            LibraryColumn.MinWidth = 300;
        }
        if (_fullscreen)
        {
            _stateBeforeFullscreen = WindowState;
            // Passing through Normal makes an already maximized window cover the taskbar too.
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
            Dispatcher.BeginInvoke(ShowOverlay, DispatcherPriority.Loaded);
        }
        else
        {
            _overlay?.Hide();
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            WindowState = _stateBeforeFullscreen;
            Activate();
        }
    }

    private void ShowOverlay()
    {
        if (!_fullscreen) return;
        if (_overlay is null)
        {
            _overlay = new OverlayWindow { Owner = this, DataContext = _player };
            _overlay.Follow(_player);
            _overlay.PreviewKeyDown += OnKey;
            _overlay.Closed += (_, _) => _overlay = null;
            _overlay.MouseWheel += (_, e) => _player.Volume += Math.Sign(e.Delta) * 5;
            _overlay.MouseRightButtonUp += (_, e) =>
            {
                if (!_overlay.Bar.IsMouseOver) _overlay.Bar.ShowOptions(_overlay, PlacementMode.MousePoint);
            };
            _overlay.MouseDoubleClick += (_, e) =>
            {
                if (!_overlay.Bar.IsMouseOver) ToggleFullscreen();
            };
        }
        var toUnits = PresentationSource.FromVisual(this)!.CompositionTarget.TransformFromDevice;
        var origin = toUnits.Transform(Video.PointToScreen(new Point()));
        (_overlay.Left, _overlay.Top) = (origin.X, origin.Y);
        (_overlay.Width, _overlay.Height) = (Video.ActualWidth, Video.ActualHeight);
        _overlay.Show();
        _overlay.Activate();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (LibraryView.OnLibraryKey(e))
        {
            e.Handled = true;
            return;
        }
        var typing = e.OriginalSource is TextBox;
        var inChannels = e.OriginalSource is ListBoxItem { DataContext: ChannelRow };
        if (e.Key == Key.Enter && (inChannels || e.OriginalSource == LibraryView.SearchBox))
        {
            LibraryView.PlaySelected();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Enter && e.OriginalSource == AddressBox)
        {
            _player.PlayAddress.Execute(null);
            Keyboard.ClearFocus();
            Focus();
            e.Handled = true;
            return;
        }
        // Alt+F4 on the overlay means "close the app", not "close the controls".
        if (e.Key == Key.System && e.SystemKey == Key.F4 && sender != this) Close();
        else if (e.Key == Key.F11) ToggleFullscreen();
        else if (e.Key == Key.Escape && _fullscreen) ToggleFullscreen();
        else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && !_fullscreen) LibraryView.FocusSearch();
        else if (e.Key == Key.G && Keyboard.Modifiers == ModifierKeys.Control && !_fullscreen) LibraryView.ShowTimeline();
        else if (typing) return;
        // Left and right skip in a film. Sliders, drop-downs and the section tabs need the arrows themselves.
        else if (e.Key is Key.Left or Key.Right && _player.CanSeek && Keyboard.Modifiers == ModifierKeys.None
                 && e.OriginalSource is not (Slider or ComboBox or ComboBoxItem or RadioButton))
            _player.Skip(e.Key == Key.Right ? 10 : -10);
        else if (e.Key == Key.Home && _player.CanSeek && e.OriginalSource is not (ListBoxItem or ListBox or Slider)) _player.StartOver();
        else if (e.Key == Key.OemComma && Keyboard.Modifiers == ModifierKeys.Control && !_fullscreen) ShowSettings();
        else if (e.Key == Key.M && Keyboard.Modifiers == ModifierKeys.Control) ToggleMiniPlayer();
        else if (e.Key == Key.T && Keyboard.Modifiers == ModifierKeys.Control) Topmost = _settings.AlwaysOnTop = !_settings.AlwaysOnTop;
        else if (e.Key == Key.D && Keyboard.Modifiers == ModifierKeys.Control && !_fullscreen) LibraryView.ToggleSelectedFavourite();
        else if (e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.Control) _player.Open.Execute(null);
        else if (Keyboard.Modifiers != ModifierKeys.None) return;
        // A focused button keeps Space for itself, so keyboard-only users can still press it.
        else if (e.Key == Key.Space && e.OriginalSource is not ButtonBase) _player.PlayPause.Execute(null);
        else if (e.Key == Key.S) _player.Stop.Execute(null);
        else if (e.Key == Key.M) _player.Mute.Execute(null);
        else if (e.Key == Key.L) _player.PlayLastChannel?.Invoke();
        else if (e.Key == Key.F) ToggleFullscreen();
        else if (e.Key == Key.Escape && _mini) ToggleMiniPlayer();
        // Inside a list the arrows move the selection; anywhere else they change channel.
        else if (e.Key is Key.Up or Key.Down && e.OriginalSource is not (ListBoxItem or ListBox or Slider or ComboBox or ComboBoxItem))
            _library.Zap(e.Key == Key.Down ? 1 : -1);
        else if (e.Key is Key.PageUp or Key.PageDown && e.OriginalSource is not (ListBoxItem or ListBox))
            _library.Zap(e.Key == Key.PageDown ? 1 : -1);
        else if (e.Key is >= Key.D0 and <= Key.D9) _player.Announce(L.F("Channel {0}…", _library.TypeDigit(e.Key - Key.D0)));
        else if (e.Key is >= Key.NumPad0 and <= Key.NumPad9) _player.Announce(L.F("Channel {0}…", _library.TypeDigit(e.Key - Key.NumPad0)));
        else if (e.Key is Key.Add or Key.OemPlus) _player.Volume += 5;
        else if (e.Key is Key.Subtract or Key.OemMinus) _player.Volume -= 5;
        else return;

        e.Handled = true;
        if (_fullscreen && sender is OverlayWindow overlay) overlay.ShowControls();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        SaveSettings();
        _player.Dispose(); // before WPF destroys the video window mpv is drawing into
        _resumeWrites.Wait(TimeSpan.FromSeconds(3));
        base.OnClosing(e);
    }
}
