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
        Title = existing is null ? "Add playlist" : "Edit playlist";
        NameBox.Text = existing?.Name ?? "";
        SourceBox.Text = existing?.Source ?? "";
        RefreshBox.SelectedValue = (existing?.RefreshHours ?? 0).ToString();
        Loaded += (_, _) => (existing is null ? SourceBox : NameBox).Focus();
    }

    public string PlaylistName { get; private set; } = "";
    public string Source { get; private set; } = "";
    public int RefreshHours { get; private set; }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Playlists|*.m3u;*.m3u8|All files|*.*" };
        if (dialog.ShowDialog(this) == true) SourceBox.Text = dialog.FileName;
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        Source = SourceBox.Text.Trim().Trim('"');
        var valid = PlaylistService.IsRemote(Source)
            ? Uri.TryCreate(Source, UriKind.Absolute, out _)
            : Path.IsPathFullyQualified(Source) && File.Exists(Source);
        if (!valid)
        {
            Error.Text = "Enter an http or https address, or choose an existing file.";
            return;
        }
        PlaylistName = NameBox.Text.Trim();
        if (PlaylistName.Length == 0)
            PlaylistName = PlaylistService.IsRemote(Source) ? new Uri(Source).Host : Path.GetFileNameWithoutExtension(Source);
        RefreshHours = int.Parse((string?)RefreshBox.SelectedValue ?? "0");
        DialogResult = true;
    }
}
