package app.quacktv

import android.content.Intent
import android.os.SystemClock
import android.view.WindowManager
import androidx.annotation.OptIn
import androidx.media3.common.util.UnstableApi
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import app.quacktv.core.Kind
import app.quacktv.data.Channel
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith

/** A film is continued where it was left and forgotten once finished. Needs tools/test-streams.ps1. */
@RunWith(AndroidJUnit4::class)
@OptIn(UnstableApi::class)
class ResumeTest {
    private val instrumentation = InstrumentationRegistry.getInstrumentation()
    private val app = instrumentation.targetContext.applicationContext as QuackApp
    private val host = InstrumentationRegistry.getArguments().getString("host") ?: "127.0.0.1:8780"
    private val engine get() = app.engine

    private fun <T> onMain(block: () -> T): T {
        var result: T? = null
        instrumentation.runOnMainSync { result = block() }
        @Suppress("UNCHECKED_CAST")
        return result as T
    }

    private fun waitFor(what: String, condition: () -> Boolean) {
        val end = SystemClock.elapsedRealtime() + 20_000
        while (!condition()) {
            assertTrue("timed out waiting for $what", SystemClock.elapsedRealtime() < end)
            Thread.sleep(200)
        }
    }

    @Test fun resumesWhereItStopped() = runBlocking {
        // On screen, or Android 15 refuses audio focus and nothing plays.
        val screen = instrumentation.startActivitySync(Intent(app, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
        onMain { screen.window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON) }
        val id = app.repository.addPlaylist("resume test", "http://$host/test.m3u", 0, null)
        try {
            val film = Channel(1, id, "film", "film", "film", "", "http://$host/film.mp4", null, null, null, 1, 0.0, null, null, null, Kind.VOD)
            suspend fun saved() = app.repository.dao.resumePosition(id, "film")

            onMain { engine.play(film) }
            waitFor("the length") { onMain { engine.progress().second } > 100_000 }
            onMain { engine.seekTo(45_000) }
            waitFor("playback after the jump") { onMain { engine.progress().first } > 46_000 }
            onMain { engine.stop() }
            Thread.sleep(500)
            val point = saved()!!
            assertTrue("saved $point", point in 45_000..60_000)

            onMain { engine.play(film, point) }
            waitFor("resumed playback") { onMain { engine.progress() }.let { it.first > point + 500 && it.second > 0 } }
            onMain { engine.seekBy(-10_000) }
            assertTrue(onMain { engine.progress().first } < point + 500)

            onMain { engine.seekTo(engine.progress().second - 3_000) }
            Thread.sleep(6_000) // runs to the end
            assertNull(saved())
        } finally {
            onMain {
                engine.stop()
                screen.finish()
            }
            app.repository.dao.deletePlaylist(id)
        }
    }
}
