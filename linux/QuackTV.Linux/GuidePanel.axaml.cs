using System.Globalization;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using QuackTV.Core.Storage;

namespace QuackTV.Linux;

public sealed partial class GuidePanel : UserControl
{
    // Guide times are stored in UTC; these show them as the computer's clock would, with its 12 or 24 hour style.
    public static readonly IValueConverter Times = new FuncValueConverter<Airing?, string>(a => a is null ? ""
        : $"{a.Start.ToLocalTime().ToString("t", CultureInfo.CurrentCulture)} - {a.Stop.ToLocalTime().ToString("t", CultureInfo.CurrentCulture)}");

    public static readonly IValueConverter HasStarted = new FuncValueConverter<DateTimeOffset, bool>(start => start <= DateTimeOffset.UtcNow);

    public static readonly IValueConverter Any = new FuncValueConverter<IReadOnlyCollection<Airing>?, bool>(list => list is { Count: > 0 });
    public static readonly IValueConverter None = new FuncValueConverter<IReadOnlyCollection<Airing>?, bool>(list => list is not { Count: > 0 });

    public GuidePanel() => InitializeComponent();

    private async void OnRemind(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is QuackTV.Core.ViewModels.LibraryViewModel model) await model.ToggleReminderAsync();
    }
}
