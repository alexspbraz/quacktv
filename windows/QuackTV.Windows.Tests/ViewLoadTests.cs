using System.Windows;
using System.Windows.Controls;
using QuackTV.App.Views;
using QuackTV.Core.Storage;

namespace QuackTV.Tests;

/// <summary>XAML mistakes (a missing resource, a bad property) only show up when a view is built.</summary>
public class ViewLoadTests
{
    private static QuackTV.Core.ViewModels.TimelineViewModel Timeline()
    {
        var path = Path.Combine(Path.GetTempPath(), $"quacktv-view-{Guid.NewGuid():N}.db");
        return new(new Library(path), 1, [], _ => { });
    }

    private static QuackTV.Core.AppPaths Paths()
    {
        var dir = Path.Combine(Path.GetTempPath(), "quacktv-view");
        return new(dir, new QuackTV.Core.Net.LogoCache(new System.Net.Http.HttpClient(), Path.Combine(dir, "logos")));
    }

    private static QuackTV.Core.ViewModels.LibraryViewModel Model()
    {
        var path = Path.Combine(Path.GetTempPath(), $"quacktv-view-{Guid.NewGuid():N}.db");
        var library = new Library(path);
        var http = new System.Net.Http.HttpClient();
        return new(library, new QuackTV.Core.Playlists.PlaylistService(library, http, Path.GetTempPath()),
            new QuackTV.Core.Epg.EpgService(library, http, Path.GetTempPath()), _ => { });
    }

    [Fact]
    public void Every_view_builds_with_the_application_resources()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var app = new QuackTV.App.App();
                app.InitializeComponent();
                var guide = new[] { new GuideChannel("a.pt", "Alpha"), new GuideChannel("b.pt", "Beta") };
                var windows = new Window[]
                {
                    new PlaylistDialog(null),
                    new PlaylistDialog(new Playlist(1, "A", @"C:\a.m3u", 6, null, null)),
                    new EpgMapDialog("A", guide),
                    new OverlayWindow(),
                    new NamePrompt("t", "q", "v", ["a"]),
                    new CategoryDialog(Model()),
                    new SettingsWindow(new QuackTV.Core.Settings.AppSettings(), Paths(),
                        new QuackTV.Core.ViewModels.PlayerViewModel(() => 0, new QuackTV.Core.Settings.AppSettings(), () => { }, () => { }), null),
                    new TimelineWindow(Timeline(), null),
                    new ReminderDialog("A starts now on B", () => { }),
                    new RemindersWindow(Model().Reminders),
                    new PlaylistDialog(new Playlist(2, "B", "https://host/b.m3u", 0, null, null),
                        new QuackTV.Core.Playback.DrmSettings("widevine", "https://host/license", "A: b")),
                };
                foreach (var element in windows.Select(w => (FrameworkElement)w.Content)
                             .Concat([new LibraryPanel(), new GuidePanel(), new ControlBar()]))
                {
                    element.Measure(new Size(900, 600));
                    element.Arrange(new Rect(0, 0, 900, 600));
                }
                var player = new QuackTV.Core.ViewModels.PlayerViewModel(() => 0, new QuackTV.Core.Settings.AppSettings(), () => { }, () => { });
                var menu = ControlBar.BuildOptions(player);
                Assert.Equal(["Last channel", "Audio track", "Subtitles", "Picture", "Speed", "Network buffer", "Sleep timer", "Playback statistics"],
                    menu.Items.OfType<MenuItem>().Select(i => (string)i.Header));
                Assert.Equal("widevine", ((ComboBox)windows[^1].FindName("SystemBox")).SelectedValue);
                Assert.Equal("https://host/license", ((TextBox)windows[^1].FindName("LicenseBox")).Text);
                var search = (TextBox)windows[2].FindName("SearchBox");
                search.Text = "bet";
                Assert.Single(((ListBox)windows[2].FindName("Channels")).Items);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }
}
