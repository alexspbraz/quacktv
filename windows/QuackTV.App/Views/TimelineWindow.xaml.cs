using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using QuackTV.Core.ViewModels;
using QuackTV.Core.Storage;

namespace QuackTV.App.Views;

/// <summary>The timeline guide, in its own window so the video keeps playing beside it.</summary>
public partial class TimelineWindow : Window
{
    private readonly TimelineViewModel _model;
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMinutes(1) };

    public TimelineWindow(TimelineViewModel model, ChannelRow? select)
    {
        InitializeComponent();
        DataContext = _model = model;
        _clock.Tick += (_, _) => Redraw(this); // moves the "now" line
        Closed += (_, _) => _clock.Stop();
        PreviewKeyDown += OnKey;
        PreviewMouseWheel += OnWheel;
        Loaded += (_, _) =>
        {
            _model.SelectedChannel = _model.Channels.FirstOrDefault(c => c.Id == select?.Id) ?? _model.Channels.FirstOrDefault();
            FocusRow();
            AlignHeader();
            _clock.Start();
        };
    }

    private static void Redraw(DependencyObject element)
    {
        if (element is Controls.TimelineElement timeline) timeline.InvalidateVisual();
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(element); i++)
            Redraw(System.Windows.Media.VisualTreeHelper.GetChild(element, i));
    }

    // The row itself must hold the focus, or the arrow keys start from nowhere.
    private void FocusRow()
    {
        if (_model.SelectedChannel is not { } row)
        {
            Grid_.Focus();
            return;
        }
        Grid_.ScrollIntoView(row);
        Grid_.UpdateLayout();
        if (Grid_.ItemContainerGenerator.ContainerFromItem(row) is ListBoxItem item) item.Focus();
        else Grid_.Focus();
    }

    private void OnGridSizeChanged(object sender, SizeChangedEventArgs e) =>
        Dispatcher.BeginInvoke(AlignHeader, DispatcherPriority.Loaded);

    // Measured from a real row: padding and the scroll bar belong to the theme, not to constants here.
    private void AlignHeader()
    {
        if (Find<Controls.TimelineRow>(Grid_) is not { ActualWidth: > 0 } row) return;
        Header.Margin = new Thickness(row.TranslatePoint(new Point(), HeaderArea).X, 0, 0, 0);
        Header.Width = row.ActualWidth;
    }

    private static T? Find<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is T found) return found;
            if (Find<T>(child) is { } deeper) return deeper;
        }
        return null;
    }

    private void OnEarlier(object sender, RoutedEventArgs e) => _model.Move(TimeSpan.FromHours(-1));
    private void OnLater(object sender, RoutedEventArgs e) => _model.Move(TimeSpan.FromHours(1));
    private void OnNow(object sender, RoutedEventArgs e) => _model.GoToNow();
    private void OnPlay(object sender, RoutedEventArgs e) => _model.PlaySelected();
    private async void OnRemind(object sender, RoutedEventArgs e) => await _model.ToggleReminderAsync();

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(Grid_, source) is ListBoxItem)
            _model.PlaySelected();
    }

    private void OnResultDoubleClick(object sender, MouseButtonEventArgs e) => OpenResult();

    private void OpenResult()
    {
        if ((Results.SelectedItem ?? _model.Results.FirstOrDefault()) is not ProgrammeHit hit) return;
        _model.Open(hit);
        FocusRow();
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Shift) return;
        _model.Move(TimeSpan.FromMinutes(e.Delta > 0 ? -30 : 30));
        e.Handled = true;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        var inSearch = e.OriginalSource == SearchBox;
        var inGrid = Grid_.IsKeyboardFocusWithin;
        var inResults = e.OriginalSource is ListBoxItem { DataContext: ProgrammeHit };

        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) SearchBox.Focus();
        else if (e.Key == Key.Escape && _model.Searching) _model.Search = "";
        else if (e.Key == Key.Escape) Close();
        else if (e.Key == Key.Enter && (inSearch || inResults)) OpenResult();
        else if (e.Key == Key.Enter && inGrid) _model.PlaySelected();
        else if (e.Key == Key.Down && inSearch && Results.Items.Count > 0)
        {
            Results.SelectedIndex = 0;
            (Results.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem)?.Focus();
        }
        else if (inGrid && e.Key == Key.Left) _model.Step(-1);
        else if (inGrid && e.Key == Key.Right) _model.Step(1);
        else if (inGrid && e.Key == Key.Home) _model.GoToNow();
        else return;
        e.Handled = true;
    }
}
