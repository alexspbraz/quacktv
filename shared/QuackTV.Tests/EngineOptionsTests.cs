using QuackTV.Core.Settings;

namespace QuackTV.Tests;

public class EngineOptionsTests
{
    [Fact]
    public void Certificates_are_checked_unless_switched_off()
    {
        Assert.False(new AppSettings().EngineOptions().ContainsKey("tls-verify"));
        Assert.Equal("no", new AppSettings { VerifyCertificates = false }.EngineOptions()["tls-verify"]);
    }

    [Fact]
    public void Automatic_decoding_is_left_to_the_player_outside_Windows()
    {
        Assert.Equal(OperatingSystem.IsWindows(), new AppSettings().EngineOptions().ContainsKey("hwdec"));
        Assert.Equal("no", new AppSettings { Hwdec = "no" }.EngineOptions()["hwdec"]);
        Assert.Equal(OperatingSystem.IsWindows() ? "vaapi" : "vaapi,vaapi-copy", new AppSettings { Hwdec = "vaapi" }.EngineOptions()["hwdec"]);
        Assert.Equal("nvdec,nvdec-copy", new AppSettings { Hwdec = "nvdec" }.EngineOptions()["hwdec"]);
        Assert.Equal(OperatingSystem.IsWindows(), new AppSettings { Hwdec = "d3d11va" }.EngineOptions().ContainsKey("hwdec"));
    }
}
