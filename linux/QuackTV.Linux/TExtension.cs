using Avalonia.Markup.Xaml;
using QuackTV.Core.Localization;

namespace QuackTV.Linux;

/// <summary>Text in views: <c>{l:T 'Add playlist'}</c>.</summary>
public sealed class TExtension(string text) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => L.T(text);
}
