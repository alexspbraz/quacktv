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

    private int _added;

    /// <summary>Deletes unfinished downloads and then the oldest logos until the folder fits.</summary>
    public void Trim(long maxBytes = 200L * 1024 * 1024)
    {
        try
        {
            if (!Directory.Exists(directory)) return;
            var files = new DirectoryInfo(directory).GetFiles().OrderByDescending(f => f.LastWriteTimeUtc).ToArray();
            long kept = 0;
            foreach (var file in files)
            {
                // A fresh .part may belong to a second running copy.
                var delete = file.Extension == ".part"
                    ? DateTime.UtcNow - file.LastWriteTimeUtc > TimeSpan.FromMinutes(10)
                    : (kept += file.Length) > maxBytes;
                if (delete) file.Delete();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // in use right now; the next start tries again
        }
    }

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
            if (Interlocked.Increment(ref _added) % 500 == 0) Trim();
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
