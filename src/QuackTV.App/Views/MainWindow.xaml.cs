using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using QuackTV.App.ViewModels;

namespace QuackTV.App.Views;

public partial class MainWindow : Window
{
    private readonly PlayerViewModel _player;
    private OverlayWindow? _overlay;
    private WindowState _stateBeforeFullscreen;
    private bool _fullscreen;

    public MainWindow(string? openOnStart)
    {
        InitializeComponent();
        _player = new PlayerViewModel(() => Video.WindowHandle, ToggleFullscreen);
        DataContext = _player;
        PreviewKeyDown += OnKey;
        if (openOnStart is not null) ContentRendered += (_, _) => _player.Play(openOnStart);
    }

    private void ToggleFullscreen()
    {
        _fullscreen = !_fullscreen;
        AddressRow.Visibility = Bar.Visibility = _fullscreen ? Visibility.Collapsed : Visibility.Visible;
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
        if (typing && e.Key == Key.Enter)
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
        else if (typing) return;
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
