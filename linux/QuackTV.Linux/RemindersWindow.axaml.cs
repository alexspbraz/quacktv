using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using QuackTV.Core.ViewModels;

namespace QuackTV.Linux;

/// <summary>The reminders still to come, each with Cancel.</summary>
public sealed partial class RemindersWindow : Window
{
    private readonly Reminders? _reminders;

    public RemindersWindow() => InitializeComponent();

    public RemindersWindow(Reminders reminders) : this()
    {
        _reminders = reminders;
        reminders.Changed += Fill;
        Closed += (_, _) => reminders.Changed -= Fill;
        CloseButton.Click += (_, _) => Close();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Delete && List.SelectedItem is ReminderLine line) _ = reminders.RemoveAsync(line.Reminder);
        };
        Fill();
    }

    private void Fill()
    {
        List.ItemsSource = ReminderLine.All(_reminders!);
        Empty.IsVisible = _reminders!.Pending.Count == 0;
    }

    private void OnRemove(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is ReminderLine line) _ = _reminders!.RemoveAsync(line.Reminder);
    }
}
