package app.quacktv

import android.os.Debug
import android.os.SystemClock
import android.util.Log
import androidx.annotation.OptIn
import androidx.media3.common.util.UnstableApi
import androidx.room.Room
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import app.quacktv.core.Kind
import app.quacktv.data.AppDb
import app.quacktv.data.ChannelQuery
import app.quacktv.data.Filter
import app.quacktv.data.Repository
import app.quacktv.data.Vault
import app.quacktv.data.rowsSql
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import kotlin.concurrent.thread

/** The real storage and import code against fixtures served by tools/test-streams.ps1. Timings: logcat tag TIMING. */
@RunWith(AndroidJUnit4::class)
@OptIn(UnstableApi::class)
class ImportTest {
    private val context = InstrumentationRegistry.getInstrumentation().targetContext
    private val host = InstrumentationRegistry.getArguments().getString("host") ?: "127.0.0.1:8780"
    private lateinit var db: AppDb
    private lateinit var repo: Repository

    @Before fun open() {
        context.deleteDatabase("test.db")
        db = Room.databaseBuilder(context, AppDb::class.java, "test.db").build()
        repo = Repository(context, db, (context.applicationContext as QuackApp).http)
    }

    @After fun close() {
        db.close()
        context.deleteDatabase("test.db")
    }

    private fun <T> timed(name: String, block: () -> T): T {
        var peak = 0L
        var running = true
        val watch = thread {
            while (running) {
                peak = maxOf(peak, Runtime.getRuntime().run { totalMemory() - freeMemory() } + Debug.getNativeHeapAllocatedSize())
                Thread.sleep(100)
            }
        }
        val start = SystemClock.elapsedRealtime()
        val result = block()
        running = false
        watch.join()
        Log.i("TIMING", "$name: ${SystemClock.elapsedRealtime() - start} ms, peak heap ${peak / 1_000_000} MB -> $result")
        return result
    }

    @Test fun addressesAreSealed() {
        val address = "http://user:secret@host/list.m3u"
        val sealed = Vault.seal(address)
        assertTrue("secret" !in sealed)
        assertEquals(address, Vault.open(sealed))
        assertNotEquals(sealed, Vault.seal(address)) // a fresh nonce each time
        assertEquals("", Vault.open("not a sealed value"))
    }

    @Test fun refreshKeepsFavouritesAndGuideMatches() = runBlocking {
        val id = repo.addPlaylist("t", "http://$host/test.m3u", 24, null)
        val count = repo.refreshPlaylist(id).channels
        val first = db.dao().channelRows(rowsSql(ChannelQuery(id))).first()
        repo.setFavourite(first, true)
        assertTrue(repo.refreshGuide(id).programmes!! > 0)
        repo.refreshPlaylist(id)
        val rows = db.dao().channelRows(rowsSql(ChannelQuery(id)))
        assertEquals(count, rows.size)
        assertTrue(rows.first().favourite)
        assertTrue(rows.all { it.epgId != null })
        assertTrue(repo.searchGuide(id, "show").isNotEmpty())
    }

    @Test fun hiddenCategoriesStayHiddenUntilShownAgain() = runBlocking {
        val id = repo.addPlaylist("t", "http://$host/test.m3u", 24, null)
        val total = repo.refreshPlaylist(id).channels
        repo.refreshGuide(id)
        suspend fun visible() = db.dao().channelRows(rowsSql(ChannelQuery(id))).size
        val inFiles = db.dao().channelRows(rowsSql(ChannelQuery(id, Filter.GROUP, "Files"))).size

        repo.setGroupHidden(id, "Files", true)
        repo.refreshPlaylist(id) // a refresh must not bring it back
        assertEquals(total - inFiles, visible())
        assertTrue(repo.searchGuide(id, "h264.mp4").isEmpty())

        repo.setGroupHidden(id, "Files", false)
        assertEquals(total, visible())
        assertTrue(repo.searchGuide(id, "h264.mp4").isNotEmpty())
    }

    @Test fun liveFilmsAndRadioAreSeparate() = runBlocking {
        val id = repo.addPlaylist("t", "http://$host/test.m3u", 24, null)
        val total = repo.refreshPlaylist(id).channels
        suspend fun names(kind: Int) = db.dao().channelRows(rowsSql(ChannelQuery(id, kind = kind))).map { it.name }
        val live = names(Kind.LIVE)
        val films = names(Kind.VOD)
        val radio = names(Kind.RADIO)
        assertEquals(total, live.size + films.size + radio.size)
        assertTrue("HLS live" in live && "h264.ts" in live && "UDP multicast" in live)
        assertTrue("h264.mp4" in films && "hevc-ac3.mkv" in films)
        assertEquals(listOf("Test radio"), radio)
        assertEquals(Kind.all, db.dao().kinds(id).first().sorted())
        // A section with everything hidden is not offered.
        repo.setGroupHidden(id, "Rádios", true)
        assertTrue(Kind.RADIO !in db.dao().kinds(id).first())
    }

    @Test fun largePlaylistAndGuide() = runBlocking {
        val id = repo.addPlaylist("big", "http://$host/big.m3u", 24, "http://$host/big-guide.xml.gz")
        val channels = timed("playlist import") { runBlocking { repo.refreshPlaylist(id).channels } }
        assertEquals(50_000, channels)
        timed("channel search") { runBlocking { db.dao().channelRows(rowsSql(ChannelQuery(id, search = "channel 4999"))).size } }
        timed("category list") { runBlocking { db.dao().channelRows(rowsSql(ChannelQuery(id, Filter.GROUP, "Group 7"))).size } }
        val programmes = timed("guide import") { runBlocking { repo.refreshGuide(id).programmes } }
        assertTrue(programmes!! > 100_000)
        timed("programme search") { runBlocking { repo.searchGuide(id, "of channel 199").size } }
        val row = db.dao().channelRows(rowsSql(ChannelQuery(id, search = "channel 1234"))).first()
        timed("one channel schedule") { runBlocking { db.dao().schedule(id, row.epgId!!, 0, Long.MAX_VALUE / 2, 500).size } }
        Unit
    }
}
