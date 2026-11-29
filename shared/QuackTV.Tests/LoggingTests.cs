using QuackTV.Core.Logging;

namespace QuackTV.Tests;

public class LoggingTests
{
    [Theory]
    [InlineData("http://alice:hunter2@host:8080/get.php")]
    [InlineData("http://host/get.php?username=alice&password=hunter2&type=m3u")]
    [InlineData("http://host:8080/live/alice/hunter2/123.ts")]
    [InlineData("http://host:8080/alice/hunter2/123")]
    [InlineData("https://host/movie/alice/hunter2/9.mkv")]
    [InlineData("rtsp://alice:hunter2@10.0.0.1/cam")]
    [InlineData("https://host/hls/index.m3u8?token=hunter2&u=alice")]
    [InlineData("udp://alice:hunter2@239.0.0.1:1234")]
    [InlineData("Failed to open /live/alice/hunter2/5.ts")]
    [InlineData("HTTP error 403 for path /series/alice/hunter2/1.mp4")]
    [InlineData("request: password=hunter2&username=alice")]
    [InlineData("Cookie: session=hunter2; user=alice")]
    [InlineData("Authorization: Basic hunter2alice")]
    [InlineData("opening 'HTTP://HOST/Live/alice/hunter2/1.TS' now")]
    public void Removes_credentials_wherever_they_appear(string line)
    {
        var safe = Redactor.Redact(line);

        Assert.DoesNotContain("hunter2", safe);
        Assert.DoesNotContain("alice", safe);
    }

    [Fact]
    public void Keeps_what_helps_diagnose()
    {
        Assert.Equal("Could not open http://host:8080/….ts: timeout", Redactor.Redact("Could not open http://host:8080/live/a/b/1.ts: timeout"));
        Assert.Equal("https://host/….m3u8", Redactor.Redact("https://host/x/index.m3u8?token=zz"));
        Assert.Equal("Imported 946 channels in 0.8 s", Redactor.Redact("Imported 946 channels in 0.8 s"));
    }

    [Fact]
    public void Writes_redacted_lines_to_a_daily_file_and_drops_old_ones()
    {
        var dir = Directory.CreateTempSubdirectory("quacktv-log-").FullName;
        try
        {
            var old = Path.Combine(dir, "quacktv-20000101.log");
            File.WriteAllText(old, "old");
            File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-30));

            using (var log = new FileLog(dir))
            {
                log.Write("error", "open http://u:secretpw@h/a failed\nsecond line");
            }

            var file = Assert.Single(Directory.GetFiles(dir));
            var text = File.ReadAllText(file);
            Assert.Contains("error", text);
            Assert.DoesNotContain("secretpw", text);
            Assert.Single(text.TrimEnd().Split('\n')); // one entry, one line: nothing can forge another
        }
        finally { Directory.Delete(dir, true); }
    }
}
