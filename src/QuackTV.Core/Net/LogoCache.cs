using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace QuackTV.Core.Net;

/// <summary>Channel logos on disk. Logo addresses come from playlists, so only web addresses are fetched.</summary>
public sealed class LogoCache(HttpClient http, string directory)
{
    private const long MaxBytes = 2 * 1024 * 1024;
    private readonly SemaphoreSlim _slots = new(4);
    private readonly ConcurrentDictionary<string, bool> _failed = new(); // not retried until the next start

    /// <returns>The path of the cached file, or null when there is no usable logo.</returns>
    public async Task<string?> GetAsync(string url)
    {
        if (!Downloader.IsRemote(url) || _failed.ContainsKey(url)) return null;
        var path = Path.Combine(directory, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)), 0, 16));
        if (File.Exists(path)) return path;

        await _slots.WaitAsync().ConfigureAwait(false);
        var part = $"{path}.{Guid.NewGuid():N}.part";
        try
        {
            if (File.Exists(path)) return path;
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await Downloader.ToFileAsync(http, url, part, MaxBytes, cancel: limit.Token).ConfigureAwait(false);
            File.Move(part, path, overwrite: true);
            return path;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException
            or UnauthorizedAccessException or NotSupportedException or InvalidOperationException)
        {
            _failed[url] = true;
            return null;
        }
        finally
        {
            if (File.Exists(part)) File.Delete(part);
            _slots.Release();
        }
    }
}
