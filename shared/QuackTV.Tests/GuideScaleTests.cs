using System.Diagnostics;
using Microsoft.Data.Sqlite;
using QuackTV.Core.Epg;
using QuackTV.Core.Playlists;
using QuackTV.Core.Storage;
using Xunit.Abstractions;

namespace QuackTV.Tests;

/// <summary>50,000 channels sharing 2,000 guide channels with a week of hourly programmes (336,000).</summary>
[Collection("Memory and timing")] // measured one at a time
public sealed class GuideScaleTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("quacktv-scale-").FullName;

    public void Dispose()
    {
        TestFolder.Delete(_dir);
    }

    private static IEnumerable<object> Week(DateTimeOffset start)
    {
        for (var c = 0; c < 2000; c++) yield return new EpgChannel($"g{c}", [$"Guide {c}"], null);
        for (var c = 0; c < 2000; c++)
            for (var h = 0; h < 168; h++)
            {
                var from = start.AddHours(h).ToUnixTimeSeconds();
                var title = h == 100 && c == 1234 ? "Zebra Crossing Special" : $"Programme {h} of channel {c}";
                yield return new Programme($"g{c}", from, from + 3600, title, null, "A description.", null, null);
            }
    }

    [Fact]
    public void Guide_queries_stay_quick_at_full_scale()
    {
        var library = new Library(Path.Combine(_dir, "scale.db"));
        var id = library.AddPlaylist("Big", @"C:\big.m3u", 0);
        library.ReplaceChannels(id, Enumerable.Range(0, 50_000).Select(i =>
            new ChannelEntry($"Channel {i}", $"http://host/{i}") { TvgId = $"g{i % 2000}", Group = $"G{i % 200}" }), () => null);
        var now = DateTimeOffset.UtcNow;
        var start = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, 0, 0, TimeSpan.Zero).AddHours(-1);

        var watch = Stopwatch.StartNew();
        library.ReplaceGuide(id, Week(start), start, start.AddDays(8));
        var import = watch.ElapsedMilliseconds;
        watch.Restart();
        var matched = library.Rematch(id);
        var match = watch.ElapsedMilliseconds;
        var rows = library.Channels(id, ChannelFilter.All, null);

        watch.Restart();
        var onAir = library.OnAir(id, now);
        var onAirMs = watch.ElapsedMilliseconds;

        // One screenful of grid rows, from different places in the list.
        watch.Restart();
        var cells = 0;
        for (var i = 0; i < 20; i++) cells += library.Schedule(id, rows[i * 2411].Key, start, start.AddDays(1)).Count;
        var screen = watch.ElapsedMilliseconds;

        watch.Restart();
        var found = library.SearchProgrammes(id, "zebra cross", now);
        var search = watch.ElapsedMilliseconds;
        watch.Restart();
        var common = library.SearchProgrammes(id, "programme", now);
        var broad = watch.ElapsedMilliseconds;

        output.WriteLine($"import {import} ms, match {match} ms, on-air {onAirMs} ms, 20 grid rows {screen} ms, search {search} ms, broad search {broad} ms");
        Assert.Equal((50_000, 50_000), (matched, onAir.Count));
        Assert.Equal(20 * 24, cells);
        Assert.Equal("Zebra Crossing Special", Assert.Single(found).Airing.Title);
        Assert.Equal(200, common.Count);
        Assert.InRange(onAirMs, 0, 1000);
        Assert.InRange(screen, 0, 50);
        Assert.InRange(search, 0, 200);
        Assert.InRange(broad, 0, 200);
    }
}
