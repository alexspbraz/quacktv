package app.quacktv.core

import org.junit.Assert.assertEquals
import org.junit.Assert.assertThrows
import org.junit.Test

class M3uParserTest {
    private fun parse(text: String, source: UrlSource = UrlSource.REMOTE_PLAYLIST, base: String? = "http://host/lists/tv.m3u",
        bytes: ByteArray = text.toByteArray()): Pair<List<ChannelEntry>, M3uParser> {
        val parser = M3uParser(source, base)
        return parser.parse(bytes.inputStream()).toList() to parser
    }

    @Test fun readsHeaderAndAllCommonAttributes() {
        val (channels, parser) = parse("""
            #EXTM3U url-tvg="http://epg/guide.xml.gz" tvg-shift="2"
            #EXTINF:-1 tvg-id="bbc1.uk" tvg-name="BBC One" tvg-logo="http://l/1.png" group-title="UK, News" tvg-language="English" tvg-country="UK" tvg-chno="101",BBC One HD, the first
            http://host/live/1.ts
        """.trimIndent())
        assertEquals("http://epg/guide.xml.gz", parser.epgUrl)
        assertEquals(
            ChannelEntry("BBC One HD, the first", "http://host/live/1.ts", "bbc1.uk", "BBC One", "http://l/1.png", "UK, News", "English", "UK", 2.0, "101"),
            channels.single(),
        )
    }

    @Test fun handlesBomCrlfExtgrpAndPlainLists() {
        val (c, _) = parse("\uFEFF#EXTM3U\r\n#EXTINF:-1,One\r\n#EXTGRP:Sport\r\nhttp://host/1\r\n\r\nhttp://host/films/two.mp4\r\n")
        assertEquals("One" to "Sport", c[0].name to c[0].group)
        assertEquals("two" to null, c[1].name to c[1].group)
    }

    @Test fun fallsBackToLatin1PerLine() {
        val bytes = "#EXTM3U\n#EXTINF:-1,Télé\nhttp://host/1\n".toByteArray(Charsets.ISO_8859_1)
        assertEquals("Télé", parse("", bytes = bytes).first[0].name)
    }

    @Test fun resolvesRelativeAddresses() {
        assertEquals("http://host/lists/a/1.ts", parse("#EXTINF:-1,A\na/1.ts").first[0].url)
        // Without a base (a file picked through the system), a relative entry cannot be found.
        assertEquals(0, parse("#EXTINF:-1,A\na/1.ts", UrlSource.LOCAL_PLAYLIST, null).first.size)
    }

    @Test fun keepsOnlyWhitelistedStreamOptions() {
        val (c, _) = parse("""
            #EXTINF:-1,A
            #EXTVLCOPT:http-user-agent=Agent/1 (a, b)
            #EXTVLCOPT:http-referrer=http://ref/
            #EXTVLCOPT:sout=#standard{access=file,dst=C:\evil}
            #EXTHTTP:{"cookie":"k=v","origin":"http://o","X-Evil":"1"}
            #KODIPROP:inputstream.adaptive.license_key=zzz
            http://host/1
            #EXTINF:-1,B
            http://host/2|User-Agent=Kodi%2F20&Referer=http://kodi/&script=x
        """.trimIndent())
        assertEquals("Agent/1 (a, b)", c[0].userAgent)
        assertEquals("http://ref/", c[0].referrer)
        assertEquals("Cookie: k=v\nOrigin: http://o", c[0].headers)
        assertEquals(listOf("http://host/2", "Kodi/20", "http://kodi/", null), c[1].run { listOf(url, userAgent, referrer, headers) })
    }

    @Test fun stripsQuotesAroundOptionValuesAndDropsNonAscii() {
        val c = parse("#EXTINF:-1,A\n#EXTVLCOPT:http-user-agent=\"Mozilla/5.0 (X11)\"\n#EXTVLCOPT:http-referrer=http://réf/\nhttp://host/1").first[0]
        assertEquals("Mozilla/5.0 (X11)" to null, c.userAgent to c.referrer)
    }

    @Test fun anEntryWithoutAnAddressLeavesNothingBehind() {
        val c = parse("""
            #EXTINF:-1 tvg-id="old" group-title="Old",Commented out
            #EXTVLCOPT:http-user-agent=OldAgent
            #https://host/disabled
            #EXTINF:-1,Next
            http://host/next
        """.trimIndent()).first.single()
        assertEquals(ChannelEntry("Next", "http://host/next"), c)
    }

    @Test fun rejectsDangerousAddressesAndCountsThem() {
        val (channels, parser) = parse(
            "#EXTINF:-1,a\njavascript://alert(1)\n#EXTINF:-1,b\nlavfi://testsrc\n#EXTINF:-1,c\ncontent://contacts/1\n" +
                "#EXTINF:-1,d\nfile:///data/data/app.quacktv/databases/q.db\n#EXTINF:-1,ok\nhttp://host/ok",
            base = null,
        )
        assertEquals("ok", channels.single().name)
        assertEquals(4, parser.rejected)
    }

    @Test fun sortsLiveFilmsAndRadio() {
        for (u in listOf("http://h/movie/u/p/1.ts", "http://h/series/u/p/2.mkv", "http://h/films/a.MP4?x=1", "file:///sdcard/a.avi"))
            assertEquals(u, Kind.VOD, kindOf(u))
        for (u in listOf("http://h/live/u/p/1.ts", "http://h/index.m3u8", "http://h/channel", "udp://@239.0.0.1:1/a.mp4"))
            assertEquals(u, Kind.LIVE, kindOf(u))
        assertEquals(Kind.RADIO, kindOf("http://h/stream.mp3"))
        for (group in listOf("Rádios", "RADIO PT", "Music", "Música")) assertEquals(group, Kind.RADIO, kindOf("http://h/1", group = group))
        for (group in listOf("Musicals", "Radiology docs", "Sport")) assertEquals(group, Kind.LIVE, kindOf("http://h/1", group = group))
        assertEquals(Kind.VOD, kindOf("http://h/movie/u/p/1.mkv", group = "Music")) // a concert film stays a film
        val c = parse("#EXTINF:-1 tvg-type=\"movie\",A\nhttp://h/1\n#EXTINF:-1 radio=\"true\",B\nhttp://h/2\n#EXTINF:-1 tvg-type=\"live\",C\nhttp://h/3.mp4").first
        assertEquals(listOf(Kind.VOD, Kind.RADIO, Kind.LIVE), c.map { it.kind })
    }

    @Test fun survivesMalformedLines() {
        mapOf(
            "#EXTINF:-1 tvg-id=\"unclosed,Name\nhttp://host/1" to "Name",
            "#EXTINF:\nhttp://host/stream.ts" to "stream",
            "#EXTINF:-1 tvg-id=x =\"\" junk,Name\nhttp://host/1" to "Name",
            "#EXTINF:-1,\nhttp://host/9" to "9",
        ).forEach { (text, name) -> assertEquals(name, parse(text).first.single().name) }
    }

    @Test fun skipsOverlongLines() {
        val text = "#EXTINF:-1,huge\nhttp://host/" + "a".repeat(200_000) + "\n#EXTINF:-1,ok\nhttp://host/ok"
        assertEquals("ok", parse(text).first.single().name)
    }

    @Test fun refusesContentThatIsNotAChannelList() {
        for (text in listOf("<!DOCTYPE html>\n<html>error</html>", "#EXTM3U\n#EXT-X-TARGETDURATION:6\n#EXTINF:6,\nseg1.ts"))
            assertThrows(PlaylistException::class.java) { parse(text) }
    }
}
