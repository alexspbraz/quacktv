using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace QuackTV.App.Views;

public partial class OverlayWindow : Window
{
    private readonly DispatcherTimer _hide = new() { Interval = TimeSpan.FromSeconds(3) };
    private Point _lastMouse;

    public OverlayWindow()
    {
        InitializeComponent();
        _hide.Tick += (_, _) =>
        {
            if (Bar.IsMouseOver || Bar.MenuOpen) return;
            _hide.Stop();
            Bar.Visibility = Visibility.Collapsed;
            Cursor = Cursors.None;
        };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) ShowControls();
            else _hide.Stop();
        };
        MouseMove += (_, e) =>
        {
            var position = e.GetPosition(this);
            if (position == _lastMouse) return; // WPF also raises this when content changes under a still mouse
            _lastMouse = position;
            ShowControls();
        };
    }

    // Buffering, reconnecting and the channel name must be seen even with the controls hidden.
    public void Follow(INotifyPropertyChanged player) => player.PropertyChanged += (_, e) =>
    {
        if (IsVisible && e.PropertyName is "Status" or "Title") ShowControls();
    };

    public void ShowControls()
    {
        Bar.Visibility = Visibility.Visible;
        Cursor = null;
        _hide.Stop();
        _hide.Start();
    }
}
