package app.quacktv

import androidx.annotation.OptIn
import app.quacktv.core.DrmSettings
import androidx.media3.common.util.UnstableApi
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import kotlinx.coroutines.runBlocking
import org.junit.Assume.assumeTrue
import org.junit.Test
import org.junit.runner.RunWith

/** Not a test: sets the installed app up with the test playlist, for trying screens by hand (-e seed true). */
@RunWith(AndroidJUnit4::class)
@OptIn(UnstableApi::class)
class SeedTest {
    @Test fun seed() = runBlocking {
        val arguments = InstrumentationRegistry.getArguments()
        assumeTrue(arguments.getString("seed") == "true")
        val app = InstrumentationRegistry.getInstrumentation().targetContext.applicationContext as QuackApp
        val url = arguments.getString("url") ?: "http://127.0.0.1:8780/test.m3u"
        app.repository.dao.playlists().forEach { app.repository.dao.deletePlaylist(it.id) }
        val id = app.repository.addPlaylist("Test", url, 24, arguments.getString("epg"))
        app.repository.refreshPlaylist(id)
        // -e license https://...: licensed playback settings, for trying protected test streams.
        arguments.getString("license")?.let { app.repository.setDrm(id, DrmSettings("widevine", it)) }
        runCatching { app.repository.refreshGuide(id) }.onFailure { android.util.Log.i("SEED", "guide failed: ${it.message}") }
        val dao = app.repository.dao
        var after = 0L
        var withId = 0
        while (true) {
            val rows = dao.matchRows(id, after, 2000)
            if (rows.isEmpty()) break
            after = rows.last().id
            withId += rows.count { !it.tvgId.isNullOrEmpty() }
        }
        android.util.Log.i("SEED", "channels=${dao.channelCount(id)} withTvgId=$withId matched=${dao.matchedCount(id)}")
        app.prefs.update { it.copy(playlistId = id) }
    }
}
