using System.IO;
using System.Windows;
using QuackTV.App.Controls;
using QuackTV.App.Views;
using QuackTV.Core.Epg;
using QuackTV.Core.Net;
using QuackTV.Core.Playlists;
using QuackTV.Core.Storage;

namespace QuackTV.App;

public partial class App : Application
{
    // Composition root. An optional first argument is a file or stream address to open.
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // An unexpected failure in a click handler (disk full, locked database) is reported, not fatal.
        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show($"Something went wrong: {args.Exception.Message}", "QuackTV", MessageBoxButton.OK, MessageBoxImage.Warning);
            args.Handled = true;
        };
        try
        {
            var data = DataDirectory();
            Directory.CreateDirectory(data);
            var library = new Library(Path.Combine(data, "quacktv.db"));
            var http = Downloader.CreateHttpClient();
            var temp = Path.Combine(data, "temp");
            Logo.Cache = new LogoCache(http, Path.Combine(data, "logos"));
            MainWindow = new MainWindow(library, new PlaylistService(library, http, temp), new EpgService(library, http, temp),
                Path.Combine(data, "settings.json"), e.Args.FirstOrDefault());
            MainWindow.Show();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"QuackTV could not start: {ex.Message}", "QuackTV", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    // QUACKTV_DATA overrides; a portable.txt beside the program keeps data there instead of the user profile.
    private static string DataDirectory() =>
        Environment.GetEnvironmentVariable("QUACKTV_DATA") is { Length: > 0 } custom ? custom
        : File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.txt")) ? Path.Combine(AppContext.BaseDirectory, "data")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QuackTV");
}
