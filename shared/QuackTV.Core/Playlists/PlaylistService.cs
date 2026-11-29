using QuackTV.Core.Localization;
using QuackTV.Core.Net;
using QuackTV.Core.Storage;

namespace QuackTV.Core.Playlists;

public sealed record ImportResult(int Channels, int Rejected)
{
    /// <summary>Xtream shows whose episodes could not be fetched again; the stored ones stay.</summary>
    public IReadOnlyList<string> FailedShows { get; init; } = [];
}

/// <summary>Fetches a playlist and stores its channels. Error messages never contain the address.</summary>
public sealed class PlaylistService(Library library, HttpClient http, string tempDirectory)
{
    private const long MaxBytes = 500L * 1024 * 1024;
    private const long MaxShowBytes = 32L * 1024 * 1024; // one show's answer is read whole

    public static HttpClient CreateHttpClient() => Downloader.CreateHttpClient();

    public static bool IsRemote(string source) => Downloader.IsRemote(source);

    /// <summary>A local .m3u/.m3u8 that lists channels, as opposed to a saved HLS stream.</summary>
    public static bool IsPlaylistFile(string path)
    {
        var extension = Path.GetExtension(path);
        if (!extension.Equals(".m3u", StringComparison.OrdinalIgnoreCase) && !extension.Equals(".m3u8", StringComparison.OrdinalIgnoreCase))
            return false;
        if (!Path.IsPathFullyQualified(path) || !File.Exists(path)) return false;
        return !File.ReadLines(path).Take(50).Any(l => l.StartsWith("#EXT-X-", StringComparison.Ordinal));
    }

    public async Task<ImportResult> RefreshAsync(long playlistId, CancellationToken cancel = default)
    {
        var playlist = library.Playlists().FirstOrDefault(p => p.Id == playlistId)
            ?? throw new InvalidOperationException(L.T("That playlist no longer exists."));

        if (!IsRemote(playlist.Source))
        {
            if (!Path.IsPathFullyQualified(playlist.Source) || !File.Exists(playlist.Source))
                throw new FileNotFoundException(L.T("The playlist file was not found."));
            return await Task.Run(() => Import(playlistId, playlist.Source, UrlSource.LocalPlaylist, new Uri(playlist.Source), cancel), cancel);
        }

        // Downloaded in full first so the database is write-locked only while parsing, not while the network is slow.
        if (XtreamAccount.Parse(playlist.Source) is { } account) return await RefreshXtream(playlistId, account, cancel).ConfigureAwait(false);

        var temp = Path.Combine(tempDirectory, $"{Guid.NewGuid():N}.download");
        try
        {
            var download = await Downloader.ToFileAsync(http, playlist.Source, temp, MaxBytes, cancel: cancel).ConfigureAwait(false);
            return await Task.Run(() => Import(playlistId, temp, UrlSource.RemotePlaylist, download.FinalAddress, cancel), cancel);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private async Task<ImportResult> RefreshXtream(long playlistId, XtreamAccount account, CancellationToken cancel)
    {
        // Everything is downloaded before anything is written, like a playlist.
        var files = new Dictionary<string, string>();
        async Task<string> Fetch(string? action, long limit = MaxBytes)
        {
            var file = files[action ?? ""] = Path.Combine(tempDirectory, $"{Guid.NewGuid():N}.download");
            await Downloader.ToFileAsync(http, account.Call(action), file, limit, cancel: cancel).ConfigureAwait(false);
            return file;
        }
        try
        {
            using (var login = File.OpenRead(await Fetch(null).ConfigureAwait(false)))
            {
                if (login.Length > 1024 * 1024) throw XtreamReader.Unreadable();
                XtreamReader.CheckLogin(login, DateTimeOffset.UtcNow);
            }
            var liveGroups = await Fetch("get_live_categories").ConfigureAwait(false);
            var live = await Fetch("get_live_streams").ConfigureAwait(false);
            var filmGroups = await Fetch("get_vod_categories").ConfigureAwait(false);
            var films = await Fetch("get_vod_streams").ConfigureAwait(false);
            var showGroups = await Fetch("get_series_categories").ConfigureAwait(false);
            var shows = await Fetch("get_series").ConfigureAwait(false);

            // Episodes the user cares about are fetched again now; the others when their show is opened.
            var categories = XtreamReader.Categories(showGroups);
            var inUse = library.ShowsInUse(playlistId).ToHashSet();
            var wanted = inUse.Count == 0 ? []
                : XtreamReader.Shows(account, categories, shows).Where(s => inUse.Contains(s.SeriesId!)).DistinctBy(s => s.SeriesId).ToList();
            var episodes = new List<ChannelEntry>();
            var failed = new List<ChannelEntry>();
            foreach (var show in wanted)
            {
                try
                {
                    var file = await Fetch($"get_series_info&series_id={show.SeriesId}", MaxShowBytes).ConfigureAwait(false);
                    using var answer = File.OpenRead(file);
                    episodes.AddRange(XtreamReader.Episodes(account, show.SeriesId!, show.Name, show.Group ?? "", show.Logo, answer));
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException
                    || ex is OperationCanceledException && !cancel.IsCancellationRequested) // a time-out
                {
                    failed.Add(show);
                }
            }

            return await Task.Run(() =>
            {
                var channels = XtreamReader.Live(account, XtreamReader.Categories(liveGroups), live)
                    .Concat(XtreamReader.Films(account, XtreamReader.Categories(filmGroups), films))
                    .Concat(XtreamReader.Shows(account, categories, shows))
                    .Concat(episodes);
                var count = library.ReplaceChannels(playlistId, channels, () => account.Guide, cancel, failed.Select(s => s.SeriesId!).ToList());
                library.Rematch(playlistId);
                return new ImportResult(count, 0) { FailedShows = failed.Select(s => s.Name).ToList() };
            }, cancel).ConfigureAwait(false);
        }
        finally
        {
            foreach (var file in files.Values)
                if (File.Exists(file)) File.Delete(file);
        }
    }

    /// <summary>Fetches and stores one Xtream show's episodes.</summary>
    public async Task LoadEpisodesAsync(long playlistId, string showId, CancellationToken cancel = default)
    {
        var playlist = library.Playlists().FirstOrDefault(p => p.Id == playlistId);
        if (playlist is null || XtreamAccount.Parse(playlist.Source) is not { } account
            || library.XtreamShow(playlistId, showId) is not { } show) return;
        var file = Path.Combine(tempDirectory, $"{Guid.NewGuid():N}.download");
        try
        {
            await Downloader.ToFileAsync(http, account.Call($"get_series_info&series_id={showId}"), file, MaxShowBytes, cancel: cancel).ConfigureAwait(false);
            await Task.Run(() =>
            {
                using var answer = File.OpenRead(file);
                library.StoreEpisodes(playlistId, showId, XtreamReader.Episodes(account, showId, show.Name, show.Group, show.Logo, answer));
            }, cancel).ConfigureAwait(false);
        }
        finally
        {
            if (File.Exists(file)) File.Delete(file);
        }
    }

    private ImportResult Import(long playlistId, string file, UrlSource source, Uri baseAddress, CancellationToken cancel)
    {
        using var stream = File.OpenRead(file);
        var parser = new M3uParser(source, baseAddress);
        var count = library.ReplaceChannels(playlistId, parser.Parse(stream), () => parser.EpgUrl, cancel);
        library.Rematch(playlistId); // new channels may already be covered by the stored guide
        return new ImportResult(count, parser.Rejected);
    }
}
