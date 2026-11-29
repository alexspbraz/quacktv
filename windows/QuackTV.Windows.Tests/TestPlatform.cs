using System.Runtime.CompilerServices;
using QuackTV.Core.ViewModels;

namespace QuackTV.Tests;

internal static class TestPlatform
{
    [ModuleInitializer]
    public static void Use() => UiPlatform.Current = new QuackTV.App.WpfUiPlatform();
}
