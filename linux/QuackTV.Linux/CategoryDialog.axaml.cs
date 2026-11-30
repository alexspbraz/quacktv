using Avalonia.Controls;
using Avalonia.Interactivity;
using QuackTV.Core.Localization;
using QuackTV.Core.Playlists;
using QuackTV.Core.ViewModels;

namespace QuackTV.Linux;

/// <summary>Shows, hides, renames and moves the playlist's categories. Every change is saved at once.</summary>
public sealed partial class CategoryDialog : Window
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

        SearchBox.TextChanged += (_, _) => Reload();
        CloseButton.Click += (_, _) => Close();
        ShowButton.Click += async (_, _) => await Apply(n => _model.SetGroupsHiddenAsync(n, false));
        HideButton.Click += async (_, _) => await Apply(n => _model.SetGroupsHiddenAsync(n, true));
        VodButton.Click += async (_, _) => await Apply(n => _model.SetGroupsKindAsync(n, ChannelKind.Vod));
        LiveButton.Click += async (_, _) => await Apply(n => _model.SetGroupsKindAsync(n, ChannelKind.Live));
        RadioButton.Click += async (_, _) => await Apply(n => _model.SetGroupsKindAsync(n, ChannelKind.Radio));
        // Ticks or unticks every category listed, so a search narrows what they change.
        SelectAllButton.Click += async (_, _) => await Apply(n => _model.SetGroupsHiddenAsync(n, false), Listed);
        UnselectAllButton.Click += async (_, _) => await Apply(n => _model.SetGroupsHiddenAsync(n, true), Listed);
        RenameButton.Click += async (_, _) => await Rename();
        ResetButton.Click += async (_, _) =>
        {
            var confirm = new PromptDialog(L.T("Undo all changes"), L.T("Undo every rename and move for this playlist?"));
            if (await confirm.ShowDialog<string?>(this) is null) return;
            await _model.ResetCategoriesAsync();
            Reload();
        };
        Opened += (_, _) => SearchBox.Focus();
    }

    private void Reload()
    {
        var term = (SearchBox.Text ?? "").Trim();
        var selected = Selected.ToHashSet();
        var items = _model.AllGroups()
            .Where(g => g.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase))
            .Select(g => new Item(g.Name, g.Count, !g.Hidden, g.Kind switch { ChannelKind.Vod => L.T("VOD"), ChannelKind.Radio => L.T("Radio"), _ => L.T("Live TV") }))
            .ToList();
        Categories.ItemsSource = items;
        foreach (var item in items.Where(i => selected.Contains(i.Name))) Categories.SelectedItems!.Add(item);
    }

    private IReadOnlyList<string> Selected => Categories.SelectedItems?.OfType<Item>().Select(i => i.Name).ToList() ?? [];

    private IReadOnlyList<string> Listed => Categories.Items.OfType<Item>().Select(i => i.Name).ToList();

    private async Task Apply(Func<IReadOnlyList<string>, Task> change, IReadOnlyList<string>? listed = null)
    {
        var names = listed ?? Selected;
        if (names.Count == 0) return;
        IsEnabled = false; // one change at a time
        await change(names);
        IsEnabled = true;
        Reload();
    }

    private async void OnTick(object? sender, RoutedEventArgs e)
    {
        // This also fires when the binding fills the box in, which the comparison filters out.
        if (sender is not CheckBox { DataContext: Item item } box || box.IsChecked == item.Shown) return;
        await _model.SetGroupsHiddenAsync([item.Name], box.IsChecked != true);
        Reload();
    }

    private async Task Rename()
    {
        if (Selected is not [var name]) return; // renaming is one at a time
        var prompt = new PromptDialog(L.T("Rename category"), L.F("New name for \"{0}\"", name), name);
        if (await prompt.ShowDialog<string?>(this) is not { Length: > 0 } renamed) return;
        await _model.RenameGroupAsync(name, renamed);
        Reload();
    }
}
