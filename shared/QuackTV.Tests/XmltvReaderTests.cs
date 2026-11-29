using System.IO.Compression;
using System.Text;
using System.Xml;
using QuackTV.Core.Epg;

namespace QuackTV.Tests;

public class XmltvReaderTests
{
    private const string Sample = """
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE tv SYSTEM "xmltv.dtd">
        <tv>
          <channel id="RTP1.pt"><display-name>RTP 1</display-name><display-name>RTP Um</display-name><icon src="http://i/1.png"/></channel>
          <programme start="20261128203000 +0100" stop="20261128213000 +0100" channel="RTP1.pt">
            <title lang="pt">Jornal</title><sub-title>Edição</sub-title><desc>Notícias do dia.</desc>
            <category>News</category><episode-num system="onscreen">S1E2</episode-num>
          </programme>
          <programme start="202611282130" channel="RTP1.pt"><title>No offset, no stop</title></programme>
          <programme start="garbage" channel="RTP1.pt"><title>Bad time</title></programme>
          <programme start="20261128220000 +0000" channel="RTP1.pt"></programme>
        </tv>
        """;

    private static List<object> Read(byte[] bytes, long max = long.MaxValue) => XmltvReader.Read(new MemoryStream(bytes), max).ToList();

    private static byte[] Gzip(string text)
    {
        var output = new MemoryStream();
        using (var gz = new GZipStream(output, CompressionLevel.Fastest)) gz.Write(Encoding.UTF8.GetBytes(text));
        return output.ToArray();
    }

    private static long Utc(int day, int hour, int minute) =>
        new DateTimeOffset(2026, 11, day, hour, minute, 0, TimeSpan.Zero).ToUnixTimeSeconds();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reads_channels_and_programmes_from_plain_and_gzipped_files(bool compressed)
    {
        var items = Read(compressed ? Gzip(Sample) : Encoding.UTF8.GetBytes(Sample));

        var channel = Assert.Single(items.OfType<EpgChannel>());
        Assert.Equal(("RTP1.pt", "http://i/1.png"), (channel.Id, channel.Icon));
        Assert.Equal(["RTP 1", "RTP Um"], channel.Names);
        var programmes = items.OfType<Programme>().ToList();
        Assert.Equal(2, programmes.Count); // unreadable time and missing title are dropped
        Assert.Equal(new Programme("RTP1.pt", Utc(28, 19, 30), Utc(28, 20, 30), "Jornal", "Edição", "Notícias do dia.", "News", "S1E2"), programmes[0]);
        Assert.Equal((Utc(28, 21, 30), 0L), (programmes[1].Start, programmes[1].Stop));
    }

    // Either side of the 2026-10-25 clock change in Europe: the offset in the file decides, not the local zone.
    [Theory]
    [InlineData("20261025003000 +0100", 2026, 10, 24, 23, 30)]
    [InlineData("20261025013000 +0100", 2026, 10, 25, 0, 30)]
    [InlineData("20261025013000 +0000", 2026, 10, 25, 1, 30)]
    [InlineData("20261128120000 -0330", 2026, 11, 28, 15, 30)]
    [InlineData("20261128120000 Z", 2026, 11, 28, 12, 0)]
    [InlineData("20261128120000", 2026, 11, 28, 12, 0)]
    public void Converts_times_to_utc(string text, int year, int month, int day, int hour, int minute)
    {
        Assert.True(XmltvReader.TryParseTime(text, out var unix));
        Assert.Equal(new DateTimeOffset(year, month, day, hour, minute, 0, TimeSpan.Zero).ToUnixTimeSeconds(), unix);
    }

    [Theory]
    [InlineData("")]
    [InlineData("2026")]
    [InlineData("20261399120000")]
    [InlineData("20261128120000 +99")]
    public void Rejects_unreadable_times(string text) => Assert.False(XmltvReader.TryParseTime(text, out _));

    // xmltv_ns counts from zero: "season . episode . part".
    [Theory]
    [InlineData("<episode-num system=\"xmltv_ns\">6.5.0/1</episode-num>", "S7 E6")]
    [InlineData("<episode-num system=\"xmltv_ns\">.12.</episode-num>", "E13")]
    [InlineData("<episode-num system=\"xmltv_ns\">1/3 . 0/10 .</episode-num>", "S2 E1")]
    [InlineData("<episode-num system=\"xmltv_ns\">..</episode-num>", null)]
    [InlineData("<episode-num system=\"dd_progid\">EP012345.0001</episode-num>", null)]
    [InlineData("<episode-num system=\"xmltv_ns\">0.0.</episode-num><episode-num system=\"onscreen\">Ep. 7</episode-num>", "Ep. 7")]
    public void Shows_episode_numbers_the_way_people_write_them(string elements, string? expected)
    {
        var xml = $"<tv><programme channel=\"a\" start=\"20261128120000\"><title>t</title>{elements}</programme></tv>";
        Assert.Equal(expected, Read(Encoding.UTF8.GetBytes(xml)).OfType<Programme>().Single().Episode);
    }

    [Fact]
    public void External_entities_are_never_resolved()
    {
        var secret = Path.GetTempFileName();
        File.WriteAllText(secret, "TOPSECRET");
        var xml = $"<!DOCTYPE tv [<!ENTITY x SYSTEM \"{new Uri(secret)}\">]><tv><channel id=\"a\"><display-name>&x;</display-name></channel></tv>";
        try
        {
            var names = new List<string>();
            try { names.AddRange(Read(Encoding.UTF8.GetBytes(xml)).OfType<EpgChannel>().SelectMany(c => c.Names)); }
            catch (XmlException) { }
            Assert.DoesNotContain(names, n => n.Contains("TOPSECRET"));
        }
        finally { File.Delete(secret); }
    }

    [Fact]
    public void Stops_at_the_size_limit_even_when_compressed()
    {
        var bomb = Gzip("<tv>" + new string(' ', 2_000_000) + "</tv>");
        Assert.Throws<InvalidDataException>(() => Read(bomb, max: 100_000));
    }

    [Theory]
    [InlineData("<html><body>nope</body></html>")]
    [InlineData("#EXTM3U")]
    public void Refuses_things_that_are_not_a_guide(string text) =>
        Assert.ThrowsAny<Exception>(() => Read(Encoding.UTF8.GetBytes(text)));

    [Fact]
    public void Explains_that_xz_is_not_supported()
    {
        var error = Assert.Throws<InvalidDataException>(() => Read([0xFD, (byte)'7', (byte)'z', (byte)'X', (byte)'Z', 0, 0, 0]));
        Assert.Contains("XZ", error.Message);
    }
}
