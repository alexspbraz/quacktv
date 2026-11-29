package app.quacktv.core

import org.xmlpull.v1.XmlPullParser
import org.xmlpull.v1.XmlPullParserFactory
import org.tukaani.xz.XZInputStream
import java.io.BufferedInputStream
import java.io.FilterInputStream
import java.io.IOException
import java.io.InputStream
import java.time.DateTimeException
import java.time.LocalDateTime
import java.time.ZoneOffset
import java.util.zip.GZIPInputStream

sealed interface EpgItem

data class EpgChannel(val id: String, val names: List<String>, val icon: String? = null) : EpgItem

/** Times are UTC Unix seconds. Stop is 0 when the file gives none. */
data class Programme(
    val channel: String,
    val start: Long,
    val stop: Long,
    val title: String,
    val subTitle: String? = null,
    val description: String? = null,
    val category: String? = null,
    val episode: String? = null,
) : EpgItem

class GuideException(message: String) : IOException(message)

/** Streams an XMLTV file (plain, gzip or xz) one element at a time. The file is untrusted. */
object Xmltv {
    private const val MAX_BYTES = 2L * 1024 * 1024 * 1024
    private const val MAX_TEXT = 8 * 1024
    // A file asking for more is refused rather than risking a small device.
    private const val XZ_MEMORY_KIB = 64 * 1024

    /** Channels and programmes in file order. Lazy: consume it once, while the stream is open. */
    fun read(input: InputStream, maxBytes: Long = MAX_BYTES): Sequence<EpgItem> = sequence {
        // DOCDECL processing stays off (the default), so no DTD or external entity is ever read.
        val xml = XmlPullParserFactory.newInstance().newPullParser()
        xml.setInput(Limited(decompress(input), maxBytes), null)
        var event = xml.next()
        while (event != XmlPullParser.START_TAG && event != XmlPullParser.END_DOCUMENT) event = xml.next()
        if (event != XmlPullParser.START_TAG || xml.name != "tv") throw GuideException("This is not an XMLTV guide.")

        while (xml.next() != XmlPullParser.END_DOCUMENT) {
            if (xml.eventType != XmlPullParser.START_TAG) continue
            val item = when (xml.name) {
                "channel" -> channel(xml)
                "programme" -> programme(xml)
                else -> null
            }
            if (item != null) yield(item)
        }
    }

    private class Child(val name: String, val text: String, val system: String?, val src: String?)

    /** The direct children of the current element; leaves the parser on its end tag. */
    private fun children(xml: XmlPullParser): List<Child> {
        val depth = xml.depth
        val result = ArrayList<Child>(8)
        var name = ""
        var system: String? = null
        var src: String? = null
        val text = StringBuilder()
        while (true) {
            when (xml.next()) {
                XmlPullParser.START_TAG -> if (xml.depth == depth + 1) {
                    name = xml.name
                    system = xml.getAttributeValue(null, "system")
                    src = xml.getAttributeValue(null, "src")
                    text.setLength(0)
                }
                XmlPullParser.TEXT -> if (xml.depth > depth && text.length < MAX_TEXT) text.append(xml.text)
                XmlPullParser.END_TAG -> {
                    if (xml.depth == depth) return result
                    if (xml.depth == depth + 1 && result.size < 64) result.add(Child(name, text.toString().trim(), system, src))
                }
                XmlPullParser.END_DOCUMENT -> throw GuideException("The guide is cut off.")
            }
        }
    }

    private fun channel(xml: XmlPullParser): EpgChannel? {
        val id = xml.getAttributeValue(null, "id")
        val children = children(xml)
        if (id.isNullOrBlank()) return null
        return EpgChannel(
            id,
            children.filter { it.name == "display-name" && it.text.isNotEmpty() }.map { it.text },
            children.firstOrNull { it.name == "icon" }?.src,
        )
    }

    private fun programme(xml: XmlPullParser): Programme? {
        val channel = xml.getAttributeValue(null, "channel")
        val start = parseTime(xml.getAttributeValue(null, "start"))
        var stop = parseTime(xml.getAttributeValue(null, "stop")) ?: 0
        val children = children(xml)
        fun text(name: String) = children.firstOrNull { it.name == name }?.text?.takeIf { it.isNotEmpty() }
        val title = text("title")
        if (channel.isNullOrBlank() || title == null || start == null) return null
        if (stop <= start) stop = 0
        return Programme(channel, start, stop, title, text("sub-title"), text("desc"), text("category"), episode(children))
    }

    private fun episode(children: List<Child>): String? {
        val numbers = children.filter { it.name == "episode-num" }
        numbers.firstOrNull { it.system == "onscreen" }?.text?.takeIf { it.isNotEmpty() }?.let { return it }
        val parts = numbers.firstOrNull { it.system == "xmltv_ns" }?.text?.split('.') ?: return null
        fun number(index: Int, prefix: String): String? {
            val digits = parts.getOrNull(index)?.substringBefore('/')?.trim() ?: return null
            if (digits.isEmpty() || !digits.all { it in '0'..'9' }) return null
            val n = digits.toIntOrNull() ?: return null
            return if (n < 100_000) "$prefix${n + 1}" else null
        }
        return listOfNotNull(number(0, "S"), number(1, "E")).joinToString(" ").ifEmpty { null }
    }

    /** "20261128203000 +0100". Seconds and offset are optional; no offset means UTC. */
    fun parseTime(value: String?): Long? {
        val text = value?.trim() ?: return null
        var digits = 0
        while (digits < text.length && digits < 14 && text[digits] in '0'..'9') digits++
        if (digits < 12 || digits % 2 != 0) return null
        val d = text.substring(0, digits).padEnd(14, '0')
        fun field(from: Int, to: Int) = d.substring(from, to).toInt()
        val time = try {
            LocalDateTime.of(field(0, 4), field(4, 6), field(6, 8), field(8, 10), field(10, 12), field(12, 14))
        } catch (_: DateTimeException) {
            return null
        }

        var offset = 0L
        var zone = text.substring(digits).trim()
        if (zone.isNotEmpty() && zone !in listOf("Z", "UTC", "GMT")) {
            zone = zone.replace(":", "")
            if (zone.length != 5 || zone[0] !in "+-" || !zone.substring(1).all { it in '0'..'9' }) return null
            val hhmm = zone.substring(1).toInt()
            offset = (hhmm / 100) * 3600L + (hhmm % 100) * 60L
            if (offset > 14 * 3600) return null
            if (zone[0] == '-') offset = -offset
        }
        return time.toEpochSecond(ZoneOffset.UTC) - offset
    }

    // By content, not by file name: guides are often served as .xml while being gzipped, or the reverse.
    private fun decompress(input: InputStream): InputStream {
        val stream = BufferedInputStream(input, 64 * 1024)
        stream.mark(6)
        val magic = ByteArray(6)
        var read = 0
        while (read < 6) {
            val n = stream.read(magic, read, 6 - read)
            if (n < 0) break
            read += n
        }
        stream.reset()
        if (read >= 2 && magic[0] == 0x1F.toByte() && magic[1] == 0x8B.toByte()) return GZIPInputStream(stream, 64 * 1024)
        if (read >= 6 && magic.contentEquals(byteArrayOf(0xFD.toByte(), 0x37, 0x7A, 0x58, 0x5A, 0))) return XZInputStream(stream, XZ_MEMORY_KIB)
        return stream
    }

    /** Fails once more than the limit has been read, which also stops decompression bombs. */
    private class Limited(inner: InputStream, private val limit: Long) : FilterInputStream(inner) {
        private var total = 0L
        override fun read(): Int = super.read().also { if (it >= 0) count(1) }
        override fun read(b: ByteArray, off: Int, len: Int): Int = super.read(b, off, len).also { if (it > 0) count(it) }
        private fun count(n: Int) {
            total += n
            if (total > limit) throw GuideException("The guide is too large.")
        }
    }
}
