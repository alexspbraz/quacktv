using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using QuackTV.Core.Storage;
using QuackTV.Core.ViewModels;

namespace QuackTV.Linux;

/// <summary>The timeline guide, in its own window so the video keeps playing beside it.</summary>
public sealed partial class TimelineWindow : Window
{
    private readonly TimelineViewModel _model;
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMinutes(1) };

    public TimelineWindow(TimelineViewModel model, ChannelRow? select)
    {
        InitializeComponent();
        DataContext = _model = model;
        // Moves the "now" line.
        _clock.Tick += (_, _) =>
        {
            foreach (var element in this.GetVisualDescendants().OfType<TimelineElement>()) element.InvalidateVisual();
        };
        Closed += (_, _) => _clock.Stop();

        EarlierButton.Click += (_, _) => _model.Move(TimeSpan.FromHours(-1));
        LaterButton.Click += (_, _) => _model.Move(TimeSpan.FromHours(1));
        NowButton.Click += (_, _) => _model.GoToNow();
        PlayButton.Click += (_, _) => _model.PlaySelected();
        RemindButton.Click += async (_, _) => await _model.ToggleReminderAsync();
        Channels.DoubleTapped += (_, e) =>
        {
            if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not null) _model.PlaySelected();
        };
        Results.DoubleTapped += (_, _) => OpenResult();
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        AddHandler(PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel);
        Channels.SizeChanged += (_, _) => Dispatcher.UIThread.Post(AlignHeader, DispatcherPriority.Background);

        Opened += (_, _) =>
        {
            _model.SelectedChannel = _model.Channels.FirstOrDefault(c => c.Id == select?.Id) ?? _model.Channels.FirstOrDefault();
            Dispatcher.UIThread.Post(() =>
            {
                FocusRow();
                AlignHeader();
            }, DispatcherPriority.Background);
            _clock.Start();
        };
    }

    // The row itself must hold the focus, or the arrow keys start from nowhere.
    private void FocusRow()
    {
        if (_model.SelectedChannel is not { } row)
        {
            Channels.Focus();
            return;
        }
        Channels.ScrollIntoView(row);
        Channels.UpdateLayout();
        if (Channels.ContainerFromItem(row) is { } item) item.Focus();
        else Channels.Focus();
    }

    // Measured from a real row: padding and the scroll bar belong to the theme, not to constants here.
    private void AlignHeader()
    {
        if (Channels.GetVisualDescendants().OfType<TimelineRow>().FirstOrDefault() is not { Bounds.Width: > 0 } row) return;
        if (row.TranslatePoint(default, HeaderArea) is not { } origin) return;
        Header.Margin = new Thickness(origin.X, 0, 0, 0);
        Header.Width = row.Bounds.Width;
    }

    private void OpenResult()
    {
        if ((Results.SelectedItem ?? _model.Results.FirstOrDefault()) is not ProgrammeHit hit) return;
        _model.Open(hit);
        FocusRow();
    }

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.Shift) return;
        // Some desktops turn Shift+wheel into a sideways scroll.
        var delta = e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X;
        _model.Move(TimeSpan.FromMinutes(delta > 0 ? -30 : 30));
        e.Handled = true;
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        var focused = FocusManager?.GetFocusedElement() as Visual;
        var inSearch = focused == SearchBox;
        var inGrid = focused is not null && (focused == Channels || Channels.IsVisualAncestorOf(focused));
        var inResults = focused is not null && Results.IsVisualAncestorOf(focused);

        if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control) SearchBox.Focus();
        else if (e.Key == Key.Escape && _model.Searching) _model.Search = "";
        else if (e.Key == Key.Escape) Close();
        else if (e.Key == Key.Enter && (inSearch || inResults)) OpenResult();
        else if (e.Key == Key.Enter && inGrid) _model.PlaySelected();
        else if (e.Key == Key.Down && inSearch && Results.ItemCount > 0)
        {
            Results.SelectedIndex = 0;
            Results.ContainerFromIndex(0)?.Focus();
        }
        else if (inGrid && e.Key == Key.Left) _model.Step(-1);
        else if (inGrid && e.Key == Key.Right) _model.Step(1);
        else if (inGrid && e.Key == Key.Home) _model.GoToNow();
        else return;
        e.Handled = true;
    }
}
