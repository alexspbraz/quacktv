package app.quacktv.core

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test
import org.tukaani.xz.LZMA2Options
import org.tukaani.xz.XZOutputStream
import java.io.ByteArrayOutputStream
import java.io.File
import java.time.LocalDateTime
import java.time.ZoneOffset
import java.util.zip.GZIPOutputStream

class XmltvTest {
    private val sample = """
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
    """.trimIndent()

    private fun read(bytes: ByteArray, max: Long = Long.MAX_VALUE) = Xmltv.read(bytes.inputStream(), max).toList()
    private fun gzip(text: String) = ByteArrayOutputStream().also { o -> GZIPOutputStream(o).use { it.write(text.toByteArray()) } }.toByteArray()
    private fun utc(y: Int, mo: Int, d: Int, h: Int, m: Int) = LocalDateTime.of(y, mo, d, h, m).toEpochSecond(ZoneOffset.UTC)

    @Test fun readsPlainAndGzippedFiles() {
        for (bytes in listOf(sample.toByteArray(), gzip(sample))) {
            val items = read(bytes)
            assertEquals(EpgChannel("RTP1.pt", listOf("RTP 1", "RTP Um"), "http://i/1.png"), items.filterIsInstance<EpgChannel>().single())
            val p = items.filterIsInstance<Programme>()
            assertEquals(2, p.size)
            assertEquals(
                Programme("RTP1.pt", utc(2026, 11, 28, 19, 30), utc(2026, 11, 28, 20, 30), "Jornal", "Edição", "Notícias do dia.", "News", "S1E2"),
                p[0],
            )
            assertEquals(utc(2026, 11, 28, 21, 30) to 0L, p[1].start to p[1].stop)
        }
    }

    // Either side of the 2026-10-25 clock change in Europe: the offset in the file decides.
    @Test fun convertsTimesToUtc() {
        assertEquals(utc(2026, 10, 24, 23, 30), Xmltv.parseTime("20261025003000 +0100"))
        assertEquals(utc(2026, 10, 25, 0, 30), Xmltv.parseTime("20261025013000 +0100"))
        assertEquals(utc(2026, 10, 25, 1, 30), Xmltv.parseTime("20261025013000 +0000"))
        assertEquals(utc(2026, 11, 28, 15, 30), Xmltv.parseTime("20261128120000 -0330"))
        assertEquals(utc(2026, 11, 28, 12, 0), Xmltv.parseTime("20261128120000 Z"))
        assertEquals(utc(2026, 11, 28, 12, 0), Xmltv.parseTime("20261128120000"))
        for (bad in listOf("", "2026", "20261399120000", "20261128120000 +99")) assertNull(bad, Xmltv.parseTime(bad))
    }

    @Test fun showsEpisodeNumbersTheWayPeopleWriteThem() {
        mapOf(
            "<episode-num system=\"xmltv_ns\">6.5.0/1</episode-num>" to "S7 E6",
            "<episode-num system=\"xmltv_ns\">.12.</episode-num>" to "E13",
            "<episode-num system=\"xmltv_ns\">1/3 . 0/10 .</episode-num>" to "S2 E1",
            "<episode-num system=\"xmltv_ns\">..</episode-num>" to null,
            "<episode-num system=\"dd_progid\">EP012345.0001</episode-num>" to null,
            "<episode-num system=\"xmltv_ns\">0.0.</episode-num><episode-num system=\"onscreen\">Ep. 7</episode-num>" to "Ep. 7",
        ).forEach { (elements, expected) ->
            val xml = "<tv><programme channel=\"a\" start=\"20261128120000\"><title>t</title>$elements</programme></tv>"
            assertEquals(expected, (read(xml.toByteArray()).single() as Programme).episode)
        }
    }

    private fun xz(text: String) =
        ByteArrayOutputStream().also { o -> XZOutputStream(o, LZMA2Options()).use { it.write(text.toByteArray()) } }.toByteArray()

    // Told apart by the first bytes, like gzip.
    @Test fun readsXzFiles() = assertEquals(read(sample.toByteArray()), read(xz(sample)))

    @Test fun aCutOffXzFileFails() {
        val broken = xz(sample).let { it.copyOf(it.size / 2) }
        assertThrows(Exception::class.java) { read(broken) }
    }

    @Test fun externalEntitiesAreNeverResolved() {
        val secret = File.createTempFile("quacktv", ".txt").apply { writeText("TOPSECRET"); deleteOnExit() }
        val xml = "<!DOCTYPE tv [<!ENTITY x SYSTEM \"${secret.toURI()}\">]><tv><channel id=\"a\"><display-name>&x;</display-name></channel></tv>"
        val names = runCatching { read(xml.toByteArray()).filterIsInstance<EpgChannel>().flatMap { it.names } }.getOrDefault(emptyList())
        assertFalse(names.any { "TOPSECRET" in it })
    }

    @Test fun stopsAtTheSizeLimitEvenWhenCompressed() {
        val error = assertThrows(Exception::class.java) { read(gzip("<tv>" + " ".repeat(2_000_000) + "</tv>"), max = 100_000) }
        assertTrue(error.toString(), "too large" in error.toString())
        val packed = assertThrows(Exception::class.java) { read(xz("<tv>" + " ".repeat(2_000_000) + "</tv>"), max = 100_000) }
        assertTrue(packed.toString(), "too large" in packed.toString())
    }

    @Test fun refusesThingsThatAreNotAGuide() {
        for (text in listOf("<html><body>nope</body></html>", "#EXTM3U")) assertThrows(Exception::class.java) { read(text.toByteArray()) }
    }
}
