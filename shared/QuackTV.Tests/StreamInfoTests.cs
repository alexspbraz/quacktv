using QuackTV.Core.Playback;

namespace QuackTV.Tests;

public class StreamInfoTests
{
    [Fact]
    public void Describes_what_the_engine_knows_and_leaves_out_the_rest()
    {
        var known = new Dictionary<string, string>
        {
            ["video-codec"] = "h264", ["video-params/w"] = "1920", ["video-params/h"] = "1080",
            ["container-fps"] = "25.000000", ["video-bitrate"] = "4500000",
        };
        var text = StreamInfo.Properties(known.GetValueOrDefault);

        Assert.Contains("h264, 4500 kbit/s", text);
        Assert.Contains("1920 × 1080", text);
        Assert.Contains("25 fps", text);
        Assert.DoesNotContain("Encoder", text);
        Assert.Contains("+0.040 s", StreamInfo.Statistics(_ => "0.04"));
        Assert.Equal("", StreamInfo.Statistics(_ => null));
    }
}
