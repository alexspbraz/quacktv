using QuackTV.Core.Epg;

namespace QuackTV.Tests;

public class ChannelMatcherTests
{
    private static readonly EpgChannel[] Guide =
    [
        new("RTP1.pt", ["RTP 1"], null), new("SICNoticias.pt", ["SIC Notícias"], null), new("CNN.us", ["CNN"], null),
        new("CNN.pt", ["CNN"], null), new("Sport1.uk", ["Sport 1"], null), new("Sport1Plus1.uk", ["Sport 1 +1"], null),
    ];

    private static string? Match(string name, string? tvgId = null, string? tvgName = null) =>
        ChannelMatcher.Match([new MatchChannel("k", tvgId, tvgName, name)], Guide).GetValueOrDefault("k");

    [Theory]
    [InlineData("Anything", "rtp1.PT", "RTP1.pt")]          // exact id, any case
    [InlineData("RTP 1 HD", null, "RTP1.pt")]               // quality tag
    [InlineData("PT: RTP1 FHD [Geo-blocked]", null, "RTP1.pt")]
    [InlineData("|PT| SIC Noticias (1080p)", null, "SICNoticias.pt")] // accents
    [InlineData("UK - Sport 1 4K", null, "Sport1.uk")]
    [InlineData("Sport 1 +1", null, "Sport1Plus1.uk")]      // a timeshift channel keeps its own schedule
    public void Finds_the_guide_channel(string name, string? tvgId, string expected) => Assert.Equal(expected, Match(name, tvgId));

    [Fact]
    public void Uses_tvg_name_when_the_title_differs() => Assert.Equal("RTP1.pt", Match("Canal Um", tvgName: "RTP 1"));

    [Fact]
    public void Country_in_the_id_picks_between_namesakes()
    {
        Assert.Equal("CNN.pt", Match("CNN", "CNNInternational.pt"));
        Assert.Equal("CNN.us", Match("CNN", "Other.us"));
        Assert.Null(Match("CNN", "CNN.br")); // better no guide than another country's
    }

    [Theory]
    [InlineData("Something Else", null)]
    [InlineData("HD", null)]
    [InlineData("", "unknown.pt")]
    public void Leaves_unknown_channels_unmatched(string name, string? tvgId) => Assert.Null(Match(name, tvgId));
}
