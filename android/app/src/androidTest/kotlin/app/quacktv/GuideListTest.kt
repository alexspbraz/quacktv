package app.quacktv

import androidx.annotation.OptIn
import androidx.media3.common.util.UnstableApi
import androidx.room.Room
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import app.quacktv.data.AppDb
import app.quacktv.data.Repository
import kotlinx.coroutines.runBlocking
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import java.net.ServerSocket
import java.time.Instant
import java.time.ZoneOffset
import java.time.format.DateTimeFormatter
import kotlin.concurrent.thread

/** Several guides per playlist, against a small server inside the test: no computer needed. */
@RunWith(AndroidJUnit4::class)
@OptIn(UnstableApi::class)
class GuideListTest {
    private val context = InstrumentationRegistry.getInstrumentation().targetContext
    private lateinit var db: AppDb
    private lateinit var repo: Repository

    /** Path to body; a missing path is a 404. The body's hash is its ETag. */
    private val pages = java.util.concurrent.ConcurrentHashMap<String, String>()
    private val server = ServerSocket(0)

    @Before fun open() {
        thread(isDaemon = true) {
            while (!server.isClosed) runCatching {
                server.accept().use { socket ->
                    val reader = socket.getInputStream().bufferedReader()
                    val path = reader.readLine().split(' ')[1]
                    val headers = generateSequence { reader.readLine().takeIf { it.isNotEmpty() } }.toList()
                    val body = pages[path]?.toByteArray()
                    val tag = "\"${pages[path].hashCode()}\""
                    val status = when {
                        body == null -> "404 Not Found"
                        headers.any { it.equals("If-None-Match: $tag", true) } -> "304 Not Modified"
                        else -> "200 OK"
                    }
                    val send = if (status.startsWith("200")) body!! else ByteArray(0)
                    socket.getOutputStream().run {
                        write("HTTP/1.1 $status\r\nETag: $tag\r\nContent-Length: ${send.size}\r\nConnection: close\r\n\r\n".toByteArray())
                        write(send)
                        flush()
                    }
                }
            }
        }
        context.deleteDatabase("guides.db")
        db = Room.databaseBuilder(context, AppDb::class.java, "guides.db").build()
        repo = Repository(context, db, (context.applicationContext as QuackApp).http)
    }

    @After fun close() {
        server.close()
        db.close()
        context.deleteDatabase("guides.db")
    }

    private fun address(path: String) = "http://127.0.0.1:${server.localPort}$path"

    private fun guide(title: String, vararg ids: String): String {
        val stamp = DateTimeFormatter.ofPattern("yyyyMMddHHmmss").withZone(ZoneOffset.UTC)
        val start = Instant.now()
        return "<tv>" + ids.joinToString("") { "<channel id=\"$it\"><display-name>$it</display-name></channel>" } +
            ids.joinToString("") {
                "<programme channel=\"$it\" start=\"${stamp.format(start)}\" stop=\"${stamp.format(start.plusSeconds(3600))}\"><title>$title</title></programme>"
            } + "</tv>"
    }

    private suspend fun titles(id: Long, channel: String) =
        db.dao().schedule(id, channel, 0, Long.MAX_VALUE / 2, 10).map { it.title }

    @Test fun firstGuideWinsAndFailuresKeepData() = runBlocking {
        pages["/1"] = guide("one", "a")
        pages["/2"] = guide("two", "a", "b")
        val id = repo.addPlaylist("t", "content://none/list", 24, "${address("/1")}\n${address("/2")},${address("/missing")}")

        var result = repo.refreshGuide(id)
        assertEquals(listOf("3 (127.0.0.1)"), result.failed)
        assertEquals(listOf("one"), titles(id, "a"))
        assertEquals(listOf("two"), titles(id, "b"))

        // Nothing changed: both answer 304 and keep what they had.
        result = repo.refreshGuide(id)
        assertNull(result.programmes)
        assertEquals(listOf("one"), titles(id, "a"))
        assertEquals(listOf("two"), titles(id, "b"))

        // The first one fails: its previous download stays and still wins.
        val first = pages.remove("/1")!!
        result = repo.refreshGuide(id)
        assertEquals(2, result.failed.size)
        assertEquals(listOf("one"), titles(id, "a"))

        // The first one drops the channel: the second, though unchanged, takes it over.
        pages["/1"] = guide("one", "c")
        repo.refreshGuide(id)
        assertEquals(listOf("two"), titles(id, "a"))
        assertEquals(listOf("one"), titles(id, "c"))

        // And takes it back when it returns.
        pages["/1"] = first
        repo.refreshGuide(id)
        assertEquals(listOf("one"), titles(id, "a"))
        assertEquals(listOf("two"), titles(id, "b"))
        assertEquals(emptyList<String>(), titles(id, "c"))
        assertEquals(listOf("a", "b"), db.dao().guideChannels(id).map { it.xmltvId }.sorted())

        // A guide taken out of the list takes its programmes with it.
        repo.editPlaylist(id, "t", "content://none/list", 24, address("/2"), 12)
        repo.refreshGuide(id)
        assertEquals(listOf("two"), titles(id, "a"))
    }

    @Test fun failsOnlyWhenEveryGuideFails() = runBlocking {
        pages["/1"] = guide("one", "a")
        val id = repo.addPlaylist("t", "content://none/list", 24, address("/1"))
        repo.refreshGuide(id)
        pages.clear()
        val error = runCatching { repo.refreshGuide(id, force = true) }.exceptionOrNull()
        assertEquals("The server answered with error 404.", error?.message)
        repo.editPlaylist(id, "t", "content://none/list", 24, "${address("/1")}\n${address("/2")}", 12)
        val both = runCatching { repo.refreshGuide(id) }.exceptionOrNull()
        assertEquals("Guides not loaded: 1 (127.0.0.1), 2 (127.0.0.1)", both?.message)
        assertEquals(listOf("one"), titles(id, "a"))
    }
}
