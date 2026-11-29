using QuackTV.Core.Localization;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using QuackTV.Core.ViewModels;
using QuackTV.Core.Playlists;
using QuackTV.Core.Storage;

namespace QuackTV.App.Views;

public partial class LibraryPanel : UserControl
{
    public LibraryPanel()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not LibraryViewModel model) return;
            model.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(LibraryViewModel.Section)) ShowSection(model.Section);
            };
            ShowSection(model.Section);
        };
    }

    private static (string, ChannelKind)[] Kinds => [(L.T("Live TV"), ChannelKind.Live), (L.T("VOD"), ChannelKind.Vod), (L.T("Radio"), ChannelKind.Radio)];

    private void ShowSection(Section section) =>
        (section switch { Section.Live => LiveTab, Section.Vod => VodTab, Section.Radio => RadioTab, _ => AllTab }).IsChecked = true;

    private void OnSection(object sender, RoutedEventArgs e)
    {
        if (DataContext is LibraryViewModel model)
            model.Section = sender == LiveTab ? Section.Live : sender == VodTab ? Section.Vod : sender == RadioTab ? Section.Radio : Section.All;
    }

    private void OnEditCategories(object sender, RoutedEventArgs e)
    {
        if (Model.SelectedPlaylist is not null)
            new CategoryDialog(Model) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private void Rename(string group)
    {
        var prompt = new NamePrompt(L.T("Rename category"), L.F("New name for \"{0}\"", group), group, []) { Owner = Window.GetWindow(this) };
        if (prompt.ShowDialog() == true) _ = Model.RenameGroupAsync(group, prompt.Value);
    }

    private void MoveToCategory(ChannelRow row)
    {
        var prompt = new NamePrompt(L.T("Move to category"), L.F("Category for \"{0}\" (choose one or type a new name)", row.Name), row.Group,
            Model.AllGroups().Select(g => g.Name)) { Owner = Window.GetWindow(this) };
        if (prompt.ShowDialog() == true) _ = Model.MoveChannelAsync(row, prompt.Value);
    }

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
        menu.Items.Add(Item(L.T("Play"), () => Model.Play(row)));
        menu.Items.Add(Item(row.Favourite ? L.T("Remove from favourites") : L.T("Add to favourites"), () => _ = Model.ToggleFavouriteAsync(row)));
        menu.Items.Add(Item(row.Hidden ? L.T("Unhide channel") : L.T("Hide channel"), () => _ = Model.ToggleHiddenAsync(row)));
        if (Model.ShowingFavourites)
        {
            menu.Items.Add(Item(L.T("Move up"), () => _ = Model.MoveFavouriteAsync(row, -1)));
            menu.Items.Add(Item(L.T("Move down"), () => _ = Model.MoveFavouriteAsync(row, 1)));
        }
        if (row.Group.Length > 0 && Model.IsGroupHidden(row.Group))
            menu.Items.Add(Item(L.F("Unhide group \"{0}\"", row.Group), () => _ = Model.SetGroupHiddenAsync(row.Group, false)));
        menu.Items.Add(Item(L.T("Choose guide channel…"), () => ChooseGuideChannel(row)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(L.T("Move to category…"), () => MoveToCategory(row)));
        foreach (var (label, kind) in Kinds)
            if (kind != row.Kind) menu.Items.Add(Item(L.F("Move to {0}", label), () => _ = Model.SetChannelKindAsync(row, kind)));
        menu.Items.Add(Item(L.T("Undo changes to this channel"), () => _ = Model.ResetChannelAsync(row)));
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
        menu.Items.Add(Item(L.F("Hide category \"{0}\"", group), () => _ = Model.SetGroupHiddenAsync(group, true)));
        menu.Items.Add(Item(L.T("Rename…"), () => Rename(group)));
        foreach (var (label, kind) in Kinds)
            if ((int)Model.Section - 1 != (int)kind) menu.Items.Add(Item(L.F("Move to {0}", label), () => _ = Model.SetGroupsKindAsync([group], kind)));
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

    private IReadOnlyList<ChannelRow>? _timelineChannels;

    public void ShowTimeline()
    {
        if (_timeline is not null && _timelineChannels == Model.Channels)
        {
            _timeline.Activate();
            return;
        }
        _timeline?.Close(); // the list has changed since it was opened
        if (Model.CreateTimeline() is not { } timeline) return;

        // The guide shows one playlist's data as it was. Switching, reloading or a new guide makes it wrong
        // (history would be written to the wrong playlist), so it closes.
        var opened = Model.SelectedPlaylist!;
        var window = new TimelineWindow(timeline, Model.SelectedChannel) { Owner = Window.GetWindow(this) };
        var model = Model;
        void CloseWhenOutdated(object? sender, PropertyChangedEventArgs e)
        {
            var now = model.SelectedPlaylist;
            if (now?.Id != opened.Id || now.Refreshed != opened.Refreshed || now.EpgUpdated != opened.EpgUpdated) window.Close();
        }
        model.PropertyChanged += CloseWhenOutdated;
        window.Closed += (_, _) =>
        {
            model.PropertyChanged -= CloseWhenOutdated;
            if (_timeline == window) _timeline = null;
        };
        (_timeline, _timelineChannels) = (window, Model.Channels);
        window.Show();
    }

    private void OnTimeline(object sender, RoutedEventArgs e) => ShowTimeline();

    private void OnSettings(object sender, RoutedEventArgs e) => ((MainWindow)Window.GetWindow(this)!).ShowSettings();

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
            L.F("Remove \"{0}\" with its favourites and history?", playlist.Name), L.T("Remove playlist"),
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer == MessageBoxResult.Yes) await Model.RemoveAsync(playlist);
    }
}
