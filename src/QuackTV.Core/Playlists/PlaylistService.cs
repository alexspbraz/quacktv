using System.Net;
using QuackTV.Core.Storage;

namespace QuackTV.Core.Playlists;

public sealed record ImportResult(int Channels, int Rejected);

/// <summary>Fetches a playlist and stores its channels. Error messages never contain the address.</summary>
public sealed class PlaylistService(Library library, HttpClient http, string tempDirectory)
{
    private const long MaxBytes = 500L * 1024 * 1024;
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(5);

    public static HttpClient CreateHttpClient()
    {
        var client = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(30), // until the response headers; the body has its own limit
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("QuackTV/0.1");
        return client;
    }

    public static bool IsRemote(string source) =>
        source.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
        source.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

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
            ?? throw new InvalidOperationException("That playlist no longer exists.");

        if (!IsRemote(playlist.Source))
        {
            if (!Path.IsPathFullyQualified(playlist.Source) || !File.Exists(playlist.Source))
                throw new FileNotFoundException("The playlist file was not found.");
            return await Task.Run(() => Import(playlistId, playlist.Source, UrlSource.LocalPlaylist, new Uri(playlist.Source), cancel), cancel);
        }

        if (!Uri.TryCreate(playlist.Source, UriKind.Absolute, out var address))
            throw new InvalidDataException("The playlist address is not valid.");

        // Downloaded in full first so the database is write-locked only while parsing, not while the network is slow.
        Directory.CreateDirectory(tempDirectory);
        var temp = Path.Combine(tempDirectory, $"{Guid.NewGuid():N}.download");
        try
        {
            var final = await DownloadAsync(address, temp, cancel).ConfigureAwait(false);
            return await Task.Run(() => Import(playlistId, temp, UrlSource.RemotePlaylist, final, cancel), cancel);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    private ImportResult Import(long playlistId, string file, UrlSource source, Uri baseAddress, CancellationToken cancel)
    {
        using var stream = File.OpenRead(file);
        var parser = new M3uParser(source, baseAddress);
        var count = library.ReplaceChannels(playlistId, parser.Parse(stream), () => parser.EpgUrl, cancel);
        return new ImportResult(count, parser.Rejected);
    }

    /// <returns>The address after redirects, which relative entries are resolved against.</returns>
    private async Task<Uri> DownloadAsync(Uri address, string file, CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(DownloadTimeout);
        try
        {
            using var response = await http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new IOException($"The server answered {(int)response.StatusCode} {response.ReasonPhrase}.");

            await using var body = await response.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
            await using var output = File.Create(file);
            var buffer = new byte[81920];
            long total = 0;
            int read;
            while ((read = await body.ReadAsync(buffer, limit.Token).ConfigureAwait(false)) > 0)
            {
                if ((total += read) > MaxBytes) throw new InvalidDataException("The playlist is larger than 500 MB.");
                await output.WriteAsync(buffer.AsMemory(0, read), limit.Token).ConfigureAwait(false);
            }
            return response.RequestMessage?.RequestUri ?? address;
        }
        catch (HttpRequestException ex)
        {
            throw new IOException($"Could not reach the server ({ex.HttpRequestError}).");
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new IOException("The server took too long to respond.");
        }
    }
}
