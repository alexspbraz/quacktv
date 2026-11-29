using QuackTV.Core.Localization;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using QuackTV.Core.Storage;

namespace QuackTV.Core.ViewModels;

public sealed record GuideDay(string Label, DateTime Date);

/// <summary>State of the timeline guide: which hours are shown, which programme is highlighted, and search.</summary>
public sealed class TimelineViewModel : INotifyPropertyChanged
{
    public static readonly TimeSpan Span = TimeSpan.FromHours(3);
    private static readonly TimeSpan Slot = TimeSpan.FromMinutes(30);
    private const int CachedChannels = 500;

    private readonly Library _library;
    private readonly Reminders _reminders;
    private readonly long _playlistId;
    private readonly Action<ChannelRow> _play;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Dictionary<string, IReadOnlyList<Airing>> _cache = [];
    private readonly IUiTimer _searchDelay = UiPlatform.Current.Timer(TimeSpan.FromMilliseconds(250));
    private DateTimeOffset _viewStart, _focusTime;
    private ChannelRow? _selectedChannel, _target;
    private Airing? _selected;
    private GuideDay? _selectedDay;
    private string _search = "", _channelName = "";
    private IReadOnlyList<ProgrammeHit> _results = [];
    private int _searchVersion;

    public TimelineViewModel(Library library, long playlistId, IReadOnlyList<ChannelRow> channels,
        Action<ChannelRow> play, Func<DateTimeOffset>? clock = null, Reminders? reminders = null)
    {
        (_library, _playlistId, Channels, _play, _clock) = (library, playlistId, channels, play, clock ?? (() => DateTimeOffset.Now));
        _reminders = reminders ?? new Reminders(library, _clock);
        var today = _clock().LocalDateTime.Date;
        Days = Enumerable.Range(-1, 9).Select(offset => new GuideDay(offset switch
        {
            -1 => L.T("Yesterday"),
            0 => L.T("Today"),
            1 => L.T("Tomorrow"),
            _ => today.AddDays(offset).ToString("dddd d MMM", CultureInfo.CurrentCulture),
        }, today.AddDays(offset))).ToList();
        _searchDelay.Tick += async () => await RunSearchAsync();
        GoToNow();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<ChannelRow> Channels { get; }
    public IReadOnlyList<GuideDay> Days { get; }
    public DateTimeOffset Now => _clock();

    /// <summary>Left edge of the timeline.</summary>
    public DateTimeOffset ViewStart
    {
        get => _viewStart;
        private set
        {
            if (!Change(ref _viewStart, value)) return;
            _selectedDay = Days.FirstOrDefault(d => d.Date == value.LocalDateTime.Date);
            Notify(nameof(SelectedDay));
        }
    }

    public GuideDay? SelectedDay
    {
        get => _selectedDay;
        set
        {
            if (value is null || value == _selectedDay) return;
            // Same time of day on the chosen date, in local time so a clock change does not shift it.
            Show(new DateTimeOffset(DateTime.SpecifyKind(value.Date + ViewStart.LocalDateTime.TimeOfDay, DateTimeKind.Local)));
        }
    }

    public ChannelRow? SelectedChannel
    {
        get => _selectedChannel;
        set
        {
            if (!Change(ref _selectedChannel, value) || value is null) return;
            _target = value;
            SelectedChannelName = value.Name;
            Selected = At(value, _focusTime);
        }
    }

    public Airing? Selected
    {
        get => _selected;
        private set
        {
            Change(ref _selected, value);
            NotifyReminder(); // also when the same programme is picked on another channel
        }
    }

    public bool CanRemind => _selected is { } p && _target is not null && _reminders.CanSet(p.Start);
    public string RemindLabel => CanRemind && _reminders.IsSet(_playlistId, _target!.Key, _selected!.Start)
        ? L.T("Remove reminder") : L.T("Remind me");

    public async Task ToggleReminderAsync()
    {
        if (!CanRemind) return;
        await _reminders.ToggleAsync(_playlistId, _target!.Key, _selected!.Start, _selected.Title);
        NotifyReminder();
    }

    private void NotifyReminder()
    {
        Notify(nameof(CanRemind));
        Notify(nameof(RemindLabel));
    }
    public string SelectedChannelName { get => _channelName; private set => Change(ref _channelName, value); }
    public IReadOnlyList<ProgrammeHit> Results { get => _results; private set => Change(ref _results, value); }
    public bool Searching => _search.Trim().Length > 0;

    public string Search
    {
        get => _search;
        set
        {
            if (!Change(ref _search, value)) return;
            Notify(nameof(Searching));
            _searchDelay.Stop();
            if (Searching) _searchDelay.Start();
            else Results = [];
        }
    }

    /// <summary>All stored programmes of a channel, read once and kept while its row is near.</summary>
    public IReadOnlyList<Airing> Programmes(string key)
    {
        if (_cache.TryGetValue(key, out var cached)) return cached;
        if (_cache.Count >= CachedChannels) _cache.Clear();
        return _cache[key] = _library.Schedule(_playlistId, key, Now.AddDays(-2), Now.AddDays(9));
    }

    public void GoToNow()
    {
        _focusTime = Now;
        ViewStart = Floor(Now);
        if (_selectedChannel is { } row) Selected = At(row, _focusTime);
    }

    public void Move(TimeSpan by) => Show(ViewStart + by);

    /// <summary>Highlights what is on a channel at a moment, as when it is clicked.</summary>
    public void Select(ChannelRow row, DateTimeOffset time)
    {
        _focusTime = time;
        SelectedChannel = row;
        Selected = At(row, time);
    }

    /// <summary>The next (+1) or previous (-1) programme on the selected channel.</summary>
    public void Step(int direction)
    {
        if (SelectedChannel is not { } row) return;
        var programmes = Programmes(row.Key);
        var current = Selected?.Start ?? _focusTime;
        var next = direction > 0
            ? programmes.FirstOrDefault(p => p.Start > current)
            : programmes.LastOrDefault(p => p.Start < current);
        if (next is null) return;

        Selected = next;
        _focusTime = next.Start;
        if (next.Start < ViewStart || next.Start >= ViewStart + Span - Slot) ViewStart = Floor(next.Start);
    }

    public async Task RunSearchAsync()
    {
        _searchDelay.Stop();
        var version = ++_searchVersion;
        var (text, now) = (Search, Now);
        var hits = await Task.Run(() => _library.SearchProgrammes(_playlistId, text, now));
        if (version == _searchVersion && text == Search) Results = hits;
    }

    public void Open(ProgrammeHit hit)
    {
        Search = "";
        var listed = Channels.FirstOrDefault(c => c.Id == hit.ChannelId) ?? Channels.FirstOrDefault(c => c.Key == hit.Key);
        _focusTime = hit.Airing.Start;
        ViewStart = Floor(hit.Airing.Start);
        // The channel may be outside the group the grid is showing; it can still be read about and played.
        SelectedChannel = listed;
        _target = listed ?? new ChannelRow(hit.ChannelId, hit.Key, hit.ChannelName, "", false, false, null);
        SelectedChannelName = hit.ChannelName;
        Selected = hit.Airing;
    }

    public void PlaySelected()
    {
        if (_target is { } row) _play(row);
    }

    private void Show(DateTimeOffset start)
    {
        var earliest = Floor(Now.AddDays(-1));
        var latest = Floor(Now.AddDays(7));
        ViewStart = Floor(start < earliest ? earliest : start > latest ? latest : start);
        _focusTime = ViewStart;
        if (_selectedChannel is { } row) Selected = At(row, _focusTime);
    }

    private Airing? At(ChannelRow row, DateTimeOffset time) =>
        Programmes(row.Key).FirstOrDefault(p => p.Start <= time && p.Stop > time);

    private static DateTimeOffset Floor(DateTimeOffset time) =>
        DateTimeOffset.FromUnixTimeSeconds(time.ToUnixTimeSeconds() / (long)Slot.TotalSeconds * (long)Slot.TotalSeconds).ToLocalTime();

    private bool Change<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Notify(name);
        return true;
    }

    private void Notify(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
