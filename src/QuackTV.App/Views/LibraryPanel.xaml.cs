using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using QuackTV.App.ViewModels;
using QuackTV.Core.Storage;

namespace QuackTV.App.Views;

public partial class LibraryPanel : UserControl
{
    public LibraryPanel() => InitializeComponent();

    private LibraryViewModel Model => (LibraryViewModel)DataContext;

    public void FocusSearch()
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    /// <summary>Plays the selected channel, or the first result when nothing is selected.</summary>
    public void PlaySelected()
    {
        if ((Model.SelectedChannel ?? Model.Channels.FirstOrDefault()) is { } row) Model.Play(row);
    }

    public void ToggleSelectedFavourite()
    {
        if (Model.SelectedChannel is { } row) _ = Model.ToggleFavouriteAsync(row);
    }

    private void OnChannelDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Only a double click on a row, not on the scroll bar.
        if (e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(ChannelList, source) is ListBoxItem { DataContext: ChannelRow row })
            Model.Play(row);
    }

    // Brings a programmatically selected channel (the last one watched) into view.
    private void OnChannelSelected(object sender, SelectionChangedEventArgs e)
    {
        if (ChannelList.SelectedItem is { } item) ChannelList.ScrollIntoView(item);
    }

    private void OnChannelMenu(object sender, ContextMenuEventArgs e)
    {
        var menu = ChannelList.ContextMenu!;
        menu.Items.Clear();
        if (Model.SelectedChannel is not { } row)
        {
            e.Handled = true;
            return;
        }
        menu.Items.Add(Item("Play", () => Model.Play(row)));
        menu.Items.Add(Item(row.Favourite ? "Remove from favourites" : "Add to favourites", () => _ = Model.ToggleFavouriteAsync(row)));
        menu.Items.Add(Item(row.Hidden ? "Unhide channel" : "Hide channel", () => _ = Model.ToggleHiddenAsync(row)));
        if (row.Group.Length > 0 && Model.IsGroupHidden(row.Group))
            menu.Items.Add(Item($"Unhide group \"{row.Group}\"", () => _ = Model.SetGroupHiddenAsync(row.Group, false)));
        menu.Items.Add(Item("Choose guide channel\u2026", () => ChooseGuideChannel(row)));
    }

    private void OnFilterMenu(object sender, ContextMenuEventArgs e)
    {
        var menu = FilterList.ContextMenu!;
        menu.Items.Clear();
        if (Model.SelectedFilter?.Filter is not { Kind: FilterKind.Group, Group: { } group })
        {
            e.Handled = true;
            return;
        }
        menu.Items.Add(Item($"Hide group \"{group}\"", () => _ = Model.SetGroupHiddenAsync(group, true)));
    }

    private void ChooseGuideChannel(ChannelRow row)
    {
        var channels = Model.GuideChannels();
        var dialog = new EpgMapDialog(row.Name, channels) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) _ = Model.SetMappingAsync(row, dialog.XmltvId);
    }

    private async void OnUpdateGuide(object sender, RoutedEventArgs e)
    {
        if (Model.SelectedPlaylist is { } playlist) await Model.UpdateGuideAsync(playlist.Id, force: true);
    }

    private TimelineWindow? _timeline;

    public void ShowTimeline()
    {
        if (_timeline is not null)
        {
            _timeline.Activate();
            return;
        }
        if (Model.CreateTimeline() is not { } timeline) return;
        _timeline = new TimelineWindow(timeline, Model.SelectedChannel) { Owner = Window.GetWindow(this) };
        _timeline.Closed += (_, _) => _timeline = null;
        _timeline.Show();
    }

    private void OnTimeline(object sender, RoutedEventArgs e) => ShowTimeline();

    private static MenuItem Item(string header, Action action)
    {
        // A TextBlock header: names come from the playlist and "_" must not become an access key.
        var item = new MenuItem { Header = new TextBlock { Text = header } };
        item.Click += (_, _) => action();
        return item;
    }

    private async void OnAdd(object sender, RoutedEventArgs e)
    {
        var dialog = new PlaylistDialog(null) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await Model.SaveAsync(null, dialog.PlaylistName, dialog.Source, dialog.RefreshHours, dialog.EpgAddress, dialog.EpgHours);
    }

    private async void OnEdit(object sender, RoutedEventArgs e)
    {
        if (Model.SelectedPlaylist is not { } playlist) return;
        var dialog = new PlaylistDialog(playlist) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await Model.SaveAsync(playlist.Id, dialog.PlaylistName, dialog.Source, dialog.RefreshHours, dialog.EpgAddress, dialog.EpgHours);
    }

    private async void OnRefresh(object sender, RoutedEventArgs e)
    {
        if (Model.SelectedPlaylist is { } playlist) await Model.RefreshAsync(playlist.Id);
    }

    private async void OnRemove(object sender, RoutedEventArgs e)
    {
        if (Model.SelectedPlaylist is not { } playlist) return;
        var answer = MessageBox.Show(Window.GetWindow(this)!,
            $"Remove \"{playlist.Name}\" with its favourites and history?", "Remove playlist",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer == MessageBoxResult.Yes) await Model.RemoveAsync(playlist);
    }
}
