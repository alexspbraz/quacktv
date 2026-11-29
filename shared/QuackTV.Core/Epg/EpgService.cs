using QuackTV.Core.Localization;
using QuackTV.Core.Net;
using QuackTV.Core.Storage;

namespace QuackTV.Core.Epg;

public sealed record EpgResult(bool NotModified, int Programmes, int Matched);

/// <summary>Fetches a playlist's guide and stores the part around today.</summary>
public sealed class EpgService(Library library, HttpClient http, string tempDirectory)
{
    private const long MaxDownload = 1L * 1024 * 1024 * 1024;
    private static readonly TimeSpan KeepPast = TimeSpan.FromDays(1), KeepFuture = TimeSpan.FromDays(7);

    /// <summary>The address the user entered, else the first usable one the playlist advertises.</summary>
    public static string? Source(Playlist playlist) =>
        !string.IsNullOrWhiteSpace(playlist.EpgOverride) ? playlist.EpgOverride
        : playlist.EpgUrl?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            // Only web addresses from a playlist: a file or share path there would be the playlist reading this PC.
            .FirstOrDefault(a => Downloader.IsRemote(a) && !a.Split('?')[0].EndsWith(".xz", StringComparison.OrdinalIgnoreCase));

    /// <param name="force">Download even if the server says nothing changed.</param>
    public async Task<EpgResult> RefreshAsync(long playlistId, bool force = false, CancellationToken cancel = default)
    {
        var playlist = library.Playlists().FirstOrDefault(p => p.Id == playlistId)
            ?? throw new InvalidOperationException(L.T("That playlist no longer exists."));
        var source = Source(playlist) ?? throw new InvalidOperationException(L.T("This playlist has no guide address."));

        if (!Downloader.IsRemote(source))
        {
            if (!Path.IsPathFullyQualified(source) || !File.Exists(source)) throw new FileNotFoundException(L.T("The guide file was not found."));
            return await Task.Run(() => Import(playlistId, source, null, null, cancel), cancel);
        }

        var temp = Path.Combine(tempDirectory, $"{Guid.NewGuid():N}.download");
        try
        {
            var (etag, modified) = force ? (null, null) : library.EpgValidators(playlistId);
            var download = await Downloader.ToFileAsync(http, source, temp, MaxDownload, etag, modified, cancel).ConfigureAwait(false);
            if (download.NotModified)
            {
                library.TouchGuide(playlistId);
                return new EpgResult(true, 0, 0);
            }
            return await Task.Run(() => Import(playlistId, temp, download.ETag, download.LastModified, cancel), cancel);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private EpgResult Import(long playlistId, string file, string? etag, DateTimeOffset? modified, CancellationToken cancel)
    {
        using var stream = File.OpenRead(file);
        var now = DateTimeOffset.UtcNow;
        var programmes = library.ReplaceGuide(playlistId, XmltvReader.Read(stream), now - KeepPast, now + KeepFuture, etag, modified, cancel);
        return new EpgResult(false, programmes, library.Rematch(playlistId));
    }
}
