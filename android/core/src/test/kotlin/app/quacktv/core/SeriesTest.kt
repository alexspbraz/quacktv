package app.quacktv.core

import org.json.JSONArray
import org.junit.Assert.assertEquals
import org.junit.Test
import java.io.File

class SeriesTest {
    // Shared with the desktop apps: both must group the same way.
    @Test fun readsTheSharedExamples() {
        val cases = JSONArray(File("../../shared/testdata/episode-names.json").readText())
        for (i in 0 until cases.length()) {
            val case = cases.getJSONObject(i)
            val name = case.getString("name")
            val expected = if (case.isNull("show")) null else EpisodeName(case.getString("show"), case.getInt("season"), case.getInt("episode"))
            assertEquals(name, expected, episodeOf(name))
        }
    }

    @Test fun onlyFilmsAreGroupedFromAPlaylist() {
        val list = """
            #EXTM3U
            #EXTINF:-1,The Show S01E02
            http://h/series/1.mkv
            #EXTINF:-1,The Show S01E03
            http://h/live/3.ts
            #EXTINF:-1 radio="true",The Show S01E04
            http://h/4.mp3
            #EXTINF:-1,A Film
            http://h/movie/5.mp4
        """.trimIndent()
        val entries = M3uParser(UrlSource.REMOTE_PLAYLIST).parse(list.byteInputStream()).toList()
        assertEquals(listOf("The Show", null, null, null), entries.map { it.series })
        assertEquals(listOf(1, 0, 0, 0), entries.map { it.season })
        assertEquals(listOf(2, 0, 0, 0), entries.map { it.episode })
    }
}
