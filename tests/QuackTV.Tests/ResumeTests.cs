using System.Text;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;
using QuackTV.App.ViewModels;
using QuackTV.Core.Settings;
using QuackTV.Core.Storage;

namespace QuackTV.Tests;

public sealed class ResumeTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("quacktv-resume-").FullName;
    private readonly Library _library;

    public ResumeTests() => _library = new Library(Path.Combine(_dir, "t.db"));

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, recursive: true);
    }

    [Theory]
    [InlineData(600, 5400, 600)]   // in the middle
    [InlineData(10, 5400, 0)]      // barely started
    [InlineData(5200, 5400, 0)]    // only the credits left
    [InlineData(5400, 5400, 0)]    // finished
    [InlineData(40, 50, 0)]        // too short to be worth it
    [InlineData(600, 0, 0)]        // length unknown
    public void Remembers_a_position_only_where_it_helps(double position, double duration, double expected)
    {
        _library.SaveResume("http://h/movie/u/p/1.mkv", 300, 5400);

        _library.SaveResume("http://h/movie/u/p/1.mkv", position, duration);

        Assert.Equal(expected, _library.ResumeAt("http://h/movie/u/p/1.mkv"));
    }

    [Fact]
    public void Stores_no_readable_address_and_forgets_with_the_history()
    {
        _library.SaveResume("http://h/movie/alice/hunter2secret/1.mkv", 600, 5400);
        SqliteConnection.ClearAllPools();

        var bytes = Directory.GetFiles(_dir, "t.db*").SelectMany(File.ReadAllBytes).ToArray();
        Assert.DoesNotContain("hunter2secret", Encoding.Latin1.GetString(bytes));

        _library.ClearHistory();
        Assert.Equal(0, _library.ResumeAt("http://h/movie/alice/hunter2secret/1.mkv"));
    }

    // The real engine, headless: seek, stop, and play again from the same place.
    [Fact]
    public void A_recording_can_be_sought_and_resumes_where_it_was_left()
    {
        var wav = Path.Combine(_dir, "film.wav");
        MpvPlayerTests.WriteSilence(wav, seconds: 300);

        OnUiThread(async () =>
        {
            using var player = new PlayerViewModel(() => 0, new AppSettings(), () => { }, () => { })
            {
                EngineOverrides = new Dictionary<string, string> { ["vo"] = "null", ["ao"] = "null" },
                ResumeAt = _library.ResumeAt,
                SaveResume = _library.SaveResume,
            };
            player.OpenAddress(wav);
            await Until(() => player.CanSeek && player.Duration > 299);

            player.Position = 120; // as the slider does
            await Until(() => player.Position is > 119 and < 130);
            player.Skip(10);
            await Until(() => player.Position > 129);
            player.Stop.Execute(null);

            Assert.False(player.CanSeek);
            Assert.InRange(_library.ResumeAt(wav), 129, 140);

            player.OpenAddress(wav);
            await Until(() => player.CanSeek && player.Position > 128);
            Assert.Contains("Resumed", player.Status);

            player.StartOver();
            await Until(() => player.Position < 5);
        });
    }

    [Fact]
    public void A_live_channel_has_no_seek_bar()
    {
        OnUiThread(async () =>
        {
            using var player = new PlayerViewModel(() => 0, new AppSettings(), () => { }, () => { })
            {
                EngineOverrides = new Dictionary<string, string> { ["vo"] = "null", ["ao"] = "null" },
            };
            player.OpenAddress("http://127.0.0.1:9/live/channel.ts");
            await Task.Delay(500);

            Assert.False(player.CanSeek);
            Assert.False(player.CanChangeSpeed);
        });
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 300 && !condition(); i++) await Task.Delay(50);
        Assert.True(condition());
    }

    // The view model uses dispatcher timers and posts engine events to its thread, so that thread must pump.
    private static void OnUiThread(Func<Task> test)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                try { await test(); }
                catch (Exception ex) { failure = ex; }
                finally { dispatcher.InvokeShutdown(); }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }
}
