package app.quacktv

import androidx.room.Room
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import app.quacktv.core.Kind
import app.quacktv.data.AppDb
import app.quacktv.data.Backup
import app.quacktv.data.Channel
import app.quacktv.data.Repository
import kotlinx.coroutines.runBlocking
import okhttp3.OkHttpClient
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Test
import org.junit.runner.RunWith

/** Renaming and moving categories and channels, and reading a backup made by the desktop app. In memory. */
@RunWith(AndroidJUnit4::class)
class CategoryEditTest {
    private val context = InstrumentationRegistry.getInstrumentation().targetContext
    private val db = Room.inMemoryDatabaseBuilder(context, AppDb::class.java).build()
    private val repo = Repository(context, db, OkHttpClient())

    @After fun close() = db.close()

    private suspend fun playlist(): Long {
        val id = repo.addPlaylist("A", "https://host.example/a.m3u", 0, null)
        db.dao().insertChannels(
            listOf("one" to "News", "two" to "News", "three" to "Sport").map { (key, group) ->
                Channel(playlistId = id, key = key, name = key, search = key, grp = group, url = "https://host.example/$key",
                    tvgId = null, tvgName = null, logo = null, number = 1, shift = 0.0, userAgent = null, referrer = null, headers = null)
            },
        )
        return id
    }

    private suspend fun shown(id: Long) = listOf("one", "two", "three").map { key ->
        db.dao().channel(db.dao().channelId(id, key)!!)!!.let { "${it.grp}/${it.kind}" }
    }

    @Test fun editsApplyAndCanBeUndone() = runBlocking {
        val id = playlist()

        repo.renameGroup(id, "News", "Pond")
        assertEquals(listOf("Pond/${Kind.LIVE}", "Pond/${Kind.LIVE}", "Sport/${Kind.LIVE}"), shown(id))
        repo.setGroupKind(id, "Pond", Kind.VOD)
        repo.moveChannel(id, "three", "Pond")
        repo.setChannelKind(id, "one", Kind.RADIO)
        assertEquals(listOf("Pond/${Kind.RADIO}", "Pond/${Kind.VOD}", "Pond/${Kind.LIVE}"), shown(id))

        repo.resetChannel(id, "three")
        assertEquals("Sport/${Kind.LIVE}", shown(id)[2])
        repo.resetCategories(id)
        assertEquals(listOf("News/${Kind.LIVE}", "News/${Kind.LIVE}", "Sport/${Kind.LIVE}"), shown(id))
    }

    @Test fun readsABackupFromTheDesktopApp() = runBlocking {
        val desktop = """{"version":1,"playlists":[{"name":"PC","source":"https://pc.example/p.m3u","favourites":["ABCDEF"],
            "hidden":["0A0B"],"channelEdits":[{"source":"ABCDEF","name":"Mine","kind":null}],
            "groupEdits":[{"source":"News","name":"Pond","kind":1}]}],"settings":{}}"""

        assertEquals(1, Backup.import(repo, (context.applicationContext as QuackApp).prefs, desktop).added)

        val id = db.dao().playlists().single().id
        assertEquals(listOf("abcdef"), db.dao().favourites(id).map { it.key })
        assertEquals(listOf("0a0b"), db.dao().hidden(id).map { it.key })
        assertEquals("abcdef", db.dao().channelEdits(id).single().key)
        assertEquals("Pond", db.dao().groupEdits(id).single().name)
    }
}
