package app.quacktv.data

import androidx.paging.PagingSource
import androidx.room.ColumnInfo
import androidx.room.Dao
import androidx.room.migration.Migration
import androidx.sqlite.db.SupportSQLiteDatabase
import androidx.room.Database
import androidx.room.Entity
import androidx.room.ForeignKey
import androidx.room.Index
import androidx.room.Insert
import androidx.room.OnConflictStrategy
import androidx.room.PrimaryKey
import androidx.room.Query
import androidx.room.RawQuery
import androidx.room.RoomDatabase
import androidx.room.Update
import androidx.sqlite.db.SupportSQLiteQuery
import app.quacktv.core.Kind
import app.quacktv.core.kindOf
import kotlinx.coroutines.flow.Flow

@Entity(tableName = "playlist")
data class Playlist(
    @PrimaryKey(autoGenerate = true) val id: Long = 0,
    val name: String,
    /** Sealed with the device key: addresses often carry the account password. */
    val source: String,
    val refreshHours: Int = 24,
    val refreshed: Long = 0,
    /** Guide address advertised by the playlist, sealed. */
    val epgUrl: String? = null,
    /** Guide address typed by the user, sealed; wins over [epgUrl]. */
    val epgOverride: String? = null,
    val epgHours: Int = 12,
    val epgEtag: String? = null,
    val epgModified: String? = null,
    val epgUpdated: Long = 0,
    /** Licensed playback settings the user typed ([app.quacktv.core.DrmSettings] as JSON), sealed. */
    val drm: String? = null,
)

private const val PLAYLIST = "playlist_id"

@Entity(
    tableName = "channel",
    indices = [Index("playlistId", "grp"), Index("playlistId", "key"), Index("playlistId", "number"), Index("playlistId", "series")],
    foreignKeys = [ForeignKey(Playlist::class, ["id"], ["playlistId"], onDelete = ForeignKey.CASCADE)],
)
data class Channel(
    @PrimaryKey(autoGenerate = true) val id: Long = 0,
    val playlistId: Long,
    /** Stable across refreshes, so favourites and mappings survive a re-import. */
    val key: String,
    val name: String,
    val search: String,
    val grp: String,
    val url: String,
    val tvgId: String?,
    val tvgName: String?,
    val logo: String?,
    val number: Int,
    val shift: Double,
    val userAgent: String?,
    val referrer: String?,
    val headers: String?,
    @ColumnInfo(defaultValue = "0") val kind: Int = Kind.LIVE,
    /** What the playlist itself says; [grp] and [kind] are what is shown, after the user's edits. */
    @ColumnInfo(defaultValue = "''") val sourceGrp: String = grp,
    @ColumnInfo(defaultValue = "0") val detectedKind: Int = kind,
    /** The show an episode belongs to (also set on an Xtream show's own row). */
    val series: String? = null,
    @ColumnInfo(defaultValue = "0") val season: Int = 0,
    @ColumnInfo(defaultValue = "0") val episode: Int = 0,
    /** The provider's id of the show, for Xtream: two shows may share a name. */
    val showId: String? = null,
)

/** Version 2 separates films and radio. Existing rows are sorted by address and category until the next refresh. */
val MIGRATION_1_2 = object : Migration(1, 2) {
    override fun migrate(db: SupportSQLiteDatabase) {
        db.execSQL("ALTER TABLE channel ADD COLUMN kind INTEGER NOT NULL DEFAULT 0")
        val changes = ArrayList<Pair<Long, Int>>()
        db.query("SELECT id, url, grp FROM channel").use { rows ->
            while (rows.moveToNext()) {
                val kind = kindOf(rows.getString(1), group = rows.getString(2))
                if (kind != Kind.LIVE) changes.add(rows.getLong(0) to kind)
            }
        }
        for ((id, kind) in changes) db.execSQL("UPDATE channel SET kind = $kind WHERE id = $id")
        db.execSQL(
            "CREATE TABLE IF NOT EXISTS resume_point (playlistId INTEGER NOT NULL, `key` TEXT NOT NULL, positionMs INTEGER NOT NULL, " +
                "PRIMARY KEY(playlistId, `key`), FOREIGN KEY(playlistId) REFERENCES playlist(id) ON UPDATE NO ACTION ON DELETE CASCADE)",
        )
    }
}

/** Version 3 lets the user rename and move categories and channels. */
val MIGRATION_2_3 = object : Migration(2, 3) {
    override fun migrate(db: SupportSQLiteDatabase) {
        db.execSQL("ALTER TABLE channel ADD COLUMN sourceGrp TEXT NOT NULL DEFAULT ''")
        db.execSQL("ALTER TABLE channel ADD COLUMN detectedKind INTEGER NOT NULL DEFAULT 0")
        db.execSQL("UPDATE channel SET sourceGrp = grp, detectedKind = kind")
        db.execSQL(
            "CREATE TABLE IF NOT EXISTS group_edit (playlistId INTEGER NOT NULL, sourceGrp TEXT NOT NULL, name TEXT, kind INTEGER, " +
                "PRIMARY KEY(playlistId, sourceGrp), FOREIGN KEY(playlistId) REFERENCES playlist(id) ON UPDATE NO ACTION ON DELETE CASCADE)",
        )
        db.execSQL(
            "CREATE TABLE IF NOT EXISTS channel_edit (playlistId INTEGER NOT NULL, `key` TEXT NOT NULL, grp TEXT, kind INTEGER, " +
                "PRIMARY KEY(playlistId, `key`), FOREIGN KEY(playlistId) REFERENCES playlist(id) ON UPDATE NO ACTION ON DELETE CASCADE)",
        )
    }
}

/** Version 5: licensed playback settings of a playlist. */
val MIGRATION_4_5 = object : Migration(4, 5) {
    override fun migrate(db: SupportSQLiteDatabase) {
        db.execSQL("ALTER TABLE playlist ADD COLUMN drm TEXT")
    }
}

/** Version 4: several guides per playlist, series and reminders. */
val MIGRATION_3_4 = object : Migration(3, 4) {
    override fun migrate(db: SupportSQLiteDatabase) {
        db.execSQL("ALTER TABLE channel ADD COLUMN series TEXT")
        db.execSQL("ALTER TABLE channel ADD COLUMN season INTEGER NOT NULL DEFAULT 0")
        db.execSQL("ALTER TABLE channel ADD COLUMN episode INTEGER NOT NULL DEFAULT 0")
        db.execSQL("ALTER TABLE channel ADD COLUMN showId TEXT")
        db.execSQL("CREATE INDEX IF NOT EXISTS index_channel_playlistId_series ON channel (playlistId, series)")
        // Which guide each row came from. Rows from before have none and are replaced by the next guide download.
        db.execSQL("ALTER TABLE programme ADD COLUMN source TEXT NOT NULL DEFAULT ''")
        db.execSQL("ALTER TABLE epg_channel ADD COLUMN source TEXT NOT NULL DEFAULT ''")
        db.execSQL(
            "CREATE TABLE IF NOT EXISTS guide_source (playlistId INTEGER NOT NULL, sourceKey TEXT NOT NULL, etag TEXT, modified TEXT, " +
                "PRIMARY KEY(playlistId, sourceKey), FOREIGN KEY(playlistId) REFERENCES playlist(id) ON UPDATE NO ACTION ON DELETE CASCADE)",
        )
        db.execSQL(
            "CREATE TABLE IF NOT EXISTS reminder (playlistId INTEGER NOT NULL, `key` TEXT NOT NULL, start INTEGER NOT NULL, title TEXT NOT NULL, " +
                "PRIMARY KEY(playlistId, `key`, start), FOREIGN KEY(playlistId) REFERENCES playlist(id) ON UPDATE NO ACTION ON DELETE CASCADE)",
        )
    }
}

/** HTTP validators of one guide address. [sourceKey] is a hash: addresses carry passwords. */
@Entity(tableName = "guide_source", primaryKeys = ["playlistId", "sourceKey"],
    foreignKeys = [ForeignKey(Playlist::class, ["id"], ["playlistId"], onDelete = ForeignKey.CASCADE)])
data class GuideSource(val playlistId: Long, val sourceKey: String, val etag: String?, val modified: String?)

/** [start] is the programme's start as shown (UTC seconds, corrections applied). */
@Entity(tableName = "reminder", primaryKeys = ["playlistId", "key", "start"],
    foreignKeys = [ForeignKey(Playlist::class, ["id"], ["playlistId"], onDelete = ForeignKey.CASCADE)])
data class Reminder(val playlistId: Long, val key: String, val start: Long, val title: String)

/** A reminder with what its channel is called and numbered now; both change on a refresh. */
data class PendingReminder(val playlistId: Long, val key: String, val start: Long, val title: String, val channel: String?)

private const val REMINDERS = """SELECT r.playlistId, r.`key`, r.start, r.title,
    (SELECT c.name FROM channel c WHERE c.playlistId = r.playlistId AND c.`key` = r.`key` LIMIT 1) AS channel
    FROM reminder r ORDER BY r.start, r.title"""

/** A renamed or moved category, by the name the playlist gives it. */
@Entity(tableName = "group_edit", primaryKeys = ["playlistId", "sourceGrp"],
    foreignKeys = [ForeignKey(Playlist::class, ["id"], ["playlistId"], onDelete = ForeignKey.CASCADE)])
data class GroupEdit(val playlistId: Long, val sourceGrp: String, val name: String?, val kind: Int?)

/** A channel moved on its own; it wins over its category's edit. */
@Entity(tableName = "channel_edit", primaryKeys = ["playlistId", "key"],
    foreignKeys = [ForeignKey(Playlist::class, ["id"], ["playlistId"], onDelete = ForeignKey.CASCADE)])
data class ChannelEdit(val playlistId: Long, val key: String, val grp: String?, val kind: Int?)

@Entity(tableName = "favourite", primaryKeys = ["playlistId", "key"],
    foreignKeys = [ForeignKey(Playlist::class, ["id"], ["playlistId"], onDelete = ForeignKey.CASCADE)])
data class Favourite(val playlistId: Long, val key: String, val position: Long)

@Entity(tableName = "hidden", primaryKeys = ["playlistId", "key"],
    foreignKeys = [ForeignKey(Playlist::class, ["id"], ["playlistId"], onDelete = ForeignKey.CASCADE)])
data class Hidden(val playlistId: Long, val key: String)

@Entity(tableName = "hidden_group", primaryKeys = ["playlistId", "grp"],
    foreignKeys = [ForeignKey(Playlist::class, ["id"], ["playlistId"], onDelete = ForeignKey.CASCADE)])
data class HiddenGroup(val playlistId: Long, val grp: String)

@Entity(tableName = "history", primaryKeys = ["playlistId", "key"],
    foreignKeys = [ForeignKey(Playlist::class, ["id"], ["playlistId"], onDelete = ForeignKey.CASCADE)])
data class History(val playlistId: Long, val key: String, val watched: Long)

@Entity(tableName = "epg_channel", primaryKeys = ["playlistId", "xmltvId"],
    foreignKeys = [ForeignKey(Playlist::class, ["id"], ["playlistId"], onDelete = ForeignKey.CASCADE)])
data class GuideChannel(
    val playlistId: Long, val xmltvId: String, val names: String, val icon: String?,
    @ColumnInfo(defaultValue = "''") val source: String = "",
)

@Entity(
    tableName = "programme",
    indices = [Index("playlistId", "channel", "start"), Index("playlistId", "start")],
    foreignKeys = [ForeignKey(Playlist::class, ["id"], ["playlistId"], onDelete = ForeignKey.CASCADE)],
)
data class Airing(
    @PrimaryKey(autoGenerate = true) val id: Long = 0,
    val playlistId: Long,
    val channel: String,
    /** UTC Unix seconds. */
    val start: Long,
    val stop: Long,
    val title: String,
    val search: String,
    val subTitle: String?,
    val description: String?,
    val category: String?,
    val episode: String?,
    @ColumnInfo(defaultValue = "''") val source: String = "",
)

/** xmltvId "" means the user chose "no guide"; manual rows survive re-matching. */
@Entity(tableName = "epg_map", primaryKeys = ["playlistId", "key"], indices = [Index("playlistId", "xmltvId")],
    foreignKeys = [ForeignKey(Playlist::class, ["id"], ["playlistId"], onDelete = ForeignKey.CASCADE)])
data class EpgMap(val playlistId: Long, val key: String, val xmltvId: String, val manual: Boolean)

/** How far into a film the user got; kept across refreshes like favourites. */
@Entity(tableName = "resume_point", primaryKeys = ["playlistId", "key"],
    foreignKeys = [ForeignKey(Playlist::class, ["id"], ["playlistId"], onDelete = ForeignKey.CASCADE)])
data class ResumePoint(val playlistId: Long, val key: String, val positionMs: Long)

/** What lists show; the stream address is only read when a channel is played. */
data class ChannelRow(
    val id: Long,
    val playlistId: Long,
    val key: String,
    val name: String,
    val grp: String,
    val logo: String?,
    val number: Int,
    val shift: Double,
    val favourite: Boolean,
    val hidden: Boolean,
    val epgId: String?,
    val kind: Int,
    val series: String? = null,
    val showId: String? = null,
    val season: Int = 0,
    /** A tile that opens a show; it cannot be played. */
    val show: Boolean = false,
) {
    /** What tells one show from another: Xtream's id, else the name. */
    val showKey get() = showId ?: series
}

/** [count] counts a show once; [films] and [shows] are its two halves. */
data class GroupInfo(val grp: String, val count: Int, val hidden: Boolean, val kind: Int, val films: Int, val shows: Int)
data class MatchRow(val id: Long, val key: String, val tvgId: String?, val tvgName: String?, val name: String)
data class SearchHit(
    val channelId: Long,
    val channelName: String,
    val start: Long,
    val stop: Long,
    val title: String,
)

@Dao
interface LibraryDao {
    // Playlists
    @Query("SELECT * FROM playlist ORDER BY id") fun playlistsFlow(): Flow<List<Playlist>>
    @Query("SELECT * FROM playlist ORDER BY id") suspend fun playlists(): List<Playlist>
    @Query("SELECT * FROM playlist WHERE id = :id") suspend fun playlist(id: Long): Playlist?
    @Insert suspend fun insert(playlist: Playlist): Long
    @Update suspend fun update(playlist: Playlist)
    @Query("DELETE FROM playlist WHERE id = :id") suspend fun deletePlaylist(id: Long)

    // Channels
    @Insert suspend fun insertChannels(channels: List<Channel>)
    @Query("DELETE FROM channel WHERE playlistId = :playlistId") suspend fun deleteChannels(playlistId: Long)
    @Query("SELECT * FROM channel WHERE id = :id") suspend fun channel(id: Long): Channel?
    @Query("SELECT id FROM channel WHERE playlistId = :playlistId AND `key` = :key LIMIT 1")
    suspend fun channelId(playlistId: Long, key: String): Long?
    // Xtream episodes are numbered within their show, and a show's own row cannot be played.
    @Query("""SELECT id FROM channel WHERE playlistId = :playlistId AND number = :number AND kind = :kind AND url <> '' AND showId IS NULL
        ORDER BY id LIMIT 1""")
    suspend fun channelByNumber(playlistId: Long, number: Int, kind: Int): Long?

    // Series. :show is the show's key (see ChannelRow.showKey).
    @Query("""SELECT DISTINCT season FROM channel WHERE playlistId = :playlistId AND kind = 1 AND series IS NOT NULL
        AND IFNULL(showId, series) = :show AND url <> '' ORDER BY season""")
    fun seasons(playlistId: Long, show: String): Flow<List<Int>>
    @Query("SELECT * FROM channel WHERE playlistId = :playlistId AND showId = :showId AND url = '' LIMIT 1")
    suspend fun showRow(playlistId: Long, showId: String): Channel?
    @Query("SELECT * FROM channel WHERE playlistId = :playlistId AND showId = :showId AND url <> '' ORDER BY id")
    suspend fun episodes(playlistId: Long, showId: String): List<Channel>
    /** Shows with a favourite, history or resume point: their episodes are fetched again on a refresh. */
    @Query("""SELECT DISTINCT c.showId FROM channel c WHERE c.playlistId = :playlistId AND c.showId IS NOT NULL AND c.url <> '' AND (
        EXISTS(SELECT 1 FROM favourite f WHERE f.playlistId = c.playlistId AND f.`key` = c.`key`)
        OR EXISTS(SELECT 1 FROM history h WHERE h.playlistId = c.playlistId AND h.`key` = c.`key`)
        OR EXISTS(SELECT 1 FROM resume_point r WHERE r.playlistId = c.playlistId AND r.`key` = c.`key`))""")
    suspend fun usedShows(playlistId: Long): List<String>

    /** Which sections have something to show. */
    @Query("""SELECT DISTINCT c.kind FROM channel c WHERE c.playlistId = :playlistId
        AND NOT EXISTS(SELECT 1 FROM hidden h WHERE h.playlistId = c.playlistId AND h.`key` = c.`key`)
        AND NOT EXISTS(SELECT 1 FROM hidden_group g WHERE g.playlistId = c.playlistId AND g.grp = c.grp)""")
    fun kinds(playlistId: Long): Flow<List<Int>>
    @Query("SELECT COUNT(*) FROM channel WHERE playlistId = :playlistId") suspend fun channelCount(playlistId: Long): Int

    @RawQuery(observedEntities = [Channel::class, Favourite::class, Hidden::class, HiddenGroup::class, History::class, EpgMap::class])
    fun pagedChannels(query: SupportSQLiteQuery): PagingSource<Int, ChannelRow>
    @RawQuery suspend fun channelRows(query: SupportSQLiteQuery): List<ChannelRow>
    @RawQuery suspend fun ids(query: SupportSQLiteQuery): List<Long>

    @Query("""
        SELECT c.grp AS grp, g.grp IS NOT NULL AS hidden, c.kind AS kind,
            CASE WHEN c.kind = 1 THEN COUNT(CASE WHEN c.series IS NULL THEN 1 END)
                + COUNT(DISTINCT CASE WHEN c.series IS NOT NULL THEN IFNULL(c.showId, c.series) END) ELSE COUNT(*) END AS count,
            CASE WHEN c.kind = 1 THEN COUNT(CASE WHEN c.series IS NULL THEN 1 END) ELSE COUNT(*) END AS films,
            CASE WHEN c.kind = 1 THEN COUNT(DISTINCT CASE WHEN c.series IS NOT NULL THEN IFNULL(c.showId, c.series) END) ELSE 0 END AS shows
        FROM channel c
        LEFT JOIN hidden_group g ON g.playlistId = c.playlistId AND g.grp = c.grp
        WHERE c.playlistId = :playlistId AND c.grp <> '' GROUP BY c.kind, c.grp ORDER BY c.kind, MIN(c.id)""")
    // shortcut: hiding is by name, so a category found in two sections is hidden in both.
    fun groups(playlistId: Long): Flow<List<GroupInfo>>

    // Favourites, hidden items, history
    @Insert(onConflict = OnConflictStrategy.REPLACE) suspend fun insert(item: Favourite)
    @Query("DELETE FROM favourite WHERE playlistId = :playlistId AND `key` = :key") suspend fun removeFavourite(playlistId: Long, key: String)
    @Query("SELECT * FROM favourite WHERE playlistId = :playlistId ORDER BY position") suspend fun favourites(playlistId: Long): List<Favourite>
    @Insert(onConflict = OnConflictStrategy.REPLACE) suspend fun insert(item: Hidden)
    @Query("DELETE FROM hidden WHERE playlistId = :playlistId AND `key` = :key") suspend fun unhide(playlistId: Long, key: String)
    @Query("SELECT * FROM hidden WHERE playlistId = :playlistId") suspend fun hidden(playlistId: Long): List<Hidden>
    @Insert(onConflict = OnConflictStrategy.REPLACE) suspend fun insert(item: HiddenGroup)
    @Query("DELETE FROM hidden_group WHERE playlistId = :playlistId AND grp = :grp") suspend fun unhideGroup(playlistId: Long, grp: String)
    @Query("SELECT * FROM hidden_group WHERE playlistId = :playlistId") suspend fun hiddenGroups(playlistId: Long): List<HiddenGroup>
    // A counter rather than a clock: two channels watched in the same instant still order correctly.
    @Query("""INSERT OR REPLACE INTO history(playlistId, `key`, watched)
        VALUES(:playlistId, :key, (SELECT IFNULL(MAX(watched), 0) + 1 FROM history))""")
    suspend fun addHistory(playlistId: Long, key: String)
    @Query("DELETE FROM history") suspend fun clearHistory()

    @Insert(onConflict = OnConflictStrategy.REPLACE) suspend fun insert(item: ResumePoint)
    @Query("SELECT positionMs FROM resume_point WHERE playlistId = :playlistId AND `key` = :key")
    suspend fun resumePosition(playlistId: Long, key: String): Long?
    @Query("DELETE FROM resume_point WHERE playlistId = :playlistId AND `key` = :key") suspend fun clearResume(playlistId: Long, key: String)
    @Query("DELETE FROM resume_point") suspend fun clearAllResume()

    // Category edits. Correlated subqueries rather than UPDATE ... FROM, which older Android versions lack.
    @Query("UPDATE channel SET grp = sourceGrp, kind = detectedKind WHERE playlistId = :playlistId AND (grp <> sourceGrp OR kind <> detectedKind)")
    suspend fun clearApplied(playlistId: Long)

    @Query("""UPDATE channel SET
        grp = IFNULL((SELECT name FROM group_edit e WHERE e.playlistId = channel.playlistId AND e.sourceGrp = channel.sourceGrp), grp),
        kind = IFNULL((SELECT e.kind FROM group_edit e WHERE e.playlistId = channel.playlistId AND e.sourceGrp = channel.sourceGrp), kind)
        WHERE playlistId = :playlistId AND sourceGrp IN (SELECT sourceGrp FROM group_edit WHERE playlistId = :playlistId)""")
    suspend fun applyGroupEdits(playlistId: Long)

    @Query("""UPDATE channel SET
        grp = IFNULL((SELECT e.grp FROM channel_edit e WHERE e.playlistId = channel.playlistId AND e.`key` = channel.`key`), grp),
        kind = IFNULL((SELECT e.kind FROM channel_edit e WHERE e.playlistId = channel.playlistId AND e.`key` = channel.`key`), kind)
        WHERE playlistId = :playlistId AND `key` IN (SELECT `key` FROM channel_edit WHERE playlistId = :playlistId)""")
    suspend fun applyChannelEdits(playlistId: Long)

    /** The playlist's own names of the categories now shown as [grp], leaving out channels moved there one by one. */
    @Query("""SELECT DISTINCT c.sourceGrp FROM channel c WHERE c.playlistId = :playlistId AND c.grp = :grp
        AND NOT EXISTS(SELECT 1 FROM channel_edit x WHERE x.playlistId = c.playlistId AND x.`key` = c.`key` AND x.grp IS NOT NULL)""")
    suspend fun sourcesOf(playlistId: Long, grp: String): List<String>

    @Query("SELECT * FROM group_edit WHERE playlistId = :playlistId") suspend fun groupEdits(playlistId: Long): List<GroupEdit>
    @Query("SELECT * FROM channel_edit WHERE playlistId = :playlistId") suspend fun channelEdits(playlistId: Long): List<ChannelEdit>
    @Query("SELECT * FROM channel_edit WHERE playlistId = :playlistId AND `key` = :key") suspend fun channelEdit(playlistId: Long, key: String): ChannelEdit?
    @Insert(onConflict = OnConflictStrategy.REPLACE) suspend fun insert(item: GroupEdit)
    @Insert(onConflict = OnConflictStrategy.REPLACE) suspend fun insert(item: ChannelEdit)
    @Query("UPDATE channel_edit SET grp = :newName WHERE playlistId = :playlistId AND grp = :grp") suspend fun renameInChannelEdits(playlistId: Long, grp: String, newName: String)
    @Query("UPDATE channel_edit SET kind = :kind WHERE playlistId = :playlistId AND grp = :grp") suspend fun moveInChannelEdits(playlistId: Long, grp: String, kind: Int)
    @Query("""UPDATE channel_edit SET kind = NULL WHERE playlistId = :playlistId
        AND `key` IN (SELECT `key` FROM channel WHERE playlistId = :playlistId AND grp = :grp)""")
    suspend fun clearChannelKinds(playlistId: Long, grp: String)
    @Query("SELECT COUNT(*) FROM channel WHERE playlistId = :playlistId AND grp = :grp") suspend fun channelsIn(playlistId: Long, grp: String): Int
    @Query("UPDATE OR IGNORE hidden_group SET grp = :newName WHERE playlistId = :playlistId AND grp = :grp") suspend fun renameHiddenGroup(playlistId: Long, grp: String, newName: String)
    @Query("DELETE FROM channel_edit WHERE playlistId = :playlistId AND `key` = :key") suspend fun deleteChannelEdit(playlistId: Long, key: String)
    @Query("DELETE FROM group_edit WHERE playlistId = :playlistId") suspend fun deleteGroupEdits(playlistId: Long)
    @Query("DELETE FROM channel_edit WHERE playlistId = :playlistId") suspend fun deleteChannelEdits(playlistId: Long)

    // Reminders
    @Insert(onConflict = OnConflictStrategy.REPLACE) suspend fun insert(item: Reminder)
    @Query(REMINDERS) fun reminders(): Flow<List<PendingReminder>>
    @Query(REMINDERS) suspend fun reminderList(): List<PendingReminder>
    /** @return 0 when it was already gone. */
    @Query("DELETE FROM reminder WHERE playlistId = :playlistId AND `key` = :key AND start = :start")
    suspend fun deleteReminder(playlistId: Long, key: String, start: Long): Int
    @Query("DELETE FROM reminder WHERE start < :before") suspend fun deletePastReminders(before: Long)

    // Guide
    @Insert(onConflict = OnConflictStrategy.REPLACE) suspend fun insertGuideChannels(items: List<GuideChannel>)
    @Insert suspend fun insertAirings(items: List<Airing>)
    @Query("DELETE FROM epg_channel WHERE playlistId = :playlistId AND source = :source") suspend fun deleteGuideChannels(playlistId: Long, source: String)
    @Query("DELETE FROM programme WHERE playlistId = :playlistId AND source = :source") suspend fun deleteAirings(playlistId: Long, source: String)
    @Query("SELECT DISTINCT channel FROM programme WHERE playlistId = :playlistId AND source = :source") suspend fun airingIds(playlistId: Long, source: String): List<String>
    @Query("SELECT xmltvId FROM epg_channel WHERE playlistId = :playlistId AND source = :source") suspend fun guideChannelIds(playlistId: Long, source: String): List<String>
    @Query("DELETE FROM programme WHERE playlistId = :playlistId AND source = :source AND channel IN (:ids)")
    suspend fun deleteAiringsOf(playlistId: Long, source: String, ids: List<String>)
    @Query("DELETE FROM epg_channel WHERE playlistId = :playlistId AND source = :source AND xmltvId IN (:ids)")
    suspend fun deleteGuideChannelsOf(playlistId: Long, source: String, ids: List<String>)
    @Query("DELETE FROM programme WHERE playlistId = :playlistId AND source NOT IN (:keep)") suspend fun deleteOtherAirings(playlistId: Long, keep: List<String>): Int
    @Query("DELETE FROM epg_channel WHERE playlistId = :playlistId AND source NOT IN (:keep)") suspend fun deleteOtherGuideChannels(playlistId: Long, keep: List<String>): Int
    @Query("SELECT * FROM guide_source WHERE playlistId = :playlistId AND sourceKey = :sourceKey") suspend fun guideValidators(playlistId: Long, sourceKey: String): GuideSource?
    @Insert(onConflict = OnConflictStrategy.REPLACE) suspend fun insert(item: GuideSource)
    @Query("DELETE FROM guide_source WHERE playlistId = :playlistId") suspend fun deleteGuideValidators(playlistId: Long)
    @Query("DELETE FROM programme WHERE stop < :before") suspend fun deleteOldAirings(before: Long)

    // No stop time: it lasts until the next programme starts, or an hour.
    @Query("""UPDATE programme SET stop = COALESCE((SELECT MIN(n.start) FROM programme n
        WHERE n.playlistId = programme.playlistId AND n.channel = programme.channel AND n.start > programme.start), start + 3600)
        WHERE playlistId = :playlistId AND stop = 0""")
    suspend fun fillStops(playlistId: Long)

    @Query("SELECT * FROM epg_channel WHERE playlistId = :playlistId ORDER BY names COLLATE NOCASE")
    suspend fun guideChannels(playlistId: Long): List<GuideChannel>

    @Query("""SELECT * FROM programme WHERE playlistId = :playlistId AND channel = :channel AND stop > :from AND start < :to
        ORDER BY start LIMIT :limit""")
    suspend fun schedule(playlistId: Long, channel: String, from: Long, to: Long, limit: Int): List<Airing>

    // Not a show's own row: it has no guide and a programme search must not land on it.
    @Query("SELECT id, `key`, tvgId, tvgName, name FROM channel WHERE playlistId = :playlistId AND id > :after AND url <> '' ORDER BY id LIMIT :limit")
    suspend fun matchRows(playlistId: Long, after: Long, limit: Int): List<MatchRow>
    @Insert(onConflict = OnConflictStrategy.IGNORE) suspend fun insertMaps(items: List<EpgMap>)
    @Insert(onConflict = OnConflictStrategy.REPLACE) suspend fun insert(item: EpgMap)
    @Query("DELETE FROM epg_map WHERE playlistId = :playlistId AND manual = 0") suspend fun deleteAutoMaps(playlistId: Long)
    @Query("DELETE FROM epg_map WHERE playlistId = :playlistId AND `key` = :key") suspend fun deleteMap(playlistId: Long, key: String)
    @Query("SELECT * FROM epg_map WHERE playlistId = :playlistId AND manual = 1") suspend fun manualMaps(playlistId: Long): List<EpgMap>
    @Query("""SELECT COUNT(*) FROM channel c JOIN epg_map m ON m.playlistId = c.playlistId AND m.`key` = c.`key`
        WHERE c.playlistId = :playlistId AND m.xmltvId <> ''""")
    suspend fun matchedCount(playlistId: Long): Int

    @Query("""SELECT c.id AS channelId, c.name AS channelName, p.start + CAST(c.shift * 3600 AS INTEGER) AS start,
            p.stop + CAST(c.shift * 3600 AS INTEGER) AS stop, p.title AS title
        FROM programme p
        JOIN channel c ON c.id = (SELECT c2.id FROM epg_map m JOIN channel c2 ON c2.playlistId = m.playlistId AND c2.`key` = m.`key`
            WHERE m.playlistId = :playlistId AND m.xmltvId = p.channel
              AND NOT EXISTS(SELECT 1 FROM hidden h WHERE h.playlistId = :playlistId AND h.`key` = c2.`key`)
              AND NOT EXISTS(SELECT 1 FROM hidden_group g WHERE g.playlistId = :playlistId AND g.grp = c2.grp)
            LIMIT 1)
        WHERE p.playlistId = :playlistId AND p.stop > :notEndedBy AND p.search LIKE :pattern ESCAPE '\'
        ORDER BY p.start LIMIT 100""")
    suspend fun searchAirings(playlistId: Long, pattern: String, notEndedBy: Long): List<SearchHit>
}

@Database(
    entities = [Playlist::class, Channel::class, Favourite::class, Hidden::class, HiddenGroup::class, History::class,
        GuideChannel::class, Airing::class, EpgMap::class, ResumePoint::class, GroupEdit::class, ChannelEdit::class,
        GuideSource::class, Reminder::class],
    version = 5,
)
abstract class AppDb : RoomDatabase() {
    abstract fun dao(): LibraryDao
}
