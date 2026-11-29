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
import app.quacktv.data.Repository
import app.quacktv.data.rowsSql
import kotlinx.coroutines.runBlocking
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import kotlin.concurrent.thread

/**
 * Xtream logins against tools/fake_xtream.py (adb reverse tcp:8795 tcp:8795, or -e provider 10.0.2.2:8795).
 * For a big library start it with --films 20000 and pass -e films 20000.
 */
@RunWith(AndroidJUnit4::class)
@OptIn(UnstableApi::class)
class XtreamImportTest {
    private val context = InstrumentationRegistry.getInstrumentation().targetContext
    private val arguments = InstrumentationRegistry.getArguments()
    private val provider = "http://" + (arguments.getString("provider") ?: "127.0.0.1:8795")
    private val films = arguments.getString("films")?.toInt() ?: 3
    private lateinit var db: AppDb
    private lateinit var repo: Repository

    @Before fun open() {
        context.deleteDatabase("xtream.db")
        db = Room.databaseBuilder(context, AppDb::class.java, "xtream.db").build()
        repo = Repository(context, db, (context.applicationContext as QuackApp).http)
    }

    @After fun close() {
        db.close()
        context.deleteDatabase("xtream.db")
    }

    private fun source(user: String = "demo", password: String = "demo") = "$provider/player_api.php?username=$user&password=$password"
    private suspend fun rows(id: Long, kind: Int) = db.dao().channelRows(rowsSql(ChannelQuery(id, kind = kind)))

    @Test fun importsListsAndGuide() = runBlocking {
        var peak = 0L
        var running = true
        val watch = thread {
            while (running) {
                peak = maxOf(peak, Runtime.getRuntime().run { totalMemory() - freeMemory() } + Debug.getNativeHeapAllocatedSize())
                Thread.sleep(50)
            }
        }
        val id = repo.addPlaylist("x", source(), 24, null)
        val start = SystemClock.elapsedRealtime()
        val result = repo.refreshPlaylist(id)
        running = false
        watch.join()
        Log.i("TIMING", "xtream import, $films films: ${SystemClock.elapsedRealtime() - start} ms, peak heap ${peak / 1_000_000} MB")

        // Three live channels, the films and two shows.
        assertEquals(5 + films, result.channels)
        assertEquals(listOf(1, 2, 3), rows(id, Kind.LIVE).map { it.number })
        assertEquals(listOf("News", "Sport", ""), rows(id, Kind.LIVE).map { it.grp })
        assertEquals(films, rows(id, Kind.VOD).size)
        val first = rows(id, Kind.LIVE).first()
        repo.setFavourite(first, true)

        assertEquals(48, repo.refreshGuide(id).programmes)
        assertTrue(rows(id, Kind.LIVE).first().epgId == "news.fake")
        repo.refreshPlaylist(id)
        assertTrue(rows(id, Kind.LIVE).first().favourite)
    }

    @Test fun saysWhyALoginFails() = runBlocking {
        suspend fun message(source: String): String? {
            val id = repo.addPlaylist("x", source, 24, null)
            return runCatching { repo.refreshPlaylist(id) }.exceptionOrNull()?.message
        }
        assertEquals("The server refused the login. Check the username and password.", message(source(password = "wrong")))
        assertEquals("This account has expired.", message(source(user = "expired")))
        assertEquals("Could not download. Check the address and your connection.", message("http://127.0.0.1:1/player_api.php?username=a&password=b"))
    }
}
