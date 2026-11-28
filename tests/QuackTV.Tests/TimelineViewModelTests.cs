using Microsoft.Data.Sqlite;
using QuackTV.App.ViewModels;
using QuackTV.Core.Epg;
using QuackTV.Core.Playlists;
using QuackTV.Core.Storage;

namespace QuackTV.Tests;

public sealed class TimelineViewModelTests : IDisposable
{
    // A fixed clock, mid-day so that nothing here crosses midnight in any time zone's day list.
    private static readonly DateTimeOffset Now = new(new DateTime(2026, 11, 28, 12, 10, 0, DateTimeKind.Local));
    private readonly string _dir = Directory.CreateTempSubdirectory("quacktv-tl-").FullName;
    private readonly List<string> _played = [];
    private readonly TimelineViewModel _model;

    public TimelineViewModelTests()
    {
        var library = new Library(Path.Combine(_dir, "t.db"));
        var id = library.AddPlaylist("A", @"C:\a.m3u", 0);
        library.ReplaceChannels(id, [new ChannelEntry("One", "http://h/1") { TvgId = "one" }, new ChannelEntry("Two", "http://h/2") { TvgId = "two" }], () => null);
        static Programme P(string channel, double from, double to, string title) =>
            new(channel, Now.AddHours(from).ToUnixTimeSeconds(), Now.AddHours(to).ToUnixTimeSeconds(), title, null, null, null, null);
        library.ReplaceGuide(id,
            [new EpgChannel("one", ["One"], null), new EpgChannel("two", ["Two"], null),
             P("one", -1, 1, "Morning"), P("one", 1, 5, "Matinee"), P("one", 5, 6, "Evening"), P("one", 48, 49, "Zebra Hour"),
             P("two", -2, 4, "Marathon")],
            Now.AddDays(-1), Now.AddDays(7));
        library.Rematch(id);
        _model = new TimelineViewModel(library, id, library.Channels(id, ChannelFilter.All, null), r => _played.Add(r.Name), () => Now);
        _model.SelectedChannel = _model.Channels[0];
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Opens_on_the_current_half_hour_with_what_is_on_selected()
    {
        Assert.Equal(new TimeSpan(12, 0, 0), _model.ViewStart.LocalDateTime.TimeOfDay);
        Assert.Equal("Morning", _model.Selected!.Title);
        Assert.Equal("Today", _model.SelectedDay!.Label);
        Assert.Equal(["Yesterday", "Today", "Tomorrow"], _model.Days.Take(3).Select(d => d.Label));
    }

    [Fact]
    public void Arrow_steps_follow_the_programmes_and_keep_them_in_view()
    {
        _model.Step(1);
        _model.Step(1);

        Assert.Equal("Evening", _model.Selected!.Title);
        Assert.InRange(_model.Selected.Start, _model.ViewStart, _model.ViewStart + TimelineViewModel.Span);
        _model.Step(-1);
        Assert.Equal("Matinee", _model.Selected!.Title);
    }

    [Fact]
    public void Changing_channel_keeps_the_time()
    {
        _model.SelectedChannel = _model.Channels[1];
        Assert.Equal("Marathon", _model.Selected!.Title);
        Assert.Equal("Two", _model.SelectedChannelName);
    }

    [Fact]
    public void Moving_stays_inside_the_stored_days_and_now_returns()
    {
        _model.Move(TimeSpan.FromDays(-30));
        Assert.True(_model.ViewStart >= Now.AddDays(-1).AddHours(-1));
        _model.Move(TimeSpan.FromDays(60));
        Assert.True(_model.ViewStart <= Now.AddDays(7));
        _model.SelectedDay = _model.Days[2];
        Assert.Equal(Now.Date.AddDays(1), _model.ViewStart.LocalDateTime.Date);
        _model.GoToNow();
        Assert.Equal("Morning", _model.Selected!.Title);
    }

    [Fact]
    public async Task A_search_result_jumps_to_its_time_and_can_be_played()
    {
        _model.Search = "zebra";
        await _model.RunSearchAsync();
        var hit = Assert.Single(_model.Results);

        _model.Open(hit);
        _model.PlaySelected();

        Assert.Equal(("Zebra Hour", ""), (_model.Selected!.Title, _model.Search));
        Assert.Equal(Now.Date.AddDays(2), _model.ViewStart.LocalDateTime.Date);
        Assert.Equal(["One"], _played);
    }
}
