package app.quacktv

import android.net.Uri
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
import app.quacktv.data.ResumePoint
import app.quacktv.data.VodView
import app.quacktv.data.idsSql
import app.quacktv.data.rowsSql
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import java.io.File

/** Series: a playlist file here; Xtream against tools/fake_xtream.py (see XtreamImportTest). */
@RunWith(AndroidJUnit4::class)
@OptIn(UnstableApi::class)
class SeriesImportTest {
    private val context = InstrumentationRegistry.getInstrumentation().targetContext
    private val provider = "http://" + (InstrumentationRegistry.getArguments().getString("provider") ?: "127.0.0.1:8795")
    private val films = InstrumentationRegistry.getArguments().getString("films")?.toInt() ?: 3
    private lateinit var db: AppDb
    private lateinit var repo: Repository
    private val file by lazy { File(context.cacheDir, "series.m3u") }

    @Before fun open() {
        context.deleteDatabase("series.db")
        db = Room.databaseBuilder(context, AppDb::class.java, "series.db").build()
        repo = Repository(context, db, (context.applicationContext as QuackApp).http)
    }

    @After fun close() {
        db.close()
        context.deleteDatabase("series.db")
        file.delete()
    }

    private suspend fun rows(q: ChannelQuery) = db.dao().channelRows(rowsSql(q))
    private fun vod(id: Long, view: VodView? = null, show: String? = null, season: Int? = null, search: String = "") =
        ChannelQuery(id, kind = Kind.VOD, view = view, show = show, season = season, search = search)

    @Test fun groupsAPlaylistIntoShowsAndSeasons() = runBlocking {
        fun entry(name: String, n: Int, group: String = "Shows") = "#EXTINF:-1 group-title=\"$group\",$name\nhttp://h/series/$n.mp4\n"
        file.writeText(
            "#EXTM3U\n" + entry("Beta S02E01", 1) + entry("Alpha - S01E02", 2) + entry("Alpha - S01E01", 3, "Other") +
                entry("Beta S01E03", 4) + entry("A Film", 5, "Films") +
                "#EXTINF:-1 group-title=\"News\",Live S01E01\nhttp://h/live/6.ts\n",
        )
        val id = repo.addPlaylist("m", Uri.fromFile(file).toString(), 24, null)
        repo.refreshPlaylist(id)

        assertEquals(listOf("A Film"), rows(vod(id, VodView.FILMS)).map { it.name })
        val shows = rows(vod(id, VodView.SHOWS))
        assertEquals(listOf("Beta", "Alpha"), shows.map { it.name })
        assertEquals(listOf(true, true), shows.map { it.show })
        assertEquals(listOf("Alpha", "Beta"), rows(vod(id, VodView.SHOWS).copy(byName = true)).map { it.name })
        assertEquals(listOf(1, 2), db.dao().seasons(id, "Beta").first())
        assertEquals(listOf("Alpha - S01E01", "Alpha - S01E02"), rows(vod(id, show = "Alpha")).map { it.name })
        assertEquals(listOf("Beta S02E01"), rows(vod(id, show = "Beta", season = 2)).map { it.name })
        // Search finds episodes, whichever tab is open.
        assertEquals(listOf("Beta S02E01", "Beta S01E03"), rows(vod(id, VodView.FILMS, search = "beta")).map { it.name })
        assertEquals(2, db.dao().ids(idsSql(vod(id, show = "Alpha"))).size)
        // A category counts a show once.
        val groups = db.dao().groups(id).first().filter { it.kind == Kind.VOD }
        assertEquals(listOf("Shows" to 2, "Other" to 1, "Films" to 1), groups.map { it.grp to it.count })
        assertEquals(listOf(0 to 2, 0 to 1, 1 to 0), groups.map { it.films to it.shows })
        assertEquals(listOf("Alpha"), rows(vod(id, VodView.SHOWS).copy(filter = Filter.GROUP, group = "Other")).map { it.name })
        assertEquals(listOf("Live S01E01"), rows(ChannelQuery(id, kind = Kind.LIVE)).map { it.name })
        // Everything, as the home screen sees it, is what can be played.
        assertEquals(6, rows(ChannelQuery(id)).size)
    }

    @Test fun fetchesXtreamEpisodesWhenTheShowIsOpenedAndKeepsWhatTheUserUses() = runBlocking {
        val id = repo.addPlaylist("x", "$provider/player_api.php?username=demo&password=demo", 24, null)
        repo.refreshPlaylist(id)
        val shows = rows(vod(id, VodView.SHOWS))
        assertEquals(listOf("The Fake Show", "Empty Show"), shows.map { it.name })
        assertEquals(listOf("300", "301"), shows.map { it.showId })
        // The show itself is never played: not in the films, not in "everything", not in the zap list.
        assertEquals(films, rows(vod(id, VodView.FILMS)).size)
        assertEquals(3 + films, rows(ChannelQuery(id)).size)
        assertEquals(0, rows(vod(id, show = "300")).size)
        // Search finds a show that has not been opened.
        assertEquals(listOf(true), rows(vod(id, search = "fake show")).map { it.show })
        assertEquals(0, db.dao().ids(idsSql(vod(id, search = "fake show").copy(playable = true))).size)

        repo.openShow(id, "300")
        val episodes = rows(vod(id, show = "300"))
        assertEquals(listOf("The Fake Show - S01E01", "The Fake Show - S01E02", "The Fake Show - S02E01"), episodes.map { it.name })
        assertEquals(listOf("Comedy"), episodes.map { it.grp }.distinct())
        assertEquals(listOf(1, 2), db.dao().seasons(id, "300").first())
        // Still one tile for the show.
        assertEquals(2, rows(vod(id, VodView.SHOWS)).size)
        repo.openShow(id, "300")
        assertEquals(3, rows(vod(id, show = "300")).size)
        repo.openShow(id, "301")
        assertEquals(0, rows(vod(id, show = "301")).size)

        // Nothing used: a refresh drops the episodes, to be fetched again on the next visit.
        repo.refreshPlaylist(id)
        assertEquals(0, rows(vod(id, show = "300")).size)

        repo.openShow(id, "300")
        repo.setFavourite(rows(vod(id, show = "300"))[1], true)
        repo.refreshPlaylist(id)
        assertEquals(3, rows(vod(id, show = "300")).size)
        assertEquals(listOf("The Fake Show - S01E02"), rows(ChannelQuery(id, Filter.FAVOURITES)).map { it.name })
        // Watching, or leaving part way through, keeps them too.
        db.dao().removeFavourite(id, rows(vod(id, show = "300"))[1].key)
        db.dao().addHistory(id, rows(vod(id, show = "300"))[0].key)
        repo.refreshPlaylist(id)
        assertEquals(3, rows(vod(id, show = "300")).size)
        db.dao().clearHistory()
        db.dao().insert(ResumePoint(id, rows(vod(id, show = "300"))[2].key, 5000))
        repo.refreshPlaylist(id)
        assertEquals(3, rows(vod(id, show = "300")).size)
    }
}
