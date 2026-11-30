using QuackTV.Core.Localization;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using QuackTV.Core.Epg;
using QuackTV.Core.Logging;
using QuackTV.Core.Playlists;
using QuackTV.Core.Settings;
using QuackTV.Core.Storage;

namespace QuackTV.Core.ViewModels;

public sealed record FilterItem(string Label, ChannelFilter Filter, string Count = "", bool HiddenGroup = false);

/// <summary>Playlists, the filter sidebar and the channel list. Database work runs off the UI thread.</summary>
public sealed class LibraryViewModel : INotifyPropertyChanged
{
    private readonly Library _library;
    private readonly PlaylistService _service;
    private readonly Action<ChannelEntry> _play;
    private readonly EpgService _epg;
    private readonly HashSet<long> _updatingGuide = [];
    private readonly IUiTimer _clock = UiPlatform.Current.Timer(TimeSpan.FromSeconds(30));
    private readonly IUiTimer _numberDelay = UiPlatform.Current.Timer(TimeSpan.FromSeconds(1.5));
    private string _number = "";
    private long? _playing;
    // The channel on now and the one before it, by key: ids change when a playlist is refreshed.
    private (long Playlist, string Key)? _current, _lastChannel;
    private readonly Dictionary<long, CancellationTokenSource> _refreshing = [];
    private readonly IUiTimer _searchDelay = UiPlatform.Current.Timer(TimeSpan.FromMilliseconds(150));
    private readonly IUiTimer _autoRefresh = UiPlatform.Current.Timer(TimeSpan.FromMinutes(15));
    private int _version;
    private IReadOnlyList<Playlist> _playlists = [];
    private IReadOnlyList<FilterItem> _filters = [];
    private IReadOnlyList<ChannelRow> _channels = [];
    private Playlist? _selectedPlaylist;
    private FilterItem? _selectedFilter;
    private ChannelRow? _selectedChannel;
    private string _search = "", _message = "";
    private Section _section = Section.All;
    private long? _sectionChosenFor;
    private bool _hasVod, _hasRadio;
    private IReadOnlyList<Airing> _upcoming = [];
    private Airing? _selectedProgramme;
    private bool _hasSeries, _seriesView, _posterGrid = true, _posterImages = true;
    private int _posterColumns = 1;
    private IReadOnlyList<IReadOnlyList<ChannelRow>> _posterRows = [];
    // The show and season being looked into, if any.
    private ChannelRow? _show;
    private int? _season;
    // Whose programmes Upcoming holds, which for a moment after a change is not the selected channel.
    private (long Playlist, string Key)? _upcomingFor;

    public LibraryViewModel(Library library, PlaylistService service, EpgService epg, Action<ChannelEntry> play)
    {
        (_library, _service, _epg, _play) = (library, service, epg, play);
        Reminders = new Reminders(library);
        Reminders.Changed += NotifyReminder;
        _clock.Tick += async () => await ShowGuideAsync();
        _numberDelay.Tick += () => PlayNumber();
        _searchDelay.Tick += async () =>
        {
            _searchDelay.Stop();
            await (Loading = LoadChannelsAsync());
        };
        _autoRefresh.Tick += () => RefreshDue();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<Playlist> Playlists { get => _playlists; private set => Change(ref _playlists, value); }
    public IReadOnlyList<FilterItem> Filters { get => _filters; private set => Change(ref _filters, value); }
    public IReadOnlyList<ChannelRow> Channels
    {
        get => _channels;
        private set
        {
            if (Change(ref _channels, value)) ShowPosters();
        }
    }

    /// <summary>Completes when the list asked for last is shown.</summary>
    public Task Loading { get; private set; } = Task.CompletedTask;

    /// <summary>The playlist has shows, so VOD is split into Films and Series.</summary>
    public bool HasSeries { get => _hasSeries; private set => Change(ref _hasSeries, value); }

    public bool SeriesView
    {
        get => _seriesView;
        set
        {
            if (!Change(ref _seriesView, value)) return;
            LeaveShow();
            _selectedFilter = null; // films and series have their own categories
            Loading = ShowPlaylistAsync();
        }
    }

    public bool CanGoBack => _show is not null;
    public string SeriesPath => _show is null ? "" : _season is { } n ? $"{_show.Name} › {L.F("Season {0}", n)}" : _show.Name;

    /// <summary>The user's Grid or List choice for films and series.</summary>
    public bool PosterGrid
    {
        get => _posterGrid;
        set
        {
            if (Change(ref _posterGrid, value)) ShowPosters();
        }
    }

    /// <summary>False when logos are switched off: posters are then titles only.</summary>
    public bool PosterImages { get => _posterImages; set => Change(ref _posterImages, value); }

    /// <summary>Whether the grid is on screen: VOD, but not inside a show, where a list reads better.</summary>
    public bool ShowGrid => _posterGrid && _section == Section.Vod && _show is null;

    /// <summary>How many posters fit across; the view sets it from its width.</summary>
    public int PosterColumns
    {
        get => _posterColumns;
        set
        {
            if (Change(ref _posterColumns, Math.Max(1, value))) ShowPosters();
        }
    }

    /// <summary>The grid as rows, so an ordinary virtualizing list can show it.</summary>
    public IReadOnlyList<IReadOnlyList<ChannelRow>> PosterRows { get => _posterRows; private set => Change(ref _posterRows, value); }

    private void ShowPosters()
    {
        PosterRows = ShowGrid ? _channels.Chunk(_posterColumns).ToList() : [];
        Notify(nameof(ShowGrid));
    }

    /// <summary>The arrow keys in the grid: selects and returns the poster that way, staying inside the list.</summary>
    public ChannelRow? MoveInGrid(int across, int down)
    {
        var count = _channels.Count;
        if (count == 0) return null;
        var at = -1;
        for (var i = 0; i < count && at < 0; i++)
            if (_channels[i] == _selectedChannel) at = i;
        var to = at < 0 ? 0 : (int)Math.Clamp(at + across + (long)down * _posterColumns, int.MinValue, int.MaxValue);
        if (at >= 0 && down < 0 && to < 0) to = at % _posterColumns;
        else if (at >= 0 && down > 0 && to >= count) to = at / _posterColumns < (count - 1) / _posterColumns ? count - 1 : at;
        return SelectedChannel = _channels[Math.Clamp(to, 0, count - 1)];
    }

    private void LeaveShow()
    {
        if (_show is null) return;
        (_show, _season) = (null, null);
        NotifyPath();
    }

    private void NotifyPath()
    {
        Notify(nameof(CanGoBack));
        Notify(nameof(SeriesPath));
    }

    /// <summary>From a season to its show, from a show to the list.</summary>
    public async Task BackAsync()
    {
        if (_show is not { } show) return;
        var left = _season is { } n ? L.F("Season {0}", n) : show.Name;
        if (_season is null) _show = null;
        else _season = null;
        NotifyPath();
        await (Loading = LoadChannelsAsync());
        SelectedChannel = Channels.FirstOrDefault(c => c.IsFolder && c.Name == left) ?? SelectedChannel;
    }

    private async Task OpenFolderAsync(ChannelRow folder)
    {
        if (_selectedPlaylist is not { } playlist) return;
        if (folder.Season is { } season) _season = season;
        else
        {
            // From a mixed list (all, favourites, search) the view moves to Series first.
            if (_section != Section.Vod || !_seriesView)
            {
                (_section, _seriesView, _selectedFilter) = (Section.Vod, true, null);
                Notify(nameof(Section));
                Notify(nameof(SeriesView));
                await LoadFiltersAsync();
            }
            (_show, _season) = (folder, null);
        }
        NotifyPath();
        string? failure = null;
        // An Xtream show's episodes are asked for the first time it is opened.
        if (folder.Season is null && folder.ShowId is { } id && (await Task.Run(() => _library.Seasons(playlist.Id, folder))).Count == 0)
        {
            Channels = [];
            Message = L.F("Loading {0}…", folder.Name);
            try
            {
                await _service.LoadEpisodesAsync(playlist.Id, id);
            }
            catch (Exception ex) // the UI boundary
            {
                failure = $"{folder.Name}: {ex.Message}";
                Log.Warn($"playlist {playlist.Id}, show {id} failed: {ex.Message}");
            }
        }
        await LoadChannelsAsync();
        if (failure is not null && _show == folder) Message = failure;
    }
    public string Message { get => _message; private set => Change(ref _message, value); }
    /// <summary>Current and following programmes of the selected channel.</summary>
    public IReadOnlyList<Airing> Upcoming { get => _upcoming; private set => Change(ref _upcoming, value); }
    public Airing? SelectedProgramme
    {
        get => _selectedProgramme;
        set
        {
            if (Change(ref _selectedProgramme, value)) NotifyReminder();
        }
    }

    public Reminders Reminders { get; }

    /// <summary>Whether the highlighted programme is still to come.</summary>
    public bool CanRemind => _selectedProgramme is { } p && _upcomingFor is { } of && of.Playlist == _selectedPlaylist?.Id
        && of.Key == _selectedChannel?.Key && Reminders.CanSet(p.Start);

    public string RemindLabel => CanRemind && Reminders.IsSet(_upcomingFor!.Value.Playlist, _upcomingFor.Value.Key, _selectedProgramme!.Start)
        ? L.T("Remove reminder") : L.T("Remind me");

    public Task ToggleReminderAsync() => CanRemind
        ? Reminders.ToggleAsync(_upcomingFor!.Value.Playlist, _upcomingFor.Value.Key, _selectedProgramme!.Start, _selectedProgramme.Title)
        : Task.CompletedTask;

    private void NotifyReminder()
    {
        Notify(nameof(CanRemind));
        Notify(nameof(RemindLabel));
    }

    /// <summary>Plays the channel of a reminder, whichever playlist is showing.</summary>
    public async Task WatchAsync(Reminder reminder)
    {
        if (Playlists.FirstOrDefault(p => p.Id == reminder.PlaylistId) is not { } playlist) return;
        if (_selectedPlaylist?.Id != playlist.Id)
        {
            SelectedPlaylist = playlist;
            await Loading;
        }
        if (await Task.Run(() => _library.Row(playlist.Id, reminder.Key)) is { } row) Play(row);
        else
        {
            Message = L.F("{0} is no longer in the playlist.", reminder.Channel);
            Announce?.Invoke(Message);
        }
    }

    /// <summary>The VOD and Radio tabs exist only while there is something to show in them.</summary>
    public bool HasVod { get => _hasVod; private set => Change(ref _hasVod, value); }
    public bool HasRadio { get => _hasRadio; private set => Change(ref _hasRadio, value); }

    /// <summary>Live TV, VOD, radio or everything. Filters the groups and the channel list.</summary>
    public Section Section
    {
        get => _section;
        set
        {
            if (!Change(ref _section, value)) return;
            LeaveShow();
            Loading = ShowPlaylistAsync();
        }
    }

    public ChannelRow? SelectedChannel
    {
        get => _selectedChannel;
        set
        {
            var old = _selectedChannel;
            if (!Change(ref _selectedChannel, value)) return;
            if (old is not null) old.IsSelected = false;
            if (value is not null) value.IsSelected = true;
            _ = ShowUpcomingAsync();
        }
    }

    // Setters react only to real choices; WPF also writes null while a list is being replaced.
    public Playlist? SelectedPlaylist
    {
        get => _selectedPlaylist;
        set
        {
            if (value is null || value.Id == _selectedPlaylist?.Id) return;
            Change(ref _selectedPlaylist, value);
            LeaveShow();
            Loading = ShowPlaylistAsync();
        }
    }

    public FilterItem? SelectedFilter
    {
        get => _selectedFilter;
        set
        {
            if (value is null || value.Filter == _selectedFilter?.Filter) return;
            Change(ref _selectedFilter, value);
            LeaveShow();
            Loading = LoadChannelsAsync();
        }
    }

    public string Search
    {
        get => _search;
        set
        {
            if (!Change(ref _search, value)) return;
            LeaveShow();
            _searchDelay.Stop();
            _searchDelay.Start();
        }
    }

    /// <summary>Plays the channel watched last, if the playlist remembers one.</summary>
    public void PlayLastWatched()
    {
        if (_selectedPlaylist is { } p && _library.Channels(p.Id, ChannelFilter.Recent, null).FirstOrDefault() is { } last)
            Play(Channels.FirstOrDefault(c => c.Id == last.Id) ?? last);
    }

    public async Task ForgetHistoryAsync()
    {
        await HistorySaved;
        await Task.Run(_library.ClearHistory);
        await LoadChannelsAsync();
    }

    public async Task StartAsync()
    {
        ReloadPlaylists(null);
        await ShowPlaylistAsync();
        var last = _selectedPlaylist is { } p
            ? await Task.Run(() => _library.Channels(p.Id, ChannelFilter.Recent, null).FirstOrDefault())
            : null;
        if (last is not null) SelectedChannel = Channels.FirstOrDefault(c => c.Id == last.Id);
        _autoRefresh.Start();
        _clock.Start();
        Reminders.Start();
        RefreshDue();
    }

    /// <summary>Fills in what is on now. Called on a timer so progress bars move.</summary>
    public async Task ShowGuideAsync()
    {
        if (_selectedPlaylist is not { } playlist) return;
        var (rows, at) = (_channels, DateTimeOffset.UtcNow);
        var onAir = await Task.Run(() => _library.OnAir(playlist.Id, at));
        if (rows != _channels) return;
        foreach (var row in rows) row.Show(onAir.GetValueOrDefault(row.Key), at);
        await ShowUpcomingAsync();
    }

    private async Task ShowUpcomingAsync()
    {
        var (playlist, row) = (_selectedPlaylist, _selectedChannel);
        var programmes = playlist is null || row is null
            ? []
            : await Task.Run(() => _library.Upcoming(playlist.Id, row.Key, DateTimeOffset.UtcNow, 24));
        if (row != _selectedChannel) return;
        var keep = _selectedProgramme?.Start;
        if (!programmes.SequenceEqual(Upcoming)) Upcoming = programmes;
        _upcomingFor = playlist is null || row is null ? null : (playlist.Id, row.Key);
        SelectedProgramme = Upcoming.FirstOrDefault(p => p.Start == keep) ?? Upcoming.FirstOrDefault();
        NotifyReminder(); // the same programme may be on another channel, or may have started
    }

    public async Task UpdateGuideAsync(long id, bool force)
    {
        if (Playlists.FirstOrDefault(p => p.Id == id) is not { } playlist) return;
        if (EpgService.Sources(playlist).Count == 0)
        {
            if (force) Message = L.T("No guide address. Edit the playlist to add one.");
            return;
        }
        if (!_updatingGuide.Add(id)) return;
        if (force) Message = L.T("Updating the guide…");
        string outcome;
        try
        {
            var result = await _epg.RefreshAsync(id, force);
            Log.Info($"guide {id}: {(result.NotModified ? "not modified" : $"{result.Programmes} programmes, {result.Matched} matched")}");
            outcome = result.NotModified ? L.T("The guide is up to date.")
                : result.Matched == 1 ? L.T("Guide updated: 1 channel has programmes.")
                : L.F("Guide updated: {0:N0} channels have programmes.", result.Matched);
            foreach (var failure in result.Failures)
            {
                outcome += " " + L.F("Guide {0}: {1}", failure.Position, failure.Message);
                Log.Warn($"guide {id}, number {failure.Position} failed: {failure.Message}");
            }
        }
        catch (Exception ex) // the UI boundary: the stored guide stays
        {
            outcome = L.F("Guide: {0}", ex.Message);
            Log.Warn($"guide {id} failed: {ex.Message}");
        }
        finally
        {
            _updatingGuide.Remove(id);
        }
        ReloadPlaylists(null);
        await ShowGuideAsync();
        if (id == _selectedPlaylist?.Id) Message = outcome;
    }

    /// <summary>The timeline for the channels now listed, or null without a playlist.</summary>
    public TimelineViewModel? CreateTimeline() => _selectedPlaylist is not { } playlist ? null
        : new TimelineViewModel(_library, playlist.Id, Playable(), Play, reminders: Reminders);

    public IReadOnlyList<GuideChannel> GuideChannels() =>
        _selectedPlaylist is { } p ? _library.GuideChannels(p.Id) : [];

    /// <param name="xmltvId">A guide channel, "" for none, null for automatic.</param>
    public async Task SetMappingAsync(ChannelRow row, string? xmltvId)
    {
        if (_selectedPlaylist is not { } playlist) return;
        await Task.Run(() => _library.SetMapping(playlist.Id, row.Key, xmltvId));
        await ShowGuideAsync();
    }

    /// <summary>The playlist that was open last time; set before starting.</summary>
    public long? PreferredPlaylist { get; set; }

    private void ReloadPlaylists(long? select)
    {
        Playlists = _library.Playlists();
        var wanted = select ?? _selectedPlaylist?.Id ?? PreferredPlaylist;
        _selectedPlaylist = Playlists.FirstOrDefault(p => p.Id == wanted) ?? Playlists.FirstOrDefault();
        Notify(nameof(SelectedPlaylist));
        if (Playlists.Count == 0) Message = L.T("Add a playlist to get started.");
    }

    private async Task ShowPlaylistAsync()
    {
        await LoadFiltersAsync();
        await LoadChannelsAsync();
    }

    private async Task LoadFiltersAsync()
    {
        var playlist = _selectedPlaylist;
        IReadOnlyList<ChannelKind> kinds = playlist is null ? [] : await Task.Run(() => _library.Kinds(playlist.Id));
        if (playlist?.Id != _selectedPlaylist?.Id) return;
        var hasSeries = playlist is not null && await Task.Run(() => _library.HasSeries(playlist.Id));
        if (playlist?.Id != _selectedPlaylist?.Id) return;
        HasVod = kinds.Contains(ChannelKind.Vod);
        HasSeries = hasSeries;
        HasRadio = kinds.Contains(ChannelKind.Radio);

        // A playlist with several types opens on Live TV; this happens once, then the user's choice stands.
        var wanted = _section;
        if (playlist is not null && _sectionChosenFor != playlist.Id && kinds.Count > 0)
        {
            _sectionChosenFor = playlist.Id;
            wanted = kinds.Count > 1 && kinds.Contains(ChannelKind.Live) ? Section.Live : Section.All;
        }
        if (wanted == Section.Vod && !HasVod || wanted == Section.Radio && !HasRadio) wanted = Section.All; // its tab is gone
        if (wanted != _section)
        {
            _section = wanted;
            Notify(nameof(Section));
        }
        var (section, part) = (_section, Part);
        var groups = playlist is null ? [] : await Task.Run(() => _library.Groups(playlist.Id, section, part));
        if (playlist?.Id != _selectedPlaylist?.Id || section != _section || part != Part) return;

        var items = new List<FilterItem>
        {
            new(L.T("All channels"), ChannelFilter.All),
            new(L.T("Favourites"), ChannelFilter.Favourites),
            new(L.T("Recently watched"), ChannelFilter.Recent),
            new(L.T("Continue watching"), ChannelFilter.Continue),
            new(L.T("Hidden"), ChannelFilter.Hidden),
        };
        items.AddRange(groups.Where(g => !g.Hidden)
            .Select(g => new FilterItem(g.Name, ChannelFilter.InGroup(g.Name), g.Count.ToString("N0"))));
        var previous = _selectedFilter?.Filter;
        Filters = items;
        _selectedFilter = items.FirstOrDefault(i => i.Filter == previous) ?? items[0];
        Notify(nameof(SelectedFilter));
    }

    private VodPart Part => _section != Section.Vod || !_hasSeries ? VodPart.Any : _seriesView ? VodPart.Series : VodPart.Films;

    private async Task LoadChannelsAsync()
    {
        var version = ++_version;
        var (playlist, filter, search, section) = (_selectedPlaylist, _selectedFilter?.Filter ?? ChannelFilter.All, _search, _section);
        var (part, show, season) = (Part, _show, _season);
        var rows = playlist is null ? [] : await Task.Run(() =>
        {
            if (show is not null)
                return season is { } n ? _library.Episodes(playlist.Id, show, n) : _library.Seasons(playlist.Id, show);
            // Favourites, history and the rest are plain lists of whatever was marked, films and episodes alike.
            var whole = filter.Kind is FilterKind.All or FilterKind.Group;
            var searching = !string.IsNullOrWhiteSpace(search);
            if (part == VodPart.Series && whole && !searching) return _library.Shows(playlist.Id, filter.Group);
            // A search among the films still finds episodes.
            return _library.Channels(playlist.Id, filter, search, section,
                !whole || part == VodPart.Films && searching ? VodPart.Any : part);
        });
        if (version != _version) return; // a newer search or filter has overtaken this one

        var selected = _selectedChannel?.Id;
        Channels = rows;
        SelectedChannel = rows.FirstOrDefault(r => r.Id == selected);
        if (playlist is not null && !_refreshing.ContainsKey(playlist.Id))
            Message = rows.Count switch
            {
                0 when show is not null => L.T("No episodes here."),
                > 0 when rows.All(r => r.IsFolder) => "",
                0 => L.T("No channels here."),
                1 => L.T("1 channel"),
                _ => L.F("{0:N0} channels", rows.Count),
            };
        await ShowGuideAsync();
    }

    /// <summary>Completes when what has been watched so far is written.</summary>
    public Task HistorySaved { get; private set; } = Task.CompletedTask;

    public void Play(ChannelRow row)
    {
        if (row.IsFolder)
        {
            Loading = OpenFolderAsync(row);
            return;
        }
        var playlist = _selectedPlaylist;
        var channel = _library.Get(row.Id);
        if (playlist is null || channel is null) return;
        _playing = row.Id;
        var now = (playlist.Id, row.Key);
        if (_current is { } was && was != now) _lastChannel = was;
        _current = now;
        SelectedChannel = Channels.FirstOrDefault(c => c.Id == row.Id) ?? SelectedChannel;
        _play(channel);
        // One after another, so quick channel changes are recorded in the order they happened.
        HistorySaved = HistorySaved.ContinueWith(_ => _library.AddHistory(playlist.Id, row.Key), TaskScheduler.Default);
    }

    /// <summary>Back to the channel watched before this one, in whichever playlist; asking again returns.</summary>
    public async Task PlayLastChannelAsync()
    {
        if (_lastChannel is not var (playlistId, key) || Playlists.FirstOrDefault(p => p.Id == playlistId) is not { } playlist) return;
        if (_selectedPlaylist?.Id != playlist.Id)
        {
            SelectedPlaylist = playlist;
            await Loading;
        }
        if (await Task.Run(() => _library.Row(playlist.Id, key)) is { } row) Play(row);
    }

    /// <summary>The channel after (+1) or before (-1) the one playing, in the listed order, wrapping round.</summary>
    public void Zap(int direction)
    {
        var playable = Playable();
        if (playable.Count == 0) return;
        var current = IndexOf(_playing) ?? IndexOf(SelectedChannel?.Id);
        var next = current is { } i ? (i + direction + playable.Count) % playable.Count : 0;
        Play(playable[next]);

        int? IndexOf(long? id)
        {
            for (var i = 0; i < playable.Count; i++)
                if (playable[i].Id == id) return i;
            return null;
        }
    }

    // Shows and seasons are not channels: zapping and typed numbers pass over them.
    private IReadOnlyList<ChannelRow> Playable() =>
        Channels.Any(c => c.IsFolder) ? Channels.Where(c => !c.IsFolder).ToList() : Channels;

    /// <summary>A digit of a channel number; the channel is chosen shortly after the last one.</summary>
    /// <returns>The number typed so far.</returns>
    public string TypeDigit(int digit)
    {
        _number = _number.Length >= 6 ? $"{digit}" : _number + digit;
        _numberDelay.Stop();
        _numberDelay.Start();
        return _number;
    }

    /// <summary>Set by the window to show a message on the control bar.</summary>
    public Action<string>? Announce { get; set; }

    /// <summary>The playlist's own number if one matches, otherwise the position in the list.</summary>
    public void PlayNumber()
    {
        _numberDelay.Stop();
        var typed = _number;
        _number = "";
        if (typed.Length == 0) return;
        var playable = Playable();
        var row = playable.FirstOrDefault(c => c.Number == typed)
            ?? (int.TryParse(typed, out var position) && position >= 1 && position <= playable.Count ? playable[position - 1] : null);
        if (row is not null) Play(row);
        else
        {
            Message = L.F("No channel {0}.", typed);
            Announce?.Invoke(Message); // replaces "Channel 98…" on the control bar
        }
    }

    public Task ToggleFavouriteAsync(ChannelRow row) =>
        row.CanMark ? WriteAsync(id => _library.SetFavourite(id, row.Key, !row.Favourite)) : Task.CompletedTask;

    /// <summary>Whether the listed channels are the favourites, which the user can put in order.</summary>
    public bool ShowingFavourites => _selectedFilter?.Filter.Kind == FilterKind.Favourites;

    public async Task MoveFavouriteAsync(ChannelRow row, int by)
    {
        await WriteAsync(id => _library.MoveFavourite(id, row.Key, by));
        SelectedChannel = Channels.FirstOrDefault(c => c.Id == row.Id);
    }

    /// <summary>Takes up list order and guide time after the settings changed.</summary>
    public async Task ApplySettingsAsync(AppSettings settings)
    {
        (_library.SortByName, _library.GuideOffsetHours) = (settings.SortByName, settings.GuideOffsetHours);
        (PosterGrid, PosterImages) = (settings.PosterGrid, settings.ShowLogos);
        await LoadChannelsAsync();
    }

    public Task<string> ExportBackupAsync(AppSettings settings, bool includeAddresses) =>
        Task.Run(() => Backup.Export(_library, settings, includeAddresses));

    /// <summary>Restores a backup, then downloads the playlists it added or changed.</summary>
    /// <returns>What was restored and what could not be, to show the user.</returns>
    public async Task<string> ImportBackupAsync(string json, AppSettings settings)
    {
        int updated = 0, skipped = 0;
        var added = await Task.Run(() => Backup.Import(_library, settings, json, out updated, out skipped));
        await ApplySettingsAsync(settings);
        ReloadPlaylists(added.FirstOrDefault() is var first && first > 0 ? first : null);
        await ShowPlaylistAsync();
        foreach (var id in added) await RefreshAsync(id);
        var summary = L.F("Playlists restored: {0}", added.Count - updated);
        if (updated > 0) summary += Environment.NewLine + L.F("Playlists updated: {0}", updated);
        if (skipped > 0)
            summary += Environment.NewLine + Environment.NewLine + L.F("Not restored: {0}. The backup holds no address for them. Add each playlist with the same name, then restore again.", skipped);
        return summary;
    }

    public Task ToggleHiddenAsync(ChannelRow row) =>
        WriteAsync(id => _library.SetHidden(id, row.Key, !row.Hidden));

    public Task SetGroupHiddenAsync(string group, bool hidden) =>
        WriteAsync(id => _library.SetGroupHidden(id, group, hidden));

    public bool IsGroupHidden(string group) =>
        _selectedPlaylist is { } p && _library.Groups(p.Id).Any(g => g.Name == group && g.Hidden);

    /// <summary>Every category of the playlist, whichever section it is in.</summary>
    public IReadOnlyList<GroupInfo> AllGroups() => _selectedPlaylist is { } p ? _library.Groups(p.Id) : [];

    public Task SetGroupsHiddenAsync(IReadOnlyList<string> groups, bool hidden) =>
        WriteAsync(id => _library.SetGroupsHidden(id, groups, hidden));

    public async Task RenameGroupAsync(string group, string newName)
    {
        var selected = _selectedFilter?.Filter;
        if (selected is { Kind: FilterKind.Group } && selected.Group == group) // stay on it under its new name
            _selectedFilter = new FilterItem(newName.Trim(), ChannelFilter.InGroup(newName.Trim()));
        await WriteAsync(id => _library.RenameGroup(id, group, newName));
    }

    public Task SetGroupsKindAsync(IReadOnlyList<string> groups, ChannelKind kind) =>
        WriteAsync(id =>
        {
            foreach (var group in groups) _library.SetGroupKind(id, group, kind);
        });

    public Task MoveChannelAsync(ChannelRow row, string group) =>
        WriteAsync(id => _library.MoveChannel(id, row.Key, group));

    public Task SetChannelKindAsync(ChannelRow row, ChannelKind kind) =>
        WriteAsync(id => _library.SetChannelKind(id, row.Key, kind));

    public Task ResetChannelAsync(ChannelRow row) => WriteAsync(id => _library.ResetChannel(id, row.Key));

    public Task ResetCategoriesAsync() => WriteAsync(_library.ResetCategories);

    private async Task WriteAsync(Action<long> write)
    {
        if (_selectedPlaylist is not { } playlist) return;
        try
        {
            await Task.Run(() => write(playlist.Id));
            await ShowPlaylistAsync();
        }
        catch (Exception ex)
        {
            Message = L.F("Could not save: {0}", ex.Message);
        }
    }

    /// <param name="epgHours">Null leaves the guide settings as they are.</param>
    public async Task SaveAsync(long? id, string name, string source, int refreshHours, string? epgAddress = null, int? epgHours = null,
        bool setDrm = false, Playback.DrmSettings? drm = null)
    {
        var sourceChanged = true;
        if (id is { } existing)
        {
            sourceChanged = Playlists.FirstOrDefault(p => p.Id == existing)?.Source != source;
            await Task.Run(() => _library.UpdatePlaylist(existing, name, source, refreshHours));
        }
        var added = id is null;
        if (added) id = await Task.Run(() => _library.AddPlaylist(name, source, refreshHours));
        if (epgHours is { } hours) await Task.Run(() => _library.SetGuideSettings(id!.Value, epgAddress, hours));
        if (setDrm) await Task.Run(() => _library.SetDrm(id!.Value, drm));

        ReloadPlaylists(id);
        await ShowPlaylistAsync();
        _refused = null;
        if (sourceChanged) await RefreshAsync(id!.Value);
        else await UpdateGuideIfDueAsync(id!.Value);
        // A new login the provider rejects is not kept: every start would open on an empty, broken playlist.
        if (added && _refused is { } refused)
        {
            await Task.Run(() => _library.RemovePlaylist(id!.Value));
            _selectedPlaylist = null;
            ReloadPlaylists(null);
            await ShowPlaylistAsync();
            Message = refused;
            Announce?.Invoke(refused);
        }
    }

    private string? _refused;

    public Playback.DrmSettings? Drm(long playlistId) => _library.Drm(playlistId);

    /// <summary>A playlist file the user opened: select and reload it if known, otherwise add it.</summary>
    public async Task OpenPlaylistFileAsync(string path)
    {
        var existing = Playlists.FirstOrDefault(p => p.Source.Equals(path, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            await SaveAsync(null, System.IO.Path.GetFileNameWithoutExtension(path), path, 0);
            return;
        }
        ReloadPlaylists(existing.Id);
        await RefreshAsync(existing.Id);
    }

    public async Task RemoveAsync(Playlist playlist)
    {
        if (_refreshing.TryGetValue(playlist.Id, out var running)) running.Cancel();
        await Task.Run(() => _library.RemovePlaylist(playlist.Id));
        _selectedPlaylist = null;
        _selectedFilter = null;
        _sectionChosenFor = null;
        LeaveShow();
        Reminders.Reload(); // its reminders went with it
        ReloadPlaylists(null);
        await ShowPlaylistAsync();
    }

    public async Task RefreshAsync(long id)
    {
        if (_refreshing.ContainsKey(id) || Playlists.FirstOrDefault(p => p.Id == id) is not { } playlist) return;
        using var cancel = new CancellationTokenSource();
        _refreshing[id] = cancel;
        Message = L.F("Loading {0}…", playlist.Name);
        string? outcome = null;
        try
        {
            var result = await _service.RefreshAsync(id, cancel.Token);
            Log.Info($"playlist {id}: {result.Channels} channels, {result.Rejected} rejected");
            if (result.Rejected > 0) outcome = L.F("{0:N0} channels, {1:N0} unsafe addresses skipped", result.Channels, result.Rejected);
            if (result.FailedShows.Count > 0)
            {
                outcome = L.F("Could not update the episodes of: {0}", string.Join(", ", result.FailedShows));
                Log.Warn($"playlist {id}: {result.FailedShows.Count} shows failed");
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) // the UI boundary: whatever went wrong is shown, and the old channels stay
        {
            if (ex is Playlists.LoginRefusedException) _refused = ex.Message;
            outcome = $"{playlist.Name}: {ex.Message}";
            Log.Warn($"playlist {id} failed: {ex.Message}");
        }
        finally
        {
            _refreshing.Remove(id);
        }

        ReloadPlaylists(null);
        Reminders.Reload(); // channel names may have changed
        if (id == _selectedPlaylist?.Id) LeaveShow(); // the episodes being listed may have gone
        await ShowPlaylistAsync();
        if (outcome is not null) Message = outcome;
        await UpdateGuideIfDueAsync(id);
    }

    private Task UpdateGuideIfDueAsync(long id)
    {
        // Hours 0 means "only when asked". A guide that was never fetched, or whose address changed, is due.
        var due = Playlists.FirstOrDefault(p => p.Id == id) is { EpgHours: > 0 } p &&
            (p.EpgUpdated is null || DateTimeOffset.UtcNow - p.EpgUpdated >= TimeSpan.FromHours(p.EpgHours));
        return due ? UpdateGuideAsync(id, force: false) : Task.CompletedTask;
    }

    private void RefreshDue()
    {
        foreach (var p in Playlists)
            if (p.RefreshHours > 0 && (p.Refreshed is null || DateTimeOffset.UtcNow - p.Refreshed >= TimeSpan.FromHours(p.RefreshHours)))
                _ = RefreshAsync(p.Id);
            else
                _ = UpdateGuideIfDueAsync(p.Id);
    }

    private bool Change<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Notify(name);
        return true;
    }

    private void Notify(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
