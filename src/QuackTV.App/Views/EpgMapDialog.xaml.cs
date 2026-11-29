using QuackTV.Core.Localization;
using System.Windows;
using System.Windows.Controls;
using QuackTV.Core.Storage;

namespace QuackTV.App.Views;

public partial class EpgMapDialog : Window
{
    private readonly IReadOnlyList<GuideChannel> _all;

    public EpgMapDialog(string channelName, IReadOnlyList<GuideChannel> guide)
    {
        InitializeComponent();
        _all = guide;
        Heading.Text = guide.Count > 0 ? L.F("Guide for {0}", channelName) : L.T("No guide has been loaded for this playlist yet.");
        Channels.ItemsSource = guide;
        Loaded += (_, _) => SearchBox.Focus();
    }

    /// <summary>The chosen guide channel, "" for none, null for automatic matching.</summary>
    public string? XmltvId { get; private set; }

    private void OnSearch(object sender, TextChangedEventArgs e)
    {
        var term = SearchBox.Text.Trim();
        Channels.ItemsSource = _all.Where(c => c.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase)
            || c.Id.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
        if (Channels.Items.Count > 0) Channels.SelectedIndex = 0;
    }

    private void OnChoose(object sender, RoutedEventArgs e)
    {
        if (Channels.SelectedItem is not GuideChannel channel) return;
        XmltvId = channel.Id;
        DialogResult = true;
    }

    private void OnNone(object sender, RoutedEventArgs e)
    {
        XmltvId = "";
        DialogResult = true;
    }

    private void OnAutomatic(object sender, RoutedEventArgs e)
    {
        XmltvId = null;
        DialogResult = true;
    }
}
