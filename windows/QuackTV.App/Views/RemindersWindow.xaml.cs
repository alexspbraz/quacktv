using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using QuackTV.Core.ViewModels;

namespace QuackTV.App.Views;

/// <summary>The reminders still to come, each with Cancel.</summary>
public partial class RemindersWindow : Window
{
    private readonly Reminders _reminders;

    public RemindersWindow(Reminders reminders)
    {
        InitializeComponent();
        _reminders = reminders;
        reminders.Changed += Fill;
        Closed += (_, _) => reminders.Changed -= Fill;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Delete && List.SelectedItem is ReminderLine line) _ = reminders.RemoveAsync(line.Reminder);
        };
        Fill();
    }

    private void Fill()
    {
        List.ItemsSource = ReminderLine.All(_reminders);
        Empty.Visibility = _reminders.Pending.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ReminderLine line) _ = _reminders.RemoveAsync(line.Reminder);
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
