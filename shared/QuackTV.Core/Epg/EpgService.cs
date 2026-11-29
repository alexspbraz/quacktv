using System.Security.Cryptography;
using System.Text;
using QuackTV.Core.Localization;
using QuackTV.Core.Net;
using QuackTV.Core.Storage;

namespace QuackTV.Core.Epg;

/// <param name="Position">Which guide of the list, from 1. Never the address, which may hold a password.</param>
public sealed record GuideFailure(int Position, string Message);

public sealed record EpgResult(bool NotModified, int Programmes, int Matched, IReadOnlyList<GuideFailure> Failures);

/// <summary>Fetches a playlist's guides and stores the part around today.</summary>
public sealed class EpgService(Library library, HttpClient http, string tempDirectory)
{
    private const long MaxDownload = 1L * 1024 * 1024 * 1024;
    private static readonly TimeSpan KeepPast = TimeSpan.FromDays(1), KeepFuture = TimeSpan.FromDays(7);

    /// <summary>The addresses the user entered, else the usable ones the playlist advertises. Order is priority.</summary>
    public static IReadOnlyList<string> Sources(Playlist playlist)
    {
        if (!string.IsNullOrWhiteSpace(playlist.EpgOverride))
            // content:// comes from an Android backup and means nothing here.
            return GuideList.Split(playlist.EpgOverride).Where(a => !a.StartsWith("content://", StringComparison.OrdinalIgnoreCase)).ToArray();
        // Only web addresses from a playlist: a file or share path there would be the playlist reading this PC.
        return GuideList.Split(playlist.EpgUrl).Where(Downloader.IsRemote).ToArray();
    }

    /// <param name="force">Download even if the server says nothing changed.</param>
    public async Task<EpgResult> RefreshAsync(long playlistId, bool force = false, CancellationToken cancel = default)
    {
        var playlist = library.Playlists().FirstOrDefault(p => p.Id == playlistId)
            ?? throw new InvalidOperationException(L.T("That playlist no longer exists."));
        var sources = Sources(playlist);
        if (sources.Count == 0) throw new InvalidOperationException(L.T("This playlist has no guide address."));

        var keys = sources.Select(SourceKey).ToArray();
        var failures = new List<GuideFailure>();
        Exception? first = null;
        var programmes = 0;
        var changed = false;
        for (var i = 0; i < sources.Count; i++)
        {
            try
            {
                if (await RefreshOne(playlistId, sources[i], keys, i, force, cancel) is { } count)
                {
                    programmes += count;
                    changed = true;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) // the other guides still count
            {
                first ??= ex;
                failures.Add(new GuideFailure(i + 1, ex.Message));
            }
        }
        if (failures.Count == sources.Count)
        {
            if (failures.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(first!);
            throw new IOException(string.Join(" ", failures.Select(f => L.F("Guide {0}: {1}", f.Position, f.Message))));
        }

        // Guides no longer listed are only dropped once every listed one is in place.
        var removed = await Task.Run(() => library.FinishGuide(playlistId, keys, removeUnlisted: failures.Count == 0, imported: changed), cancel);
        var notModified = !changed && !removed && failures.Count == 0;
        return new EpgResult(notModified, programmes, notModified ? 0 : library.Rematch(playlistId), failures);
    }

    /// <returns>How many programmes were stored, or null when the guide had not changed.</returns>
    private async Task<int?> RefreshOne(long playlistId, string source, IReadOnlyList<string> keys, int index, bool force, CancellationToken cancel)
    {
        if (!Downloader.IsRemote(source))
        {
            if (!Path.IsPathFullyQualified(source) || !File.Exists(source)) throw new FileNotFoundException(L.T("The guide file was not found."));
            return await Task.Run(() => Import(playlistId, source, keys, index, null, null, cancel), cancel);
        }

        var temp = Path.Combine(tempDirectory, $"{Guid.NewGuid():N}.download");
        try
        {
            // Unchanged at the server is no help when channels an earlier guide used to give must now come from here.
            var (etag, modified) = force || library.GuideNeedsRefetch(playlistId, keys, index) ? (null, null)
                : library.EpgValidators(playlistId, keys[index]);
            var download = await Downloader.ToFileAsync(http, source, temp, MaxDownload, etag, modified, cancel).ConfigureAwait(false);
            if (download.NotModified) return null;
            return await Task.Run(() => Import(playlistId, temp, keys, index, download.ETag, download.LastModified, cancel), cancel);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private int Import(long playlistId, string file, IReadOnlyList<string> keys, int index, string? etag, DateTimeOffset? modified, CancellationToken cancel)
    {
        using var stream = File.OpenRead(file);
        var now = DateTimeOffset.UtcNow;
        return library.ReplaceGuide(playlistId, XmltvReader.Read(stream), now - KeepPast, now + KeepFuture, etag, modified, cancel, keys, index, reindex: false);
    }

    // Stored instead of the address, which may hold a password.
    private static string SourceKey(string address) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(address)), 0, 16);
}
