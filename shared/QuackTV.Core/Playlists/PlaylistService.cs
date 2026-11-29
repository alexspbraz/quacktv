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

    private ImportResult Import(long playlistId, string file, UrlSource source, Uri baseAddress, CancellationToken cancel)
    {
        using var stream = File.OpenRead(file);
        var parser = new M3uParser(source, baseAddress);
        var count = library.ReplaceChannels(playlistId, parser.Parse(stream), () => parser.EpgUrl, cancel);
        library.Rematch(playlistId); // new channels may already be covered by the stored guide
        return new ImportResult(count, parser.Rejected);
    }
}
