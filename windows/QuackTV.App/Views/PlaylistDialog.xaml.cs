using QuackTV.Core.Localization;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using QuackTV.Core.Playlists;
using QuackTV.Core.Storage;

namespace QuackTV.App.Views;

public partial class PlaylistDialog : Window
{
    public PlaylistDialog(Playlist? existing)
    {
        InitializeComponent();
        Title = existing is null ? L.T("Add playlist") : L.T("Edit playlist");
        NameBox.Text = existing?.Name ?? "";
        SourceBox.Text = existing?.Source ?? "";
        RefreshBox.SelectedValue = (existing?.RefreshHours ?? 0).ToString();
        EpgBox.Text = existing?.EpgOverride ?? "";
        EpgHoursBox.SelectedValue = (existing?.EpgHours ?? 12).ToString();
        Loaded += (_, _) => (existing is null ? SourceBox : NameBox).Focus();
    }

    public string PlaylistName { get; private set; } = "";
    public string Source { get; private set; } = "";
    public int RefreshHours { get; private set; }
    public string EpgAddress { get; private set; } = "";
    public int EpgHours { get; private set; }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = $"{L.T("Playlists")}|*.m3u;*.m3u8|{L.T("All files")}|*.*" };
        if (dialog.ShowDialog(this) == true) SourceBox.Text = dialog.FileName;
    }

    private void OnBrowseGuide(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = $"{L.T("XMLTV guides")}|*.xml;*.gz|{L.T("All files")}|*.*" };
        if (dialog.ShowDialog(this) == true) EpgBox.Text = dialog.FileName;
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        Source = SourceBox.Text.Trim().Trim('"');
        var valid = PlaylistService.IsRemote(Source)
            ? Uri.TryCreate(Source, UriKind.Absolute, out _)
            : Path.IsPathFullyQualified(Source) && File.Exists(Source);
        if (!valid)
        {
            Error.Text = L.T("Enter an http or https address, or choose an existing file.");
            return;
        }
        EpgAddress = EpgBox.Text.Trim().Trim('"');
        if (EpgAddress.Length > 0 && !(PlaylistService.IsRemote(EpgAddress)
                ? Uri.TryCreate(EpgAddress, UriKind.Absolute, out _)
                : Path.IsPathFullyQualified(EpgAddress) && File.Exists(EpgAddress)))
        {
            Error.Text = L.T("The guide must be an http or https address, or an existing file.");
            return;
        }
        EpgHours = int.Parse((string?)EpgHoursBox.SelectedValue ?? "12");
        PlaylistName = NameBox.Text.Trim();
        if (PlaylistName.Length == 0)
            PlaylistName = PlaylistService.IsRemote(Source) ? new Uri(Source).Host : Path.GetFileNameWithoutExtension(Source);
        RefreshHours = int.Parse((string?)RefreshBox.SelectedValue ?? "0");
        DialogResult = true;
    }
}
