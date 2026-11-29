using System.Windows.Markup;
using QuackTV.Core.Localization;

namespace QuackTV.App.Localization;

/// <summary>Text in XAML: <c>{l:T 'Add playlist'}</c>.</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TExtension(string text) : MarkupExtension
{
    [ConstructorArgument("text")]
    public string Text { get; } = text;

    public override object ProvideValue(IServiceProvider serviceProvider) => L.T(Text);
}
