using QuackTV.Core.Epg;
using QuackTV.Core.Playlists;
using QuackTV.Core.Settings;
using QuackTV.Core.Storage;
using QuackTV.Core.ViewModels;

namespace QuackTV.Tests;

public sealed class ReminderTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("quacktv-remind-").FullName;
    private readonly Library _library;
    private readonly long _id;
    private readonly string _key;
    private DateTimeOffset _now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);

    public ReminderTests()
    {
        _library = new Library(Path.Combine(_dir, "test.db"));
        _id = _library.AddPlaylist("A", @"C:\a.m3u", 0);
        Import();
        _key = _library.Channels(_id, ChannelFilter.All, null)[0].Key;
    }

    public void Dispose() => TestFolder.Delete(_dir);

    private void Import() => _library.ReplaceChannels(_id,
        [new ChannelEntry("One", "http://h/1") { TvgId = "one" }, new ChannelEntry("Two", "http://h/2") { TvgId = "two" }], () => null);

    private (Reminders, List<Reminder>) New()
    {
        var reminders = new Reminders(_library, () => _now);
        reminders.Reload();
        var due = new List<Reminder>();
        reminders.Due += due.Add;
        return (reminders, due);
    }

    [Fact]
    public async Task Fires_once_a_minute_before_the_start()
    {
        var (reminders, due) = New();
        var start = _now.AddMinutes(10);
        await reminders.ToggleAsync(_id, _key, start, "The News");
        Assert.True(reminders.IsSet(_id, _key, start));

        _now = start.AddSeconds(-61);
        await reminders.CheckAsync();
        Assert.Empty(due);

        _now = start.AddSeconds(-60);
        await reminders.CheckAsync();
        await reminders.CheckAsync();

        Assert.Equal(new Reminder(_id, _key, start, "The News", "One"), due.Single());
        Assert.Empty(reminders.Pending);
        Assert.Empty(_library.Reminders());
    }

    [Fact]
    public async Task A_reload_before_the_row_is_gone_does_not_fire_it_twice()
    {
        var (reminders, due) = New();
        var start = _now.AddSeconds(30);
        await reminders.ToggleAsync(_id, _key, start, "Once");
        await reminders.CheckAsync();

        _library.AddReminder(_id, _key, start, "Once"); // as if the delete were still waiting for an import
        reminders.Reload();
        await reminders.CheckAsync();
        Assert.Single(due);

        // Asked for again by the user, it fires again.
        await reminders.ToggleAsync(_id, _key, start, "Once");
        await reminders.CheckAsync();
        Assert.Equal(2, due.Count);
    }

    [Fact]
    public async Task Past_ones_are_dropped_without_a_word()
    {
        var (reminders, _) = New();
        await reminders.ToggleAsync(_id, _key, _now.AddMinutes(5), "Missed while closed");

        _now = _now.AddHours(1);
        var (later, due) = New();
        await later.CheckAsync();

        Assert.Empty(due);
        Assert.Empty(_library.Reminders());
    }

    [Fact]
    public async Task Is_kept_across_restarts_and_refreshes_until_cancelled()
    {
        var (reminders, _) = New();
        await reminders.ToggleAsync(_id, _key, _now.AddHours(2), "Later");
        await reminders.ToggleAsync(_id, _key, _now.AddHours(1), "Sooner");
        Import();

        var (again, _) = New();
        Assert.Equal(["Sooner", "Later"], again.Pending.Select(r => r.Title));

        await again.ToggleAsync(_id, _key, _now.AddHours(1), "Sooner");
        await again.RemoveAsync(again.Pending.Single());
        Assert.Empty(_library.Reminders());
    }

    [Fact]
    public async Task Goes_with_its_playlist_and_stays_out_of_backups()
    {
        var (reminders, _) = New();
        await reminders.ToggleAsync(_id, _key, _now.AddHours(1), "Secret plan");

        Assert.DoesNotContain("Secret plan", Backup.Export(_library, new AppSettings(), includeAddresses: true));
        _library.RemovePlaylist(_id);
        reminders.Reload();

        Assert.Empty(reminders.Pending);
    }

    [Fact]
    public async Task The_list_shows_the_day_and_the_time()
    {
        var (reminders, _) = New();
        var start = _now.AddHours(1);
        await reminders.ToggleAsync(_id, _key, start, "Film night");

        var line = ReminderLine.All(reminders).Single();

        Assert.Contains(start.ToLocalTime().ToString("t", System.Globalization.CultureInfo.CurrentCulture), line.Text);
        Assert.Contains("Film night", line.Text);
        Assert.Contains("One", line.Text);
        Assert.Equal("Cancel reminder for Film night", line.CancelName);
    }

    private LibraryViewModel Model(List<ChannelEntry> played)
    {
        var http = PlaylistService.CreateHttpClient();
        return new LibraryViewModel(_library, new PlaylistService(_library, http, _dir), new EpgService(_library, http, _dir), played.Add);
    }

    private void Guide()
    {
        var now = DateTimeOffset.UtcNow;
        Programme P(double from, string title) =>
            new("one", now.AddHours(from).ToUnixTimeSeconds(), now.AddHours(from + 1).ToUnixTimeSeconds(), title, null, null, null, null);
        _library.ReplaceGuide(_id, [new EpgChannel("one", ["One"], null), P(-0.5, "On now"), P(0.5, "Next up")], now.AddDays(-1), now.AddDays(1));
        _library.Rematch(_id);
    }

    [Fact]
    public async Task The_guide_panel_offers_it_for_what_has_not_started()
    {
        Guide();
        var model = Model([]);
        await model.StartAsync();
        model.SelectedChannel = model.Channels[0];
        await model.ShowGuideAsync();

        Assert.Equal("On now", model.SelectedProgramme!.Title);
        Assert.False(model.CanRemind);

        model.SelectedProgramme = model.Upcoming[1];
        Assert.True(model.CanRemind);
        Assert.Equal("Remind me", model.RemindLabel);
        await model.ToggleReminderAsync();
        Assert.Equal("Remove reminder", model.RemindLabel);
        Assert.Equal("Next up", model.Reminders.Pending.Single().Title);
        await model.ToggleReminderAsync();
        Assert.Equal("Remind me", model.RemindLabel);

        model.SelectedChannel = model.Channels[1]; // no guide
        await model.ShowGuideAsync();
        Assert.False(model.CanRemind);
    }

    [Fact]
    public async Task The_timeline_offers_it_too_and_shares_the_list()
    {
        Guide();
        var model = Model([]);
        await model.StartAsync();
        var timeline = model.CreateTimeline()!;
        timeline.SelectedChannel = timeline.Channels[0];
        Assert.False(timeline.CanRemind);

        timeline.Step(1);
        Assert.True(timeline.CanRemind);
        await timeline.ToggleReminderAsync();

        Assert.Equal("Remove reminder", timeline.RemindLabel);
        Assert.Equal("Next up", model.Reminders.Pending.Single().Title);
    }

    [Fact]
    public async Task Watching_switches_playlist_and_plays_the_channel()
    {
        var other = _library.AddPlaylist("B", @"C:\b.m3u", 0);
        _library.ReplaceChannels(other, [new ChannelEntry("Elsewhere", "http://h/b")], () => null);
        var key = _library.Channels(other, ChannelFilter.All, null)[0].Key;
        _library.SetHidden(other, key, true); // asked for, so played all the same
        var played = new List<ChannelEntry>();
        var model = Model(played);
        await model.StartAsync();

        await model.WatchAsync(new Reminder(other, key, _now, "Show", "Elsewhere"));

        Assert.Equal(other, model.SelectedPlaylist!.Id);
        Assert.Equal("http://h/b", played.Single().Url);

        await model.WatchAsync(new Reminder(other, "gone", _now, "Show", "Old channel"));
        Assert.Single(played);
        Assert.Contains("Old channel", model.Message);
    }
}
