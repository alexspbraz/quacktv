package app.quacktv

import androidx.room.testing.MigrationTestHelper
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import app.quacktv.data.AppDb
import app.quacktv.data.MIGRATION_3_4
import app.quacktv.data.MIGRATION_4_5
import org.junit.Assert.assertEquals
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith

@RunWith(AndroidJUnit4::class)
class MigrationTest {
    @get:Rule val helper = MigrationTestHelper(InstrumentationRegistry.getInstrumentation(), AppDb::class.java)

    @Test fun from3to4KeepsWhatTheUserHas() {
        helper.createDatabase("migration.db", 3).use { db ->
            db.execSQL("INSERT INTO playlist(id, name, source, refreshHours, refreshed, epgHours, epgUpdated) VALUES(1, 'p', 'sealed', 24, 5, 12, 7)")
            val channel = "INSERT INTO channel(id, playlistId, `key`, name, search, grp, url, number, shift, kind, sourceGrp, detectedKind) VALUES"
            db.execSQL("$channel(1, 1, 'a', 'News', 'news', 'g', 'http://h/1.ts', 1, 0, 0, 'g', 0)")
            db.execSQL("$channel(2, 1, 'b', 'The Show S01E02', 'the show s01e02', 'g', 'http://h/2.mp4', 2, 0, 1, 'g', 1)")
            db.execSQL("INSERT INTO favourite(playlistId, `key`, position) VALUES(1, 'a', 0)")
            db.execSQL("INSERT INTO epg_channel(playlistId, xmltvId, names) VALUES(1, 'x', 'X')")
            db.execSQL("INSERT INTO programme(playlistId, channel, start, stop, title, search) VALUES(1, 'x', 1, 2, 't', 't')")
        }
        // Validates the result against the exported schema of version 4.
        helper.runMigrationsAndValidate("migration.db", 4, true, MIGRATION_3_4).use { db ->
            fun one(sql: String) = db.query(sql).use { it.moveToFirst(); it.getString(0) }
            assertEquals("1", one("SELECT COUNT(*) FROM favourite"))
            assertEquals("2", one("SELECT COUNT(*) FROM channel"))
            assertEquals("1", one("SELECT COUNT(*) FROM programme WHERE source = ''"))
            assertEquals("1", one("SELECT COUNT(*) FROM epg_channel WHERE source = ''"))
            assertEquals("0", one("SELECT season + episode FROM channel WHERE id = 1"))
            assertEquals("0", one("SELECT COUNT(*) FROM reminder"))
        }
    }

    @Test fun version4To5AddsTheDrmColumnAndKeepsPlaylists() {
        helper.createDatabase("drm.db", 4).use { db ->
            db.execSQL("INSERT INTO playlist(id, name, source, refreshHours, refreshed, epgHours, epgUpdated) VALUES(1, 'p', 's', 24, 0, 12, 0)")
        }
        helper.runMigrationsAndValidate("drm.db", 5, true, MIGRATION_4_5).use { db ->
            db.query("SELECT name, drm FROM playlist").use {
                it.moveToFirst()
                assertEquals("p", it.getString(0))
                assertEquals(true, it.isNull(1))
            }
        }
    }
}
