using QuackTV.Core.Localization;
using System.Windows;
using System.Windows.Controls;
using QuackTV.Core.ViewModels;
using QuackTV.Core.Playlists;

namespace QuackTV.App.Views;

/// <summary>Shows, hides, renames and moves the playlist's categories. Every change is saved at once.</summary>
public partial class CategoryDialog : Window
{
    public sealed record Item(string Name, int Count, bool Shown, string Kind)
    {
        public string ShowLabel => L.F("Show {0}", Name);
    }

    private readonly LibraryViewModel _model;

    public CategoryDialog(LibraryViewModel model)
    {
        InitializeComponent();
        _model = model;
        Reload();
        Loaded += (_, _) => SearchBox.Focus();
    }

    private void Reload()
    {
        var term = SearchBox.Text.Trim();
        var selected = Categories.SelectedItems.Cast<Item>().Select(i => i.Name).ToHashSet();
        var items = _model.AllGroups()
            .Where(g => g.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase))
            .Select(g => new Item(g.Name, g.Count, !g.Hidden, g.Kind switch { ChannelKind.Vod => L.T("VOD"), ChannelKind.Radio => L.T("Radio"), _ => L.T("Live TV") }))
            .ToList();
        Categories.ItemsSource = items;
        foreach (var item in items.Where(i => selected.Contains(i.Name))) Categories.SelectedItems.Add(item);
    }

    private IReadOnlyList<string> Selected => Categories.SelectedItems.Cast<Item>().Select(i => i.Name).ToList();

    // Ticks or unticks every category listed, so a search narrows what they change.
    private async void OnSelectAll(object sender, RoutedEventArgs e) => await Apply(n => _model.SetGroupsHiddenAsync(n, false), Listed);
    private async void OnUnselectAll(object sender, RoutedEventArgs e) => await Apply(n => _model.SetGroupsHiddenAsync(n, true), Listed);

    private IReadOnlyList<string> Listed => Categories.Items.Cast<Item>().Select(i => i.Name).ToList();

    private async Task Apply(Func<IReadOnlyList<string>, Task> change, IReadOnlyList<string>? listed = null)
    {
        var names = listed ?? Selected;
        if (names.Count == 0) return;
        IsEnabled = false; // one change at a time
        await change(names);
        IsEnabled = true;
        Reload();
    }

    private void OnSearch(object sender, TextChangedEventArgs e)
    {
        if (_model is not null) Reload();
    }

    private async void OnTick(object sender, RoutedEventArgs e)
    {
        // Checked/Unchecked rather than Click, so screen readers toggling the box save too. These also fire when the
        // binding fills the box in, which the comparison filters out.
        if (sender is not CheckBox { DataContext: Item item } box || box.IsChecked == item.Shown) return;
        await _model.SetGroupsHiddenAsync([item.Name], box.IsChecked != true);
        Reload();
    }

    private async void OnShow(object sender, RoutedEventArgs e) => await Apply(n => _model.SetGroupsHiddenAsync(n, false));
    private async void OnHide(object sender, RoutedEventArgs e) => await Apply(n => _model.SetGroupsHiddenAsync(n, true));
    private async void OnVod(object sender, RoutedEventArgs e) => await Apply(n => _model.SetGroupsKindAsync(n, ChannelKind.Vod));
    private async void OnLive(object sender, RoutedEventArgs e) => await Apply(n => _model.SetGroupsKindAsync(n, ChannelKind.Live));
    private async void OnRadio(object sender, RoutedEventArgs e) => await Apply(n => _model.SetGroupsKindAsync(n, ChannelKind.Radio));

    private async void OnRename(object sender, RoutedEventArgs e)
    {
        if (Selected is not [var name]) return; // renaming is one at a time
        var prompt = new NamePrompt(L.T("Rename category"), L.F("New name for \"{0}\"", name), name, []) { Owner = this };
        if (prompt.ShowDialog() != true) return;
        await _model.RenameGroupAsync(name, prompt.Value);
        Reload();
    }

    private async void OnReset(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, L.T("Undo every rename and move for this playlist?"), L.T("Undo all changes"),
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await _model.ResetCategoriesAsync();
        Reload();
    }
}
