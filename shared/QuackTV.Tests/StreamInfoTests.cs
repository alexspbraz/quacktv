using QuackTV.Core.Playback;

namespace QuackTV.Tests;

public class StreamInfoTests
{
    [Fact]
    public void Lists_what_the_engine_knows_once_each_in_two_columns()
    {
        var known = new Dictionary<string, string>
        {
            ["video-format"] = "h264", ["video-params/w"] = "1920", ["video-params/h"] = "1080",
            ["container-fps"] = "25.000000", ["estimated-vf-fps"] = "24.98", ["video-bitrate"] = "4500000",
            ["frame-drop-count"] = "3", ["avsync"] = "0.04",
        };
        var rows = StreamInfo.Rows(known.GetValueOrDefault);

        Assert.Equal(["Video", "Resolution", "Frame rate", "Decoding", "Dropped frames", "Audio/video offset"], rows.Select(r => r.Label));
        Assert.Equal("25 fps (now 24.98 fps)", rows[2].Value);
        Assert.Equal("3 (decoder 0)", rows[4].Value);

        var lines = StreamInfo.Columns(rows).Split('\n');
        var column = "Audio/video offset".Length + 2;
        Assert.All(lines.Zip(rows), pair => Assert.Equal(pair.Second.Value, pair.First[column..]));
    }
}
