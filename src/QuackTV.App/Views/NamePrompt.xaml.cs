using System.Windows;

namespace QuackTV.App.Views;

public partial class NamePrompt : Window
{
    public NamePrompt(string title, string question, string current, IEnumerable<string> suggestions)
    {
        InitializeComponent();
        Title = title;
        Question.Text = question;
        Box.ItemsSource = suggestions.ToList();
        Box.Text = current;
        Loaded += (_, _) => Box.Focus();
    }

    public string Value { get; private set; } = "";

    private void OnOk(object sender, RoutedEventArgs e)
    {
        Value = Box.Text.Trim();
        if (Value.Length > 0) DialogResult = true;
    }
}
