using QuackTV.Core.Localization;
using QuackTV.Core.Net;
using QuackTV.Core.Storage;

namespace QuackTV.Core.Playlists;

public sealed record ImportResult(int Channels, int Rejected);

/// <summary>Fetches a playlist and stores its channels. Error messages never contain the address.</summary>
public sealed class PlaylistService(Library library, HttpClient http, string tempDirectory)
{
    private const long MaxBytes = 500L * 1024 * 1024;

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
        async Task<string> Fetch(string? action)
        {
            var file = files[action ?? ""] = Path.Combine(tempDirectory, $"{Guid.NewGuid():N}.download");
            await Downloader.ToFileAsync(http, account.Call(action), file, MaxBytes, cancel: cancel).ConfigureAwait(false);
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

            return await Task.Run(() =>
            {
                var channels = XtreamReader.Live(account, XtreamReader.Categories(liveGroups), live)
                    .Concat(XtreamReader.Films(account, XtreamReader.Categories(filmGroups), films));
                var count = library.ReplaceChannels(playlistId, channels, () => account.Guide, cancel);
                library.Rematch(playlistId);
                return new ImportResult(count, 0);
            }, cancel).ConfigureAwait(false);
        }
        finally
        {
            foreach (var file in files.Values)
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
