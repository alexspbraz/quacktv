using QuackTV.Core.Net;
using QuackTV.Core.Settings;

namespace QuackTV.Tests;

public class UpdateCheckTests
{
    private static string Releases(params string[] items) => "[" + string.Join(',', items) + "]";
    private static string Release(string tag, bool draft = false, bool pre = false) =>
        $$"""{"tag_name":"{{tag}}","draft":{{(draft ? "true" : "false")}},"prerelease":{{(pre ? "true" : "false")}}}""";

    [Fact]
    public void Finds_the_newest_published_version_of_its_own_line_by_number()
    {
        var json = Releases(Release("android-v9.0.0"), Release("desktop-v1.0.9"), Release("desktop-v1.0.10"),
            Release("desktop-v2.0.0", draft: true), Release("desktop-v3.0.0", pre: true), Release("desktop-vnext"), "7");

        Assert.Equal(new Version(1, 0, 10), UpdateCheck.Newer(json, "desktop-v", new Version(1, 0, 1, 0)));
        Assert.Null(UpdateCheck.Newer(json, "desktop-v", new Version(1, 0, 10, 0))); // the running one
        Assert.Null(UpdateCheck.Newer("{\"message\":\"rate limited\"}", "desktop-v", new Version(1, 0, 0)));
        Assert.Null(UpdateCheck.Newer("<html>", "desktop-v", new Version(1, 0, 0)));
    }

    [Fact]
    public void Is_off_until_switched_on_and_then_once_a_day()
    {
        var now = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        var settings = new AppSettings();
        Assert.False(UpdateCheck.Due(settings, now));

        settings.CheckForUpdates = true;
        Assert.True(UpdateCheck.Due(settings, now));
        settings.LastUpdateCheck = now.AddHours(-2);
        Assert.False(UpdateCheck.Due(settings, now));
        settings.LastUpdateCheck = now.AddDays(-1);
        Assert.True(UpdateCheck.Due(settings, now));
    }
}
