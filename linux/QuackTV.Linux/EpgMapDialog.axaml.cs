using Avalonia.Controls;
using QuackTV.Core.Localization;
using QuackTV.Core.Storage;

namespace QuackTV.Linux;

/// <param name="XmltvId">The chosen guide channel, "" for none, null for automatic matching.</param>
public sealed record GuideChoice(string? XmltvId);

public sealed partial class EpgMapDialog : Window
{
    public EpgMapDialog(string channelName, IReadOnlyList<GuideChannel> guide)
    {
        InitializeComponent();
        Heading.Text = guide.Count > 0 ? L.F("Guide for {0}", channelName) : L.T("No guide has been loaded for this playlist yet.");
        // Names come from the guide: a TextBlock shows "_" as it is.
        Channels.ItemsSource = guide;

        SearchBox.TextChanged += (_, _) =>
        {
            var term = (SearchBox.Text ?? "").Trim();
            Channels.ItemsSource = guide.Where(c => c.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase)
                || c.Id.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
            if (Channels.ItemCount > 0) Channels.SelectedIndex = 0;
        };
        ChooseButton.Click += (_, _) => Choose();
        Channels.DoubleTapped += (_, _) => Choose();
        NoneButton.Click += (_, _) => Close(new GuideChoice(""));
        AutomaticButton.Click += (_, _) => Close(new GuideChoice(null));
        CancelButton.Click += (_, _) => Close(null);
        Opened += (_, _) => SearchBox.Focus();
    }

    private void Choose()
    {
        if (Channels.SelectedItem is GuideChannel channel) Close(new GuideChoice(channel.Id));
    }
}
