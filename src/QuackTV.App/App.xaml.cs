using System.Windows;
using QuackTV.App.Views;

namespace QuackTV.App;

public partial class App : Application
{
    // Composition root. An optional first argument is a file or stream address to play.
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        MainWindow = new MainWindow(e.Args.FirstOrDefault());
        MainWindow.Show();
    }
}
