package app.quacktv

import android.net.Uri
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
import org.junit.Assume.assumeTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import java.io.File

/** Stored reminders. The alarm, notification and banner are tried by hand (see [seed]). */
@RunWith(AndroidJUnit4::class)
@OptIn(UnstableApi::class)
class ReminderStoreTest {
    private val context = InstrumentationRegistry.getInstrumentation().targetContext
    private val app = context.applicationContext as QuackApp
    private lateinit var db: AppDb
    private lateinit var repo: Repository
    private lateinit var reminders: Reminders
    private val file by lazy { File(context.cacheDir, "reminders.m3u") }

    @Before fun open() {
        context.deleteDatabase("reminders.db")
        db = Room.databaseBuilder(context, AppDb::class.java, "reminders.db").build()
        repo = Repository(context, db, app.http)
        reminders = Reminders(context, db.dao(), app.scope)
    }

    @After fun close() {
        db.close()
        context.deleteDatabase("reminders.db")
        file.delete()
    }

    private suspend fun pending() = db.dao().reminderList()

    @Test fun announcesOnceAndOutlivesARefresh() = runBlocking {
        file.writeText("#EXTM3U\n#EXTINF:-1 tvg-id=\"a\",News\nhttp://h/1.ts\n")
        val id = repo.addPlaylist("m", Uri.fromFile(file).toString(), 24, null)
        repo.refreshPlaylist(id)
        val key = db.dao().matchRows(id, 0, 1).single().key
        val now = System.currentTimeMillis() / 1000
        reminders.add(id, key, now + 3600, "Later")
        reminders.add(id, key, now + 7200, "Latest")
        reminders.add(id, key, now - 3600, "Gone")
        assertEquals(listOf("Later", "Latest"), pending().map { it.title })
        assertEquals(listOf("News"), pending().map { it.channel }.distinct())

        repo.refreshPlaylist(id)
        assertEquals(listOf("News", "News"), pending().map { it.channel })

        reminders.foreground.value = true
        // Not due yet, then due: announced, removed, and not again.
        reminders.fire(early = false, now = now + 3000)
        assertEquals(2, pending().size)
        reminders.fire(early = false, now = now + 3540)
        reminders.fire(early = false, now = now + 3540)
        assertEquals(listOf("Later"), reminders.banners.value.map { it.title })
        assertEquals(listOf("Latest"), pending().map { it.title })

        // It was announced for real; take that back.
        reminders.banners.value.forEach { reminders.dismiss(it.notificationId) }

        reminders.remove(id, key, now + 7200)
        assertEquals(0, pending().size)
        reminders.add(id, key, now + 3600, "With the playlist")
        db.dao().deletePlaylist(id)
        assertEquals(0, pending().size)
    }

    /** Not a test: a reminder in the installed app, -e remind SECONDS_FROM_NOW, for the first channel. */
    @Test fun seed() = runBlocking {
        val seconds = InstrumentationRegistry.getArguments().getString("remind")?.toLong()
        assumeTrue(seconds != null)
        val dao = app.repository.dao
        val playlist = dao.playlists().first().id
        val channel = dao.matchRows(playlist, 0, 1).single()
        app.reminders.add(playlist, channel.key, System.currentTimeMillis() / 1000 + seconds!!, "Seeded programme")
    }
}
