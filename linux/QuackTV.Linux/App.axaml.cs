using System.Globalization;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;
using QuackTV.Core;
using QuackTV.Core.Epg;
using QuackTV.Core.Localization;
using QuackTV.Core.Logging;
using QuackTV.Core.Net;
using QuackTV.Core.Playlists;
using QuackTV.Core.Settings;
using QuackTV.Core.Storage;
using QuackTV.Core.ViewModels;

namespace QuackTV.Linux;

public sealed class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    // Composition root. An optional first argument is a file or stream address to open.
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return;
        var data = AppPaths.DataDirectory();
        Directory.CreateDirectory(data);
        Log.Target = new FileLog(Path.Combine(data, "logs"));
        Log.Info($"QuackTV starting, {Environment.OSVersion}, .NET {Environment.Version}");
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Log.Error($"crash: {args.ExceptionObject}");
        // An unexpected failure in a click handler (disk full, locked database) is logged, not fatal.
        Dispatcher.UIThread.UnhandledException += (_, args) =>
        {
            Log.Error($"unexpected: {args.Exception}");
            args.Handled = true;
        };

        var settings = AppSettings.Load(Path.Combine(data, "settings.json"));
        var chosen = L.Use(settings.Language);
        if (settings.Language != "System" && chosen != L.English)
            try { CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo(chosen); }
            catch (CultureNotFoundException) { } // an unusual file name
        RequestedThemeVariant = settings.Theme switch { "Light" => ThemeVariant.Light, "System" => ThemeVariant.Default, _ => ThemeVariant.Dark };

        var library = new Library(Path.Combine(data, "quacktv.db"))
        {
            SortByName = settings.SortByName,
            GuideOffsetHours = settings.GuideOffsetHours,
        };
        var http = Downloader.CreateHttpClient();
        var temp = Path.Combine(data, "temp");
        AppPaths.RemoveLeftovers(temp);
        var logos = new LogoCache(http, Path.Combine(data, "logos"));
        _ = Task.Run(() => logos.Trim());
        Logo.Cache = settings.ShowLogos ? logos : null;

        MainWindow? window = null;
        UiPlatform.Current = new AvaloniaUiPlatform(() => window);
        desktop.MainWindow = window = new MainWindow(library, new PlaylistService(library, http, temp),
            new EpgService(library, http, temp), settings, new AppPaths(data, logos),
                // The player takes web addresses and full paths; a bare file name means the one here.
                desktop.Args?.FirstOrDefault() is { } open && File.Exists(open) ? Path.GetFullPath(open) : desktop.Args?.FirstOrDefault());
        base.OnFrameworkInitializationCompleted();
    }
}
