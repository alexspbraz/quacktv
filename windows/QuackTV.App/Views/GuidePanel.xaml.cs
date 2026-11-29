using System.Globalization;
using System.Windows.Controls;
using System.Windows.Data;

namespace QuackTV.App.Views;

public partial class GuidePanel : UserControl
{
    public GuidePanel() => InitializeComponent();

    private async void OnRemind(object sender, System.Windows.RoutedEventArgs e)
    {
        if (DataContext is QuackTV.Core.ViewModels.LibraryViewModel model) await model.ToggleReminderAsync();
    }
}

public sealed class HasStartedConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is DateTimeOffset start && start <= DateTimeOffset.UtcNow;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Guide times are stored in UTC; this shows them as the PC's clock would, with its 12/24 hour style.</summary>
public sealed class LocalTimeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is DateTimeOffset time ? time.ToLocalTime().ToString("t", CultureInfo.CurrentCulture) : "";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
