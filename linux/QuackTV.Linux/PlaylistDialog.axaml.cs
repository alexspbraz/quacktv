using Avalonia.Controls;
using QuackTV.Core.Localization;
using QuackTV.Core.Playlists;
using QuackTV.Core.Storage;
using QuackTV.Core.ViewModels;

namespace QuackTV.Linux;

public sealed record PlaylistInput(string Name, string Source, int RefreshHours, string EpgAddress, int EpgHours);

public sealed partial class PlaylistDialog : Window
{
    public PlaylistDialog() : this(null) { }

    public PlaylistDialog(Playlist? existing)
    {
        InitializeComponent();
        Title = existing is null ? L.T("Add playlist") : L.T("Edit playlist");
        NameBox.Text = existing?.Name ?? "";
        SourceBox.Text = existing?.Source ?? "";
        Select(RefreshBox, existing?.RefreshHours ?? 0);
        EpgBox.Text = existing?.EpgOverride ?? "";
        Select(EpgHoursBox, existing?.EpgHours ?? 12);

        BrowseSource.Click += async (_, _) => SourceBox.Text = await Pick(L.T("Playlists"), "*.m3u", "*.m3u8") ?? SourceBox.Text;
        BrowseGuide.Click += async (_, _) => EpgBox.Text = await Pick(L.T("XMLTV guides"), "*.xml", "*.gz") ?? EpgBox.Text;
        SaveButton.Click += (_, _) => Save();
        CancelButton.Click += (_, _) => Close(null);
        Opened += (_, _) => (existing is null ? SourceBox : NameBox).Focus();
    }

    private static Task<string?> Pick(string name, params string[] patterns) =>
        UiPlatform.Current.PickFileAsync(name, new FileKind(name, patterns), new FileKind(L.T("All files"), "*.*"));

    private static void Select(ComboBox box, int hours) =>
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string?)i.Tag == hours.ToString());

    private static int Hours(ComboBox box, int fallback) =>
        int.TryParse((box.SelectedItem as ComboBoxItem)?.Tag as string, out var hours) ? hours : fallback;

    private static bool Valid(string address) => PlaylistService.IsRemote(address)
        ? Uri.TryCreate(address, UriKind.Absolute, out _)
        : Path.IsPathFullyQualified(address) && File.Exists(address);

    private void Save()
    {
        var source = (SourceBox.Text ?? "").Trim().Trim('"', '\'');
        if (!Valid(source))
        {
            Error.Text = L.T("Enter an http or https address, or choose an existing file.");
            return;
        }
        var epg = (EpgBox.Text ?? "").Trim().Trim('"', '\'');
        if (epg.Length > 0 && !Valid(epg))
        {
            Error.Text = L.T("The guide must be an http or https address, or an existing file.");
            return;
        }
        var name = (NameBox.Text ?? "").Trim();
        if (name.Length == 0) name = PlaylistService.IsRemote(source) ? new Uri(source).Host : Path.GetFileNameWithoutExtension(source);
        Close(new PlaylistInput(name, source, Hours(RefreshBox, 0), epg, Hours(EpgHoursBox, 12)));
    }
}
