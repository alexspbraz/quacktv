using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using QuackTV.App.ViewModels;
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
            if (_model.SelectedChannel is { } row) Grid_.ScrollIntoView(row);
            Grid_.Focus();
            _clock.Start();
        };
    }

    private static void Redraw(DependencyObject element)
    {
        if (element is Controls.TimelineElement timeline) timeline.InvalidateVisual();
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(element); i++)
            Redraw(System.Windows.Media.VisualTreeHelper.GetChild(element, i));
    }

    private void OnEarlier(object sender, RoutedEventArgs e) => _model.Move(TimeSpan.FromHours(-1));
    private void OnLater(object sender, RoutedEventArgs e) => _model.Move(TimeSpan.FromHours(1));
    private void OnNow(object sender, RoutedEventArgs e) => _model.GoToNow();
    private void OnPlay(object sender, RoutedEventArgs e) => _model.PlaySelected();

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
        if (_model.SelectedChannel is { } row) Grid_.ScrollIntoView(row);
        Grid_.Focus();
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
        var inGrid = e.OriginalSource is ListBoxItem { DataContext: ChannelRow };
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
