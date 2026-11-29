using QuackTV.Core.ViewModels;
using QuackTV.Core.Localization;
using System.Globalization;
using System.IO;
using System.Windows.Markup;
using System.Windows;
using QuackTV.App.Controls;
using QuackTV.App.Views;
using QuackTV.Core.Epg;
using QuackTV.Core.Logging;
using QuackTV.Core.Settings;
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
            Log.Error($"unexpected: {args.Exception}");
            MessageBox.Show(L.F("Something went wrong: {0}", args.Exception.Message), "QuackTV", MessageBoxButton.OK, MessageBoxImage.Warning);
            args.Handled = true;
        };
        try
        {
            var data = DataDirectory();
            Directory.CreateDirectory(data);
            var logs = Path.Combine(data, "logs");
            Log.Target = new FileLog(logs);
            Log.Info($"QuackTV {Version} starting, Windows {Environment.OSVersion.Version}, .NET {Environment.Version}");
            AppDomain.CurrentDomain.UnhandledException += (_, args) => Log.Error($"crash: {args.ExceptionObject}");
            var settings = AppSettings.Load(Path.Combine(data, "settings.json"));
            ApplyLanguage(settings.Language);
            ApplyTheme(settings.Theme);
            var library = new Library(Path.Combine(data, "quacktv.db"));
            var http = Downloader.CreateHttpClient();
            var temp = Path.Combine(data, "temp");
            RemoveLeftovers(temp);
            var logos = new LogoCache(http, Path.Combine(data, "logos"));
            Logo.Cache = settings.ShowLogos ? logos : null;
            UiPlatform.Current = new WpfUiPlatform();
            MainWindow = new MainWindow(library, new PlaylistService(library, http, temp), new EpgService(library, http, temp),
                settings, new AppPaths(data, logos), e.Args.FirstOrDefault());
            MainWindow.Show();
        }
        catch (Exception ex)
        {
            Log.Error($"startup: {ex}");
            MessageBox.Show(L.F("QuackTV could not start: {0}", ex.Message), "QuackTV", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    // A crash during a download leaves the file behind, and a playlist file holds the account password.
    // Only old ones: a second running copy may be downloading right now.
    private static void RemoveLeftovers(string temp)
    {
        if (!Directory.Exists(temp)) return;
        foreach (var file in Directory.GetFiles(temp, "*.download"))
            try
            {
                if (DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TimeSpan.FromMinutes(10)) File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"could not remove a temporary file: {ex.Message}");
            }
    }

    public static string Version => typeof(App).Assembly.GetName().Version?.ToString(3) ?? "?";

    private static CultureInfo CultureFor(string code)
    {
        try { return CultureInfo.GetCultureInfo(code == L.English ? "en-GB" : code); }
        catch (CultureNotFoundException) { return CultureInfo.CurrentCulture; } // an unusual file name
    }

    // Chosen at start only: views read their text once. A chosen language also sets how dates and numbers look.
    private static void ApplyLanguage(string language)
    {
        var chosen = L.Use(language);
        var culture = language == "System" ? CultureInfo.CurrentCulture : CultureFor(chosen);
        CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = culture;
        // XAML formats dates in bindings with the element's language, which is not the thread's culture by default.
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(culture.IetfLanguageTag)));
    }

    // Chosen at start only: swapping theme dictionaries under live windows leaves styles half old.
    private void ApplyTheme(string theme)
    {
        var light = theme == "Light" || (theme == "System" &&
            Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 0) is 1);
        if (!light) return;
#pragma warning disable WPF0001 // the Fluent theme is still marked experimental
        ThemeMode = ThemeMode.Light;
#pragma warning restore WPF0001
        var colours = Resources.MergedDictionaries.SelectMany(Flatten)
            .First(d => d.Source?.OriginalString.EndsWith("Dark.xaml", StringComparison.OrdinalIgnoreCase) == true);
        colours.Source = new Uri("pack://application:,,,/QuackTV;component/Themes/Light.xaml");

        static IEnumerable<ResourceDictionary> Flatten(ResourceDictionary d) => d.MergedDictionaries.SelectMany(Flatten).Prepend(d);
    }

    // QUACKTV_DATA overrides; a portable.txt beside the program keeps data there instead of the user profile.
    private static string DataDirectory() =>
        Environment.GetEnvironmentVariable("QUACKTV_DATA") is { Length: > 0 } custom ? custom
        : File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.txt")) ? Path.Combine(AppContext.BaseDirectory, "data")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QuackTV");
}
