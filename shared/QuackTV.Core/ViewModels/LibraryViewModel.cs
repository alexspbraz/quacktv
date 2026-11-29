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

    public LibraryViewModel(Library library, PlaylistService service, EpgService epg, Action<ChannelEntry> play)
    {
        (_library, _service, _epg, _play) = (library, service, epg, play);
        _clock.Tick += async () => await ShowGuideAsync();
        _numberDelay.Tick += () => PlayNumber();
        _searchDelay.Tick += async () =>
        {
            _searchDelay.Stop();
            await LoadChannelsAsync();
        };
        _autoRefresh.Tick += () => RefreshDue();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<Playlist> Playlists { get => _playlists; private set => Change(ref _playlists, value); }
    public IReadOnlyList<FilterItem> Filters { get => _filters; private set => Change(ref _filters, value); }
    public IReadOnlyList<ChannelRow> Channels { get => _channels; private set => Change(ref _channels, value); }
    public string Message { get => _message; private set => Change(ref _message, value); }
    /// <summary>Current and following programmes of the selected channel.</summary>
    public IReadOnlyList<Airing> Upcoming { get => _upcoming; private set => Change(ref _upcoming, value); }
    public Airing? SelectedProgramme { get => _selectedProgramme; set => Change(ref _selectedProgramme, value); }

    /// <summary>The VOD and Radio tabs exist only while there is something to show in them.</summary>
    public bool HasVod { get => _hasVod; private set => Change(ref _hasVod, value); }
    public bool HasRadio { get => _hasRadio; private set => Change(ref _hasRadio, value); }

    /// <summary>Live TV, VOD, radio or everything. Filters the groups and the channel list.</summary>
    public Section Section
    {
        get => _section;
        set
        {
            if (Change(ref _section, value)) _ = ShowPlaylistAsync();
        }
    }

    public ChannelRow? SelectedChannel
    {
        get => _selectedChannel;
        set
        {
            if (Change(ref _selectedChannel, value)) _ = ShowUpcomingAsync();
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
            _ = ShowPlaylistAsync();
        }
    }

    public FilterItem? SelectedFilter
    {
        get => _selectedFilter;
        set
        {
            if (value is null || value.Filter == _selectedFilter?.Filter) return;
            Change(ref _selectedFilter, value);
            _ = LoadChannelsAsync();
        }
    }

    public string Search
    {
        get => _search;
        set
        {
            if (!Change(ref _search, value)) return;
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
        SelectedProgramme = Upcoming.FirstOrDefault(p => p.Start == keep) ?? Upcoming.FirstOrDefault();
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
        : new TimelineViewModel(_library, playlist.Id, Channels, Play);

    public IReadOnlyList<GuideChannel> GuideChannels() =>
        _selectedPlaylist is { } p ? _library.GuideChannels(p.Id) : [];

    /// <param name="xmltvId">A guide channel, "" for none, null for automatic.</param>
    public async Task SetMappingAsync(ChannelRow row, string? xmltvId)
    {
        if (_selectedPlaylist is not { } playlist) return;
        await Task.Run(() => _library.SetMapping(playlist.Id, row.Key, xmltvId));
        await ShowGuideAsync();
    }

    private void ReloadPlaylists(long? select)
    {
        Playlists = _library.Playlists();
        var wanted = select ?? _selectedPlaylist?.Id;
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
        HasVod = kinds.Contains(ChannelKind.Vod);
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
        var section = _section;
        var groups = playlist is null ? [] : await Task.Run(() => _library.Groups(playlist.Id, section));
        if (playlist?.Id != _selectedPlaylist?.Id || section != _section) return;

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

    private async Task LoadChannelsAsync()
    {
        var version = ++_version;
        var (playlist, filter, search, section) = (_selectedPlaylist, _selectedFilter?.Filter ?? ChannelFilter.All, _search, _section);
        var rows = playlist is null ? [] : await Task.Run(() => _library.Channels(playlist.Id, filter, search, section));
        if (version != _version) return; // a newer search or filter has overtaken this one

        var selected = _selectedChannel?.Id;
        Channels = rows;
        SelectedChannel = rows.FirstOrDefault(r => r.Id == selected);
        if (playlist is not null && !_refreshing.ContainsKey(playlist.Id))
            Message = rows.Count switch
            {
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
        var playlist = _selectedPlaylist;
        var channel = _library.Get(row.Id);
        if (playlist is null || channel is null) return;
        _playing = row.Id;
        SelectedChannel = Channels.FirstOrDefault(c => c.Id == row.Id) ?? SelectedChannel;
        _play(channel);
        // One after another, so quick channel changes are recorded in the order they happened.
        HistorySaved = HistorySaved.ContinueWith(_ => _library.AddHistory(playlist.Id, row.Key), TaskScheduler.Default);
    }

    /// <summary>The channel after (+1) or before (-1) the one playing, in the listed order, wrapping round.</summary>
    public void Zap(int direction)
    {
        if (Channels.Count == 0) return;
        var current = IndexOf(_playing) ?? IndexOf(SelectedChannel?.Id);
        var next = current is { } i ? (i + direction + Channels.Count) % Channels.Count : 0;
        Play(Channels[next]);
    }

    private int? IndexOf(long? id)
    {
        for (var i = 0; i < Channels.Count; i++)
            if (Channels[i].Id == id) return i;
        return null;
    }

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
        var row = Channels.FirstOrDefault(c => c.Number == typed)
            ?? (int.TryParse(typed, out var position) && position >= 1 && position <= Channels.Count ? Channels[position - 1] : null);
        if (row is not null) Play(row);
        else
        {
            Message = L.F("No channel {0}.", typed);
            Announce?.Invoke(Message); // replaces "Channel 98…" on the control bar
        }
    }

    public Task ToggleFavouriteAsync(ChannelRow row) =>
        WriteAsync(id => _library.SetFavourite(id, row.Key, !row.Favourite));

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
        await LoadChannelsAsync();
    }

    public Task<string> ExportBackupAsync(AppSettings settings, bool includeAddresses) =>
        Task.Run(() => Backup.Export(_library, settings, includeAddresses));

    /// <summary>Adds the playlists of a backup, then downloads them.</summary>
    /// <returns>How many playlists were added.</returns>
    public async Task<int> ImportBackupAsync(string json, AppSettings settings)
    {
        var added = await Task.Run(() => Backup.Import(_library, settings, json));
        await ApplySettingsAsync(settings);
        ReloadPlaylists(added.FirstOrDefault() is var first && first > 0 ? first : null);
        await ShowPlaylistAsync();
        foreach (var id in added) await RefreshAsync(id);
        return added.Count;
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
    public async Task SaveAsync(long? id, string name, string source, int refreshHours, string? epgAddress = null, int? epgHours = null)
    {
        var sourceChanged = true;
        if (id is { } existing)
        {
            sourceChanged = Playlists.FirstOrDefault(p => p.Id == existing)?.Source != source;
            await Task.Run(() => _library.UpdatePlaylist(existing, name, source, refreshHours));
        }
        else id = await Task.Run(() => _library.AddPlaylist(name, source, refreshHours));
        if (epgHours is { } hours) await Task.Run(() => _library.SetGuideSettings(id.Value, epgAddress, hours));

        ReloadPlaylists(id);
        await ShowPlaylistAsync();
        if (sourceChanged) await RefreshAsync(id.Value);
        else await UpdateGuideIfDueAsync(id.Value);
    }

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
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) // the UI boundary: whatever went wrong is shown, and the old channels stay
        {
            outcome = $"{playlist.Name}: {ex.Message}";
            Log.Warn($"playlist {id} failed: {ex.Message}");
        }
        finally
        {
            _refreshing.Remove(id);
        }

        ReloadPlaylists(null);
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
