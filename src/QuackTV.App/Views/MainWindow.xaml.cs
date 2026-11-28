using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using QuackTV.App.ViewModels;
using QuackTV.Core.Epg;
using QuackTV.Core.Playlists;
using QuackTV.Core.Storage;

namespace QuackTV.App.Views;

public partial class MainWindow : Window
{
    private readonly PlayerViewModel _player;
    private OverlayWindow? _overlay;
    private WindowState _stateBeforeFullscreen;
    private bool _fullscreen;
    private GridLength _libraryWidth;

    public MainWindow(Library library, PlaylistService playlists, EpgService epg, string? openOnStart)
    {
        InitializeComponent();
        _player = new PlayerViewModel(() => Video.WindowHandle, ToggleFullscreen);
        DataContext = _player;
        var model = new LibraryViewModel(library, playlists, epg, _player.Play);
        LibraryView.DataContext = GuideView.DataContext = model;
        _player.AddPlaylistFile = path => _ = model.OpenPlaylistFileAsync(path);
        PreviewKeyDown += OnKey;
        ContentRendered += async (_, _) =>
        {
            await model.StartAsync();
            if (openOnStart is not null) _player.OpenAddress(openOnStart);
        };
    }

    private void ToggleFullscreen()
    {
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
            LibraryColumn.MinWidth = 380;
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
            _overlay.PreviewKeyDown += OnKey;
            _overlay.Closed += (_, _) => _overlay = null;
            _overlay.MouseWheel += (_, e) => _player.Volume += Math.Sign(e.Delta) * 5;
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
        else if (e.Key == Key.D && Keyboard.Modifiers == ModifierKeys.Control && !_fullscreen) LibraryView.ToggleSelectedFavourite();
        else if (e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.Control) _player.Open.Execute(null);
        else if (Keyboard.Modifiers != ModifierKeys.None) return;
        // A focused button keeps Space for itself, so keyboard-only users can still press it.
        else if (e.Key == Key.Space && e.OriginalSource is not ButtonBase) _player.PlayPause.Execute(null);
        else if (e.Key == Key.S) _player.Stop.Execute(null);
        else if (e.Key == Key.M) _player.Mute.Execute(null);
        else if (e.Key == Key.F) ToggleFullscreen();
        else if (e.Key is Key.Add or Key.OemPlus) _player.Volume += 5;
        else if (e.Key is Key.Subtract or Key.OemMinus) _player.Volume -= 5;
        else return;

        e.Handled = true;
        if (_fullscreen && sender is OverlayWindow overlay) overlay.ShowControls();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        _player.Dispose(); // before WPF destroys the video window mpv is drawing into
        base.OnClosing(e);
    }
}
