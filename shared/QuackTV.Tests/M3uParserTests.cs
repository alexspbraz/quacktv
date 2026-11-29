using System.Text;
using QuackTV.Core.Playlists;

namespace QuackTV.Tests;

public class M3uParserTests
{
    private static (List<ChannelEntry> Channels, M3uParser Parser) Parse(string text, UrlSource source = UrlSource.RemotePlaylist,
        string baseAddress = "http://host/lists/tv.m3u", byte[]? bytes = null)
    {
        var parser = new M3uParser(source, new Uri(baseAddress));
        var channels = parser.Parse(new MemoryStream(bytes ?? Encoding.UTF8.GetBytes(text))).ToList();
        return (channels, parser);
    }

    [Fact]
    public void Reads_header_and_all_common_attributes()
    {
        var (channels, parser) = Parse("""
            #EXTM3U url-tvg="http://epg/guide.xml.gz" tvg-shift="2"
            #EXTINF:-1 tvg-id="bbc1.uk" tvg-name="BBC One" tvg-logo="http://l/1.png" group-title="UK, News" tvg-language="English" tvg-country="UK" tvg-chno="101",BBC One HD, the first
            http://host/live/1.ts
            """);

        Assert.Equal("http://epg/guide.xml.gz", parser.EpgUrl);
        var c = Assert.Single(channels);
        Assert.Equal("BBC One HD, the first", c.Name);
        Assert.Equal("http://host/live/1.ts", c.Url);
        Assert.Equal(("bbc1.uk", "BBC One", "http://l/1.png", "UK, News"), (c.TvgId, c.TvgName, c.Logo, c.Group));
        Assert.Equal(("English", "UK", "101", 2d), (c.Language, c.Country, c.ChannelNumber, c.Shift));
    }

    [Fact]
    public void Handles_bom_crlf_extgrp_and_plain_lists()
    {
        var (channels, _) = Parse("\uFEFF#EXTM3U\r\n#EXTINF:-1,One\r\n#EXTGRP:Sport\r\nhttp://host/1\r\n\r\nhttp://host/films/two.mp4\r\n");

        Assert.Equal(("One", "Sport"), (channels[0].Name, channels[0].Group));
        Assert.Equal(("two", null), (channels[1].Name, channels[1].Group));
    }

    [Fact]
    public void Falls_back_to_latin1_per_line()
    {
        var bytes = Encoding.Latin1.GetBytes("#EXTM3U\n#EXTINF:-1,Télé\nhttp://host/1\n");
        Assert.Equal("Télé", Parse("", bytes: bytes).Channels[0].Name);
    }

    [Fact]
    public void Resolves_relative_addresses_against_the_playlist()
    {
        Assert.Equal("http://host/lists/a/1.ts", Parse("#EXTINF:-1,A\na/1.ts").Channels[0].Url);
        var (entry, playlist, expected) = OperatingSystem.IsWindows()
            ? (@"sub\clip.mkv", "file:///C:/tv/list.m3u", @"C:\tv\sub\clip.mkv")
            : ("sub/clip.mkv", "file:///home/tv/list.m3u", "/home/tv/sub/clip.mkv");
        var local = Parse("#EXTINF:-1,A\n" + entry, UrlSource.LocalPlaylist, playlist);
        Assert.Equal(expected, local.Channels[0].Url);
    }

    [Fact]
    public void Keeps_only_whitelisted_stream_options()
    {
        var (channels, _) = Parse("""
            #EXTINF:-1,A
            #EXTVLCOPT:http-user-agent=Agent/1 (a, b)
            #EXTVLCOPT:http-referrer=http://ref/
            #EXTVLCOPT:sout=#standard{access=file,dst=C:\evil}
            #EXTHTTP:{"cookie":"k=v","origin":"http://o","X-Evil":"1"}
            #KODIPROP:inputstream.adaptive.license_key=zzz
            http://host/1
            #EXTINF:-1,B
            http://host/2|User-Agent=Kodi%2F20&Referer=http://kodi/&script=x
            """);

        Assert.Equal("Agent/1 (a, b)", channels[0].UserAgent);
        Assert.Equal("http://ref/", channels[0].Referrer);
        Assert.Equal("Cookie: k=v\nOrigin: http://o", channels[0].Headers);
        Assert.Equal(("http://host/2", "Kodi/20", "http://kodi/", null),
            (channels[1].Url, channels[1].UserAgent, channels[1].Referrer, channels[1].Headers));
    }

    // Both seen in a real public list.
    [Fact]
    public void Strips_quotes_around_option_values()
    {
        var c = Parse("#EXTINF:-1,A\n#EXTVLCOPT:http-user-agent=\"Mozilla/5.0 (X11)\"\n#EXTVLCOPT:http-referrer=\"http://ref/\"\nhttp://host/1").Channels[0];
        Assert.Equal(("Mozilla/5.0 (X11)", "http://ref/"), (c.UserAgent, c.Referrer));
    }

    [Fact]
    public void An_entry_without_an_address_leaves_nothing_behind()
    {
        var c = Assert.Single(Parse("""
            #EXTINF:-1 tvg-id="old" group-title="Old",Commented out
            #EXTVLCOPT:http-user-agent=OldAgent
            #https://host/disabled
            #EXTINF:-1,Next
            http://host/next
            """).Channels);

        Assert.Equal(("Next", null, null, null), (c.Name, c.TvgId, c.Group, c.UserAgent));
    }

    [Fact]
    public void Rejects_dangerous_addresses_and_counts_them()
    {
        var (channels, parser) = Parse("""
            #EXTINF:-1,a
            javascript:alert(1)
            #EXTINF:-1,b
            lavfi://testsrc
            #EXTINF:-1,c
            C:\Windows\win.ini
            #EXTINF:-1,d
            file:///C:/Windows/win.ini
            #EXTINF:-1,ok
            http://host/ok
            """);

        Assert.Equal("ok", Assert.Single(channels).Name);
        Assert.Equal(4, parser.Rejected);
    }

    [Theory]
    [InlineData("#EXTINF:-1 tvg-id=\"unclosed,Name\nhttp://host/1", "Name")]
    [InlineData("#EXTINF:\nhttp://host/stream.ts", "stream")]
    [InlineData("#EXTINF:-1 tvg-id=x =\"\" junk,Name\nhttp://host/1", "Name")]
    [InlineData("#EXTINF:-1,\nhttp://host/9", "9")]
    public void Survives_malformed_lines(string text, string expectedName) =>
        Assert.Equal(expectedName, Assert.Single(Parse(text).Channels).Name);

    [Fact]
    public void Skips_overlong_lines()
    {
        var text = "#EXTINF:-1,huge\nhttp://host/" + new string('a', 200_000) + "\n#EXTINF:-1,ok\nhttp://host/ok";
        Assert.Equal("ok", Assert.Single(Parse(text).Channels).Name);
    }

    [Theory]
    [InlineData("<!DOCTYPE html>\n<html>error</html>")]
    [InlineData("#EXTM3U\n#EXT-X-TARGETDURATION:6\n#EXTINF:6,\nseg1.ts")]
    public void Refuses_content_that_is_not_a_channel_list(string text) =>
        Assert.Throws<InvalidDataException>(() => Parse(text));
}
