using Avalonia.Controls;

namespace QuackTV.Linux;

/// <summary>A question with OK and Cancel; with a starting text it also asks for one. The result is null on Cancel.</summary>
public sealed partial class PromptDialog : Window
{
    public PromptDialog() : this("", "") { }

    public PromptDialog(string title, string question, string? text = null)
    {
        InitializeComponent();
        Title = title;
        Question.Text = question;
        Value.IsVisible = text is not null;
        Value.Text = text ?? "";
        Ok.Click += (_, _) => Close(text is null ? "" : (Value.Text ?? "").Trim());
        Cancel.Click += (_, _) => Close(null);
        // Enter confirms a typed name; a yes/no question starts on Cancel, so Enter cannot delete by accident.
        Ok.IsDefault = text is not null;
        Opened += (_, _) => { if (text is null) Cancel.Focus(); else Value.Focus(); };
    }
}
