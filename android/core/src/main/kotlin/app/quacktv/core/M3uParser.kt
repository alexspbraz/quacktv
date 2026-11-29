package app.quacktv.core

import org.json.JSONException
import org.json.JSONObject
import java.io.ByteArrayOutputStream
import java.io.InputStream
import java.net.URI
import java.net.URLDecoder
import java.nio.ByteBuffer
import java.nio.charset.CharacterCodingException

data class ChannelEntry(
    val name: String,
    val url: String,
    val tvgId: String? = null,
    val tvgName: String? = null,
    val logo: String? = null,
    val group: String? = null,
    val language: String? = null,
    val country: String? = null,
    val shift: Double = 0.0,
    val channelNumber: String? = null,
    val userAgent: String? = null,
    val referrer: String? = null,
    /** "Name: value" lines. */
    val headers: String? = null,
    /** One of [Kind]. */
    val kind: Int = Kind.LIVE,
    /** A stable key chosen by the source; null derives one from the address. */
    val key: String? = null,
    /** The show an episode belongs to, or the show itself. */
    val series: String? = null,
    val season: Int = 0,
    val episode: Int = 0,
    /** The provider's id of the show (Xtream). */
    val showId: String? = null,
)

data class EpisodeName(val show: String, val season: Int, val episode: Int)

private val episodePattern = Regex("""^(.*?)[\s._-]+S(\d{1,2})[\s._-]*E(\d{1,4})\b""", RegexOption.IGNORE_CASE)
private val edgeSeparators = Regex("""^[\s._-]+|[\s._-]+$""")

/** "The Show - S01E02" is episode 2 of season 1 of "The Show". The same rule as the desktop apps. */
fun episodeOf(name: String): EpisodeName? {
    val (show, season, episode) = episodePattern.find(name)?.destructured ?: return null
    val title = edgeSeparators.replace(show, "")
    return if (title.isEmpty()) null else EpisodeName(title, season.toInt(), episode.toInt())
}

/** Where a channel belongs. Stored as these numbers. */
object Kind {
    const val LIVE = 0
    const val VOD = 1
    const val RADIO = 2
    val all = listOf(LIVE, VOD, RADIO)
}

private val videoFiles = listOf(".mp4", ".mkv", ".avi", ".mov", ".m4v", ".wmv", ".flv", ".mpg", ".mpeg", ".webm")
private val audioFiles = listOf(".mp3", ".aac", ".m4a", ".ogg", ".opus", ".flac")
private val audioGroup = Regex("""\b(radios?|music|musica)\b""")

/**
 * M3U has no standard way to say what an entry is, so, in order: the list's own tvg-type or radio="true", the
 * /movie/ and /series/ addresses panels use, an audio file or a radio/music category, a video file extension.
 * shortcut: a live stream served as .flv or .mpg counts as VOD, and a music TV category counts as music.
 */
fun kindOf(url: String, type: String? = null, group: String? = null, radio: Boolean = false): Int {
    when (type?.lowercase()) {
        "movie", "movies", "series", "vod" -> return Kind.VOD
        "radio", "music", "audio" -> return Kind.RADIO
        "live" -> return Kind.LIVE
    }
    if (radio) return Kind.RADIO
    val web = url.startsWith("http", true) || url.startsWith("file:", true) || url.startsWith("content:", true)
    val path = url.substringBefore('?').substringBefore('#').lowercase()
    if (web && ("/movie/" in path || "/series/" in path)) return Kind.VOD
    if (web && audioFiles.any(path::endsWith)) return Kind.RADIO
    if (group != null && audioGroup.containsMatchIn(fold(group))) return Kind.RADIO
    return if (web && videoFiles.any(path::endsWith)) Kind.VOD else Kind.LIVE
}

open class PlaylistException(message: String) : Exception(message)
/** The provider did not accept the account. */
class LoginRefusedException(message: String) : PlaylistException(message)

/** Streaming M3U / extended M3U reader. Everything in the file is untrusted text. */
class M3uParser(private val source: UrlSource, private val baseAddress: String? = null) {
    var epgUrl: String? = null
        private set

    /** Entries dropped because their address is not allowed. */
    var rejected = 0
        private set

    private class Pending {
        val attributes = HashMap<String, String>()
        val headers = sortedMapOf<String, String>()
        var title = ""
        var hasInfo = false
        var group: String? = null
        var userAgent: String? = null
        var referrer: String? = null
    }

    /** Lazy: consume it once, while the stream is open. */
    fun parse(stream: InputStream): Sequence<ChannelEntry> = sequence {
        var pending = Pending()
        var globalShift = 0.0
        var first = true
        for (raw in readLines(stream)) {
            val line = raw.trim()
            if (line.isEmpty()) continue
            if (first && line[0] == '<') throw PlaylistException("This is a web page, not a playlist.")
            first = false

            if (line[0] != '#') {
                val entry = createEntry(line, pending, globalShift)
                pending = Pending()
                if (entry != null) yield(entry)
            } else if (line.startsWith("#EXT-X-TARGETDURATION") || line.startsWith("#EXT-X-STREAM-INF")) {
                throw PlaylistException("This is a single stream, not a channel list.")
            } else if (line.startsWith("#EXTM3U", true)) {
                val header = Pending()
                parseAttributes("0 " + line.substring(7), header)
                epgUrl = header.attributes["url-tvg"] ?: header.attributes["x-tvg-url"]
                globalShift = number(header.attributes["tvg-shift"])
            } else if (line.startsWith("#EXTINF:", true)) {
                if (pending.hasInfo) pending = Pending() // the previous entry never got an address
                parseAttributes(line.substring(8), pending)
                pending.hasInfo = true
            } else if (line.startsWith("#EXTGRP:", true)) {
                pending.group = line.substring(8).trim()
            } else if (line.startsWith("#EXTVLCOPT:", true)) {
                parseVlcOption(line.substring(11), pending)
            } else if (line.startsWith("#EXTHTTP:", true)) {
                parseHttpJson(line.substring(9), pending)
            }
        }
    }

    private fun createEntry(line: String, pending: Pending, globalShift: Double): ChannelEntry? {
        var url = line
        val pipe = url.indexOf('|')
        if (pipe > 0 && url.startsWith("http", true)) {
            // Kodi style: address|User-Agent=...&Referer=...
            for (pair in url.substring(pipe + 1).split('&')) {
                val eq = pair.indexOf('=')
                if (eq > 0) setHeader(pending, pair.substring(0, eq), unescape(pair.substring(eq + 1)))
            }
            url = url.substring(0, pipe)
        }

        // A relative address only makes sense after #EXTINF; otherwise stray text would become channels.
        if ("://" !in url && pending.hasInfo && baseAddress != null) url = resolve(baseAddress, url)

        if (!UrlPolicy.isAllowed(url, source)) {
            rejected++
            return null
        }

        val a = pending.attributes
        fun value(key: String) = a[key]?.trim()?.takeIf { it.isNotEmpty() }
        val name = pending.title.ifEmpty { value("tvg-name") ?: nameFromUrl(url) }
        val kind = kindOf(url, value("tvg-type"), value("group-title") ?: pending.group, value("radio").toBoolean())
        // Live and radio entries are never grouped.
        val show = if (kind == Kind.VOD) episodeOf(name) else null
        return ChannelEntry(
            name = name,
            series = show?.show,
            season = show?.season ?: 0,
            episode = show?.episode ?: 0,
            url = url,
            tvgId = value("tvg-id"),
            tvgName = value("tvg-name"),
            logo = value("tvg-logo"),
            group = value("group-title") ?: pending.group,
            language = value("tvg-language"),
            country = value("tvg-country"),
            shift = if ("tvg-shift" in a) number(a["tvg-shift"]) else globalShift,
            channelNumber = value("tvg-chno"),
            userAgent = pending.userAgent,
            referrer = pending.referrer,
            headers = pending.headers.entries.joinToString("\n") { "${it.key}: ${it.value}" }.ifEmpty { null },
            kind = kind,
        )
    }

    /** "-1 key="value" key=value,Title". Tolerates unclosed quotes and stray tokens. */
    private fun parseAttributes(s: String, into: Pending) {
        var i = 0
        while (i < s.length && s[i] != ',' && !s[i].isWhitespace()) i++ // duration
        while (i < s.length) {
            if (s[i].isWhitespace()) { i++; continue }
            if (s[i] == ',') { into.title = s.substring(i + 1).trim(); return }

            val keyStart = i
            while (i < s.length && s[i] != '=' && s[i] != ',' && !s[i].isWhitespace()) i++
            if (i >= s.length || s[i] != '=') continue
            val key = s.substring(keyStart, i).lowercase()
            i++

            if (i < s.length && s[i] == '"') {
                val end = s.indexOf('"', i + 1)
                if (end < 0) {
                    val comma = s.lastIndexOf(',')
                    if (comma > i) {
                        into.attributes[key] = s.substring(i + 1, comma)
                        into.title = s.substring(comma + 1).trim()
                    }
                    return
                }
                into.attributes[key] = s.substring(i + 1, end)
                i = end + 1
            } else {
                val start = i
                while (i < s.length && s[i] != ',' && !s[i].isWhitespace()) i++
                into.attributes[key] = s.substring(start, i)
            }
        }
    }

    private fun parseVlcOption(option: String, pending: Pending) {
        val eq = option.indexOf('=')
        if (eq <= 0) return
        val key = option.substring(0, eq).trim()
        if (key.startsWith("http-", true)) setHeader(pending, key.substring(5), option.substring(eq + 1).trim())
    }

    private fun parseHttpJson(json: String, pending: Pending) {
        try {
            val o = JSONObject(json)
            for (name in o.keys()) (o.get(name) as? String)?.let { setHeader(pending, name, it) }
        } catch (_: JSONException) {
            // malformed options are ignored; the channel itself is still usable
        }
    }

    // The only things a playlist may influence about a request.
    private fun setHeader(pending: Pending, name: String, raw: String) {
        val value = if (raw.length >= 2 && raw.first() == '"' && raw.last() == '"') raw.substring(1, raw.length - 1) else raw
        // Printable ASCII only: the HTTP client throws on anything else.
        if (value.isEmpty() || value.any { it.code !in 0x20..0x7E }) return
        when (name.lowercase()) {
            "user-agent" -> pending.userAgent = value
            "referrer", "referer" -> pending.referrer = value
            "origin" -> pending.headers["Origin"] = value
            "cookie" -> pending.headers["Cookie"] = value
        }
    }

    private fun unescape(text: String) = try {
        URLDecoder.decode(text.replace("+", "%2B"), "UTF-8")
    } catch (_: IllegalArgumentException) {
        text
    }

    private fun resolve(base: String, relative: String) = try {
        URI(base).resolve(relative.replace('\\', '/').replace(" ", "%20")).toString()
    } catch (_: Exception) {
        relative
    }

    private fun number(text: String?): Double = text?.toDoubleOrNull()?.takeIf { it in -24.0..24.0 } ?: 0.0

    private fun nameFromUrl(url: String): String {
        val path = url.substringBefore('?').substringBefore('#').trimEnd('/')
        return path.substringAfterLast('/').substringBeforeLast('.').ifEmpty { "Channel" }
    }

    // Own line splitting: a hostile file without line breaks must not be buffered whole, and encodings get mixed.
    private fun readLines(stream: InputStream): Sequence<String> = sequence {
        val buffer = ByteArray(MAX_LINE)
        val line = ByteArrayOutputStream()
        var tooLong = false
        var firstLine = true
        while (true) {
            val read = stream.read(buffer)
            if (read < 0) break
            var start = 0
            while (start < read) {
                var newline = start
                while (newline < read && buffer[newline] != '\n'.code.toByte()) newline++
                val count = newline - start
                if (!tooLong && line.size() + count <= MAX_LINE) line.write(buffer, start, count) else tooLong = true
                if (newline == read) break
                if (!tooLong) {
                    yield(decode(line.toByteArray(), firstLine))
                    firstLine = false
                }
                line.reset()
                tooLong = false
                start = newline + 1
            }
        }
        if (!tooLong && line.size() > 0) yield(decode(line.toByteArray(), firstLine))
    }

    private fun decode(bytes: ByteArray, firstLine: Boolean): String {
        val bom = firstLine && bytes.size >= 3 && bytes[0] == 0xEF.toByte() && bytes[1] == 0xBB.toByte() && bytes[2] == 0xBF.toByte()
        val from = if (bom) 3 else 0
        return try {
            Charsets.UTF_8.newDecoder().decode(ByteBuffer.wrap(bytes, from, bytes.size - from)).toString()
        } catch (_: CharacterCodingException) {
            String(bytes, from, bytes.size - from, Charsets.ISO_8859_1)
        }
    }

    private companion object {
        const val MAX_LINE = 64 * 1024
    }
}
