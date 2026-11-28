using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using QuackTV.Core.Playlists;
using QuackTV.Core.Storage;

namespace QuackTV.App.ViewModels;

public sealed record FilterItem(string Label, ChannelFilter Filter, string Count = "", bool HiddenGroup = false);

/// <summary>Playlists, the filter sidebar and the channel list. Database work runs off the UI thread.</summary>
public sealed class LibraryViewModel : INotifyPropertyChanged
{
    private readonly Library _library;
    private readonly PlaylistService _service;
    private readonly Action<ChannelEntry> _play;
    private readonly Dictionary<long, CancellationTokenSource> _refreshing = [];
    private readonly DispatcherTimer _searchDelay = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly DispatcherTimer _autoRefresh = new() { Interval = TimeSpan.FromMinutes(15) };
    private int _version;
    private IReadOnlyList<Playlist> _playlists = [];
    private IReadOnlyList<FilterItem> _filters = [];
    private IReadOnlyList<ChannelRow> _channels = [];
    private Playlist? _selectedPlaylist;
    private FilterItem? _selectedFilter;
    private ChannelRow? _selectedChannel;
    private string _search = "", _message = "";

    public LibraryViewModel(Library library, PlaylistService service, Action<ChannelEntry> play)
    {
        (_library, _service, _play) = (library, service, play);
        _searchDelay.Tick += async (_, _) =>
        {
            _searchDelay.Stop();
            await LoadChannelsAsync();
        };
        _autoRefresh.Tick += (_, _) => RefreshDue();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<Playlist> Playlists { get => _playlists; private set => Change(ref _playlists, value); }
    public IReadOnlyList<FilterItem> Filters { get => _filters; private set => Change(ref _filters, value); }
    public IReadOnlyList<ChannelRow> Channels { get => _channels; private set => Change(ref _channels, value); }
    public string Message { get => _message; private set => Change(ref _message, value); }
    public ChannelRow? SelectedChannel { get => _selectedChannel; set => Change(ref _selectedChannel, value); }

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

    public async Task StartAsync()
    {
        ReloadPlaylists(null);
        await ShowPlaylistAsync();
        var last = _selectedPlaylist is { } p
            ? await Task.Run(() => _library.Channels(p.Id, ChannelFilter.Recent, null).FirstOrDefault())
            : null;
        if (last is not null) SelectedChannel = Channels.FirstOrDefault(c => c.Id == last.Id);
        _autoRefresh.Start();
        RefreshDue();
    }

    private void ReloadPlaylists(long? select)
    {
        Playlists = _library.Playlists();
        var wanted = select ?? _selectedPlaylist?.Id;
        _selectedPlaylist = Playlists.FirstOrDefault(p => p.Id == wanted) ?? Playlists.FirstOrDefault();
        Notify(nameof(SelectedPlaylist));
        if (Playlists.Count == 0) Message = "Add a playlist to get started.";
    }

    private async Task ShowPlaylistAsync()
    {
        await LoadFiltersAsync();
        await LoadChannelsAsync();
    }

    private async Task LoadFiltersAsync()
    {
        var playlist = _selectedPlaylist;
        var groups = playlist is null ? [] : await Task.Run(() => _library.Groups(playlist.Id));
        if (playlist?.Id != _selectedPlaylist?.Id) return;

        var items = new List<FilterItem>
        {
            new("All channels", ChannelFilter.All),
            new("Favourites", ChannelFilter.Favourites),
            new("Recently watched", ChannelFilter.Recent),
            new("Hidden", ChannelFilter.Hidden),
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
        var (playlist, filter, search) = (_selectedPlaylist, _selectedFilter?.Filter ?? ChannelFilter.All, _search);
        var rows = playlist is null ? [] : await Task.Run(() => _library.Channels(playlist.Id, filter, search));
        if (version != _version) return; // a newer search or filter has overtaken this one

        var selected = _selectedChannel?.Id;
        Channels = rows;
        SelectedChannel = rows.FirstOrDefault(r => r.Id == selected);
        if (playlist is not null && !_refreshing.ContainsKey(playlist.Id))
            Message = rows.Count switch
            {
                0 => "No channels here.",
                1 => "1 channel",
                _ => $"{rows.Count:N0} channels",
            };
    }

    public void Play(ChannelRow row)
    {
        var playlist = _selectedPlaylist;
        var channel = _library.Get(row.Id);
        if (playlist is null || channel is null) return;
        _play(channel);
        _ = Task.Run(() => _library.AddHistory(playlist.Id, row.Key));
    }

    public Task ToggleFavouriteAsync(ChannelRow row) =>
        WriteAsync(id => _library.SetFavourite(id, row.Key, !row.Favourite));

    public Task ToggleHiddenAsync(ChannelRow row) =>
        WriteAsync(id => _library.SetHidden(id, row.Key, !row.Hidden));

    public Task SetGroupHiddenAsync(string group, bool hidden) =>
        WriteAsync(id => _library.SetGroupHidden(id, group, hidden));

    public bool IsGroupHidden(string group) =>
        _selectedPlaylist is { } p && _library.Groups(p.Id).Any(g => g.Name == group && g.Hidden);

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
            Message = $"Could not save: {ex.Message}";
        }
    }

    public async Task SaveAsync(long? id, string name, string source, int refreshHours)
    {
        var sourceChanged = true;
        if (id is { } existing)
        {
            sourceChanged = Playlists.FirstOrDefault(p => p.Id == existing)?.Source != source;
            await Task.Run(() => _library.UpdatePlaylist(existing, name, source, refreshHours));
        }
        else id = await Task.Run(() => _library.AddPlaylist(name, source, refreshHours));

        ReloadPlaylists(id);
        await ShowPlaylistAsync();
        if (sourceChanged) await RefreshAsync(id.Value);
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
        ReloadPlaylists(null);
        await ShowPlaylistAsync();
    }

    public async Task RefreshAsync(long id)
    {
        if (_refreshing.ContainsKey(id) || Playlists.FirstOrDefault(p => p.Id == id) is not { } playlist) return;
        using var cancel = new CancellationTokenSource();
        _refreshing[id] = cancel;
        Message = $"Loading {playlist.Name}…";
        string? outcome = null;
        try
        {
            var result = await _service.RefreshAsync(id, cancel.Token);
            if (result.Rejected > 0) outcome = $"{result.Channels:N0} channels, {result.Rejected:N0} unsafe addresses skipped";
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) // the UI boundary: whatever went wrong is shown, and the old channels stay
        {
            outcome = $"{playlist.Name}: {ex.Message}";
        }
        finally
        {
            _refreshing.Remove(id);
        }

        ReloadPlaylists(null);
        await ShowPlaylistAsync();
        if (outcome is not null) Message = outcome;
    }

    private void RefreshDue()
    {
        foreach (var p in Playlists)
            if (p.RefreshHours > 0 && (p.Refreshed is null || DateTimeOffset.UtcNow - p.Refreshed >= TimeSpan.FromHours(p.RefreshHours)))
                _ = RefreshAsync(p.Id);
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
