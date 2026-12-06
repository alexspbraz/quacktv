using QuackTV.Core.Playback;

namespace QuackTV.Tests;

public class FreezeWatchTests
{
    /// <summary>One look a second at (picture state, sound position). Returns the seconds that said "frozen".</summary>
    private static int[] Run(params (string? Picture, double? Sound)[] looks)
    {
        var watch = new FreezeWatch();
        return [.. Enumerable.Range(0, looks.Length).Where(i => watch.Frozen(i * 1000L, looks[i].Picture, looks[i].Sound))];
    }

    private static (string?, double?)[] Playing(int seconds) => [.. Enumerable.Range(0, seconds).Select(i => ((string?)$"{i}", (double?)i))];
    private static (string?, double?)[] Stuck(int seconds) => [.. Enumerable.Range(10, seconds).Select(i => ((string?)"9", (double?)i))];

    [Fact]
    public void A_picture_that_stops_while_sound_goes_on_is_said_once() => Assert.Equal([17], Run([.. Playing(10), .. Stuck(15)]));

    [Fact]
    public void A_short_hiccup_is_left_alone() => Assert.Empty(Run([.. Playing(10), .. Stuck(7), ("a", 17), ("b", 18)]));

    [Fact]
    public void Everything_stopping_is_not_a_frozen_picture() =>
        Assert.Empty(Run([.. Playing(10), .. Enumerable.Repeat(((string?)"9", (double?)9), 20)]));

    [Fact]
    public void A_picture_that_never_moved_is_left_alone() => Assert.Empty(Run(Stuck(30)));

    [Fact]
    public void A_slide_show_is_left_alone() => Assert.Empty(Run([.. Enumerable.Range(0, 60).Select(i => ((string?)$"{i / 12}", (double?)i))]));

    [Fact]
    public void Nothing_is_said_when_the_engine_cannot_tell() => Assert.Empty(Run([.. Playing(10), .. Enumerable.Range(10, 20).Select(i => ((string?)null, (double?)i))]));
}
