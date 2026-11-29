package app.quacktv.data

import app.quacktv.core.DrmSettings

import app.quacktv.tr
import android.content.Context
import android.net.Uri
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import androidx.room.withTransaction
import androidx.sqlite.db.SimpleSQLiteQuery
import app.quacktv.core.ChannelEntry
import app.quacktv.core.ChannelMatcher
import app.quacktv.core.Kind
import app.quacktv.core.XtreamAccount
import app.quacktv.core.XtreamReader
import app.quacktv.core.EpgChannel
import app.quacktv.core.M3uParser
import app.quacktv.core.MatchChannel
import app.quacktv.core.PlaylistException
import app.quacktv.core.Programme
import app.quacktv.core.UrlPolicy
import app.quacktv.core.UrlSource
import app.quacktv.core.Xmltv
import app.quacktv.core.fold
import app.quacktv.core.splitGuides
import kotlin.coroutines.cancellation.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import okhttp3.Credentials
import okhttp3.HttpUrl.Companion.toHttpUrlOrNull
import okhttp3.OkHttpClient
import okhttp3.Request
import java.io.File
import java.io.IOException
import java.io.InputStream
import java.security.KeyStore
import java.security.MessageDigest
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

/** AES-GCM with a key that lives in the Android Keystore and cannot be read out. */
object Vault {
    private const val ALIAS = "quacktv"

    @Synchronized
    private fun key(): SecretKey {
        val store = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        (store.getKey(ALIAS, null) as? SecretKey)?.let { return it }
        return KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore").run {
            init(
                KeyGenParameterSpec.Builder(ALIAS, KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
                    .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                    .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
                    .build(),
            )
            generateKey()
        }
    }

    fun seal(text: String): String {
        val cipher = Cipher.getInstance("AES/GCM/NoPadding").apply { init(Cipher.ENCRYPT_MODE, key()) }
        return Base64.encodeToString(cipher.iv + cipher.doFinal(text.toByteArray()), Base64.NO_WRAP)
    }

    /** "" when the key is gone: the user has to enter the address again. */
    fun open(sealed: String?): String = try {
        val bytes = Base64.decode(sealed!!, Base64.NO_WRAP)
        val cipher = Cipher.getInstance("AES/GCM/NoPadding")
        cipher.init(Cipher.DECRYPT_MODE, key(), GCMParameterSpec(128, bytes, 0, 12))
        String(cipher.doFinal(bytes, 12, bytes.size - 12))
    } catch (_: Exception) {
        ""
    }
}

private class Download(val notModified: Boolean, val finalAddress: String?, val etag: String? = null, val modified: String? = null)

data class ImportResult(val channels: Int, val rejected: Int)

/** [programmes] is null when no guide had anything new; [failed] names guides by position and host, never by address. */
data class GuideResult(val programmes: Int?, val failed: List<String>)

enum class Filter { ALL, FAVOURITES, RECENT, HIDDEN, GROUP }

/** The two halves of the films section. */
enum class VodView { FILMS, SHOWS }

data class ChannelQuery(
    val playlistId: Long,
    val filter: Filter = Filter.ALL,
    val group: String = "",
    val search: String = "",
    val byName: Boolean = false,
    /** One section ([app.quacktv.core.Kind]), or (null) everything. */
    val kind: Int? = null,
    /** Films or shows; null is everything. Searching looks at both. */
    val view: VodView? = null,
    /** The episodes of one show ([ChannelRow.showKey]), optionally of one season. */
    val show: String? = null,
    val season: Int? = null,
    /** Leave out shows, which cannot be played: for CH+/-. */
    val playable: Boolean = false,
) {
    /** One tile per show. */
    val grouped get() = view == VodView.SHOWS && show == null && search.isBlank() && (filter == Filter.ALL || filter == Filter.GROUP)
}

private const val COLUMNS = """c.playlistId, c.`key`, c.grp, c.logo, c.number, c.shift,
    f.`key` IS NOT NULL AS favourite, (h.`key` IS NOT NULL OR g.grp IS NOT NULL) AS hidden, m.xmltvId AS epgId, c.kind AS kind,
    c.series, c.showId, c.season"""
private const val ROW = "SELECT c.id, c.name, $COLUMNS, c.url = '' AS show"
// With a single MIN(), SQLite takes the other columns from that row: the show's first.
private const val SHOW_ROW = "SELECT MIN(c.id) AS id, c.series AS name, $COLUMNS, 1 AS show"

private fun from(q: ChannelQuery): Pair<String, MutableList<Any>> {
    val hidden = "(h.`key` IS NOT NULL OR g.grp IS NOT NULL)"
    val args = mutableListOf<Any>(q.playlistId)
    val sql = StringBuilder(
        """ FROM channel c
        LEFT JOIN favourite f ON f.playlistId = c.playlistId AND f.`key` = c.`key`
        LEFT JOIN hidden h ON h.playlistId = c.playlistId AND h.`key` = c.`key`
        LEFT JOIN hidden_group g ON g.playlistId = c.playlistId AND g.grp = c.grp
        LEFT JOIN epg_map m ON m.playlistId = c.playlistId AND m.`key` = c.`key` AND m.xmltvId <> ''""",
    )
    if (q.filter == Filter.RECENT) sql.append(" JOIN history w ON w.playlistId = c.playlistId AND w.`key` = c.`key`")
    // The unary + stops SQLite using an index for whole-list views: scanning in id order avoids a big sort.
    sql.append(if (q.filter == Filter.GROUP) " WHERE c.playlistId = ?" else " WHERE +c.playlistId = ?")
    when (q.filter) {
        Filter.ALL -> sql.append(" AND NOT $hidden")
        Filter.FAVOURITES -> sql.append(" AND f.`key` IS NOT NULL AND NOT $hidden")
        Filter.HIDDEN -> sql.append(" AND $hidden")
        Filter.GROUP -> { sql.append(" AND c.grp = ? AND h.`key` IS NULL"); args.add(q.group) }
        Filter.RECENT -> {}
    }
    q.kind?.let { sql.append(" AND c.kind = $it") }
    if (q.show != null) {
        sql.append(" AND c.series IS NOT NULL AND IFNULL(c.showId, c.series) = ? AND c.url <> ''")
        args.add(q.show)
        q.season?.let { sql.append(" AND c.season = $it") }
    } else if (q.grouped) {
        sql.append(" AND c.series IS NOT NULL")
    } else {
        if (q.view == VodView.FILMS && q.search.isBlank() && (q.filter == Filter.ALL || q.filter == Filter.GROUP)) {
            sql.append(" AND c.series IS NULL")
        }
        // A show's own row (it has no address) appears only where it can be opened: the shows and search results.
        if (q.playable || q.search.isBlank() || q.kind != Kind.VOD) sql.append(" AND c.url <> ''")
    }
    if (q.search.isNotBlank()) {
        sql.append(" AND instr(c.search, ?) > 0")
        args.add(fold(q.search.trim()))
    }
    if (q.grouped) sql.append(" GROUP BY IFNULL(c.showId, c.series)")
    sql.append(
        when {
            q.grouped -> if (q.byName) " ORDER BY c.series COLLATE NOCASE, MIN(c.id)" else " ORDER BY MIN(c.id)"
            q.show != null -> " ORDER BY c.season, c.episode, c.id"
            q.filter == Filter.RECENT -> " ORDER BY w.watched DESC LIMIT 100"
            q.byName -> " ORDER BY c.search, c.id"
            q.filter == Filter.FAVOURITES -> " ORDER BY f.position, c.id"
            else -> " ORDER BY c.id"
        },
    )
    return sql.toString() to args
}

fun rowsSql(q: ChannelQuery): SimpleSQLiteQuery =
    from(q).let { (sql, args) -> SimpleSQLiteQuery((if (q.grouped) SHOW_ROW else ROW) + sql, args.toTypedArray()) }
fun idsSql(q: ChannelQuery): SimpleSQLiteQuery =
    from(q).let { (sql, args) -> SimpleSQLiteQuery((if (q.grouped) "SELECT MIN(c.id)" else "SELECT c.id") + sql, args.toTypedArray()) }

/**
 * Fetches playlists and guides and stores them. Error messages never contain an address.
 */
class Repository(private val context: Context, val db: AppDb, private val http: OkHttpClient) {
    val dao = db.dao()
    // One import at a time: two refreshes of the same list must not interleave.
    private val lock = Mutex()

    suspend fun addPlaylist(name: String, source: String, refreshHours: Int, epg: String?): Long =
        dao.insert(Playlist(name = name, source = Vault.seal(source), refreshHours = refreshHours, epgOverride = epg?.ifBlank { null }?.let(Vault::seal)))

    suspend fun drm(playlistId: Long): DrmSettings? =
        dao.playlist(playlistId)?.drm?.let { DrmSettings.fromJson(Vault.open(it)) }

    suspend fun setDrm(playlistId: Long, drm: DrmSettings?) {
        val playlist = dao.playlist(playlistId) ?: return
        dao.update(playlist.copy(drm = drm?.let { Vault.seal(it.toJson()) }))
    }

    suspend fun editPlaylist(id: Long, name: String, source: String, refreshHours: Int, epg: String?, epgHours: Int) {
        val old = dao.playlist(id) ?: return
        val guide = epg?.trim()?.ifEmpty { null }
        // A different guide list must be downloaded again, whatever the old validators say: the order decides who wins.
        val changed = Vault.open(old.epgOverride).ifEmpty { null } != guide
        dao.update(
            old.copy(
                name = name, source = Vault.seal(source), refreshHours = refreshHours, epgHours = epgHours,
                epgOverride = guide?.let(Vault::seal),
                epgUpdated = if (changed) 0 else old.epgUpdated,
            ),
        )
        if (changed) dao.deleteGuideValidators(id)
    }

    /**
     * The guide addresses the user entered, else the ones the playlist advertises. In order: for the same channel the
     * first guide wins.
     */
    fun guideSources(p: Playlist): List<String> = splitGuides(Vault.open(p.epgOverride)).ifEmpty {
        // Only web addresses from a playlist: a file path there would be the playlist reading this device.
        splitGuides(Vault.open(p.epgUrl)).filter(UrlPolicy::isRemote)
    }

    suspend fun refreshPlaylist(id: Long, progress: (Int) -> Unit = {}): ImportResult = withContext(Dispatchers.IO) {
        lock.withLock {
            val playlist = dao.playlist(id) ?: throw PlaylistException(tr("That playlist no longer exists."))
            val source = Vault.open(playlist.source)
            if (source.isEmpty()) throw PlaylistException(tr("The playlist address could not be read. Enter it again."))
            val account = XtreamAccount.parse(source)
            if (account != null) {
                refreshXtream(id, account, progress)
            } else if (UrlPolicy.isRemote(source)) {
                // Downloaded in full first so the database is write-locked only while parsing.
                withTemp { temp ->
                    val download = fetch(source, temp, 500L * 1024 * 1024)
                    temp.inputStream().use { importM3u(id, it, UrlSource.REMOTE_PLAYLIST, download.finalAddress, progress) }
                }
            } else {
                openLocal(source).use { importM3u(id, it, UrlSource.LOCAL_PLAYLIST, null, progress) }
            }
        }.also { matchGuide(id) }
    }

    private suspend fun importM3u(id: Long, input: InputStream, source: UrlSource, base: String?, progress: (Int) -> Unit): ImportResult {
        val parser = M3uParser(source, base)
        val count = replaceChannels(id, parser.parse(input), { parser.epgUrl }, progress)
        return ImportResult(count, parser.rejected)
    }

    private suspend fun refreshXtream(id: Long, account: XtreamAccount, progress: (Int) -> Unit): ImportResult {
        // Everything is downloaded before anything is written, like a playlist.
        val files = ArrayList<File>()
        fun download(action: String?): File {
            val temp = File.createTempFile("fetch", ".tmp", context.cacheDir).also(files::add)
            fetch(account.call(action), temp, 500L * 1024 * 1024)
            return temp
        }
        try {
            download(null).inputStream().use { XtreamReader.checkLogin(it, now()) }
            val liveGroups = download("get_live_categories")
            val live = download("get_live_streams")
            val filmGroups = download("get_vod_categories")
            val films = download("get_vod_streams")
            val showGroups = download("get_series_categories")
            val shows = download("get_series")
            // The episodes of shows in use, fetched again now; the other shows are fetched when opened.
            val used = dao.usedShows(id).associateWith { showId ->
                val old = dao.episodes(id, showId)
                val fresh = try {
                    download(episodesCall(showId))
                } catch (_: PlaylistException) {
                    null
                }
                old to fresh
            }
            val liveNames = liveGroups.inputStream().use(XtreamReader::categories)
            val filmNames = filmGroups.inputStream().use(XtreamReader::categories)
            val showNames = showGroups.inputStream().use(XtreamReader::categories)
            val count = live.inputStream().use { liveList ->
                films.inputStream().use { filmList ->
                    shows.inputStream().use { showList ->
                        val entries = XtreamReader.live(account, liveNames, liveList) +
                            XtreamReader.films(account, filmNames, filmList) + XtreamReader.shows(account, showNames, showList)
                        replaceChannels(id, entries, { account.guide }, progress) {
                            for ((showId, episodes) in used) {
                                val show = dao.showRow(id, showId) ?: continue
                                val (old, fresh) = episodes
                                val read = try {
                                    fresh?.inputStream()?.use { XtreamReader.episodes(account, showId, show.name, it) }
                                } catch (_: PlaylistException) {
                                    null
                                }
                                // shortcut: kept rows hold the old password until the show is read again.
                                dao.insertChannels(read?.map { episode(show, it) } ?: old.map { it.copy(id = 0) })
                            }
                        }
                    }
                }
            }
            return ImportResult(count, 0)
        } finally {
            files.forEach { it.delete() }
        }
    }

    private fun episodesCall(showId: String) = "get_series_info&series_id=$showId"

    /**
     * Fetches the episodes of an Xtream show the first time it is opened. Not under [lock]: a long refresh must not
     * keep the user waiting, and the transaction looks again before writing.
     */
    suspend fun openShow(playlistId: Long, showId: String) = withContext(Dispatchers.IO) {
        if (dao.episodes(playlistId, showId).isNotEmpty()) return@withContext
        val playlist = dao.playlist(playlistId) ?: return@withContext
        val account = XtreamAccount.parse(Vault.open(playlist.source)) ?: return@withContext
        val name = dao.showRow(playlistId, showId)?.name ?: return@withContext
        val episodes = withTemp { temp ->
            fetch(account.call(episodesCall(showId)), temp, 32L * 1024 * 1024)
            temp.inputStream().use { XtreamReader.episodes(account, showId, name, it) }
        }
        if (episodes.isEmpty()) return@withContext
        db.withTransaction {
            val show = dao.showRow(playlistId, showId) ?: return@withTransaction
            if (dao.episodes(playlistId, showId).isNotEmpty()) return@withTransaction
            dao.insertChannels(episodes.map { episode(show, it) })
            applyEdits(playlistId)
        }
    }

    /** An episode takes the category, section and picture of its show. */
    private fun episode(show: Channel, c: ChannelEntry) = Channel(
        playlistId = show.playlistId, key = c.key!!, name = c.name, search = fold(c.name), grp = show.sourceGrp, url = c.url,
        tvgId = null, tvgName = null, logo = show.logo, number = c.episode, shift = 0.0, userAgent = null, referrer = null,
        headers = null, kind = show.detectedKind, series = c.series, season = c.season, episode = c.episode, showId = c.showId,
    )

    /** Swaps in a new channel list atomically. An empty or failing source leaves the old one in place. */
    private suspend fun replaceChannels(
        id: Long, entries: Sequence<ChannelEntry>, guide: () -> String?, progress: (Int) -> Unit, extra: suspend () -> Unit = {},
    ): Int {
        var count = 0
        db.withTransaction {
            dao.deleteChannels(id)
            val digest = MessageDigest.getInstance("SHA-256")
            for (batch in entries.chunked(2000)) {
                kotlin.coroutines.coroutineContext.ensureActive()
                dao.insertChannels(
                    batch.map { c ->
                        count++
                        Channel(
                            playlistId = id,
                            key = c.key ?: digest.digest("${c.tvgId ?: ""}\n${c.url}".toByteArray()).take(16).joinToString("") { "%02x".format(it) },
                            name = c.name, search = fold(c.name), grp = c.group ?: "", url = c.url, tvgId = c.tvgId,
                            tvgName = c.tvgName, logo = c.logo?.takeIf(UrlPolicy::isRemote),
                            number = c.channelNumber?.toIntOrNull() ?: count, shift = c.shift,
                            userAgent = c.userAgent, referrer = c.referrer, headers = c.headers, kind = c.kind,
                            series = c.series, season = c.season, episode = c.episode, showId = c.showId,
                        )
                    },
                )
                progress(count)
            }
            if (count == 0) throw PlaylistException(tr("No playable channels were found."))
            extra()
            applyEdits(id)
            val playlist = dao.playlist(id) ?: return@withTransaction
            dao.update(playlist.copy(refreshed = now(), epgUrl = guide()?.let(Vault::seal)))
        }
        return count
    }

    /**
     * Downloads every guide of a playlist, each in its own transaction, so one that fails leaves the others and its
     * own previous download alone. Throws only when all of them fail.
     */
    suspend fun refreshGuide(id: Long, force: Boolean = false): GuideResult = withContext(Dispatchers.IO) {
        var changed = false
        val result = lock.withLock {
            val playlist = dao.playlist(id) ?: throw PlaylistException(tr("That playlist no longer exists."))
            val sources = guideSources(playlist)
            if (sources.isEmpty()) throw PlaylistException(tr("This playlist has no guide address."))
            val keys = sources.map(::sourceKey)
            // What earlier guides in the list already provide.
            val programmed = HashSet<String>()
            val listed = HashSet<String>()
            var stored: Int? = null
            // After an earlier guide changed, a later one may have to fill what it dropped, so it is downloaded again.
            // shortcut: if only the order of a playlist's own url-tvg changes, the gaps fill at the next new download.
            var fresh = force
            val failed = ArrayList<String>()
            var error: Exception? = null
            for ((n, source) in sources.withIndex()) {
                val key = keys[n]
                try {
                    val old = if (fresh) null else dao.guideValidators(id, key)
                    loadGuide(id, source, key, old, programmed, listed)?.let {
                        stored = (stored ?: 0) + it
                        fresh = true
                        changed = true
                    }
                } catch (e: CancellationException) {
                    throw e
                } catch (e: Exception) {
                    error = error ?: e
                    val host = source.toHttpUrlOrNull()?.host
                    failed.add(if (host == null) "${n + 1}" else "${n + 1} ($host)")
                }
                // Whether new, unchanged or kept from before, it gives way to the guides ahead of it.
                val mine = dao.airingIds(id, key)
                val names = dao.guideChannelIds(id, key)
                mine.filter { it in programmed }.chunked(500).forEach { dao.deleteAiringsOf(id, key, it); changed = true }
                names.filter { it in listed }.chunked(500).forEach { dao.deleteGuideChannelsOf(id, key, it) }
                programmed.addAll(mine)
                listed.addAll(names)
            }
            if (failed.size == sources.size) {
                // One guide: its own reason. Several: which ones.
                val reason = (error as? PlaylistException)?.takeIf { sources.size == 1 }
                throw reason ?: PlaylistException(tr("Guides not loaded: %s", failed.joinToString()))
            }
            // Addresses no longer in the list.
            db.withTransaction {
                if (dao.deleteOtherAirings(id, keys) + dao.deleteOtherGuideChannels(id, keys) > 0) changed = true
                dao.playlist(id)?.let { dao.update(it.copy(epgUpdated = now())) }
            }
            GuideResult(stored, failed)
        }
        if (changed) matchGuide(id)
        result
    }

    private fun sourceKey(address: String) =
        MessageDigest.getInstance("SHA-256").digest(address.toByteArray()).take(16).joinToString("") { "%02x".format(it) }

    /** @return how many programmes were stored, or null when the server says nothing changed. */
    private suspend fun loadGuide(
        id: Long, source: String, key: String, old: GuideSource?, programmed: Set<String>, listed: Set<String>,
    ): Int? {
        if (!UrlPolicy.isRemote(source)) {
            return openLocal(source).use { importGuide(id, key, it, null, null, programmed, listed) }
        }
        return withTemp { temp ->
            val download = fetch(source, temp, 1024L * 1024 * 1024, old?.etag, old?.modified)
            if (download.notModified) null
            else temp.inputStream().use { importGuide(id, key, it, download.etag, download.modified, programmed, listed) }
        }
    }

    private suspend fun importGuide(
        id: Long, key: String, input: InputStream, etag: String?, modified: String?, programmed: Set<String>, listed: Set<String>,
    ): Int {
        val from = now() - 86_400
        val to = now() + 7 * 86_400
        var count = 0
        var current = 0
        db.withTransaction {
            dao.deleteAirings(id, key)
            dao.deleteGuideChannels(id, key)
            val channels = ArrayList<GuideChannel>()
            val airings = ArrayList<Airing>(2000)
            for (item in Xmltv.read(input)) {
                when (item) {
                    is EpgChannel -> if (item.id !in listed) {
                        channels.add(GuideChannel(id, item.id, item.names.joinToString("\n"), item.icon, key))
                        if (channels.size >= 1000) { dao.insertGuideChannels(channels); channels.clear() }
                    }
                    is Programme -> if (item.start < to && (if (item.stop == 0L) item.start else item.stop) > from) {
                        current++
                        if (item.channel in programmed) continue
                        airings.add(
                            Airing(
                                playlistId = id, channel = item.channel, start = item.start, stop = item.stop,
                                title = item.title, search = fold(item.title), subTitle = item.subTitle,
                                description = item.description, category = item.category, episode = item.episode, source = key,
                            ),
                        )
                        count++
                        if (airings.size >= 2000) {
                            kotlin.coroutines.coroutineContext.ensureActive()
                            dao.insertAirings(airings)
                            airings.clear()
                        }
                    }
                }
            }
            dao.insertGuideChannels(channels)
            dao.insertAirings(airings)
            if (current == 0) throw PlaylistException(tr("The guide has no programmes for the coming days."))
            dao.fillStops(id)
            dao.insert(GuideSource(id, key, etag, modified))
        }
        return count
    }

    /** Recomputes automatic channel-to-guide pairs; manual choices stay. Returns how many channels have a guide. */
    suspend fun matchGuide(id: Long): Int = withContext(Dispatchers.IO) {
        val matcher = ChannelMatcher(dao.guideChannels(id).map { EpgChannel(it.xmltvId, it.names.split('\n')) })
        db.withTransaction {
            dao.deleteAutoMaps(id)
            var after = 0L
            while (true) {
                val rows = dao.matchRows(id, after, 2000)
                if (rows.isEmpty()) break
                after = rows.last().id
                dao.insertMaps(
                    rows.mapNotNull { r ->
                        matcher.match(MatchChannel(r.key, r.tvgId, r.tvgName, r.name))?.let { EpgMap(id, r.key, it, false) }
                    },
                )
            }
        }
        dao.matchedCount(id)
    }

    /** [xmltvId]: a guide channel, "" for none, or null to go back to automatic matching. */
    suspend fun setMapping(playlistId: Long, key: String, xmltvId: String?) {
        if (xmltvId == null) {
            dao.deleteMap(playlistId, key)
            matchGuide(playlistId)
        } else {
            dao.insert(EpgMap(playlistId, key, xmltvId, true))
        }
    }

    suspend fun setFavourite(row: ChannelRow, on: Boolean) =
        if (on) dao.insert(Favourite(row.playlistId, row.key, System.currentTimeMillis()))
        else dao.removeFavourite(row.playlistId, row.key)

    // ---- Categories: the same rules as the desktop app ----

    private suspend fun applyEdits(playlistId: Long) {
        dao.clearApplied(playlistId)
        dao.applyGroupEdits(playlistId)
        dao.applyChannelEdits(playlistId)
    }

    private suspend fun edit(playlistId: Long, change: suspend () -> Unit) = db.withTransaction {
        change()
        applyEdits(playlistId)
    }

    /** Renames a category; using another category's name merges the two. */
    suspend fun renameGroup(playlistId: Long, group: String, newName: String) {
        val name = newName.trim()
        if (name.isEmpty() || name == group) return
        edit(playlistId) {
            val targetExists = dao.channelsIn(playlistId, name) > 0
            val edits = dao.groupEdits(playlistId).associateBy { it.sourceGrp }
            for (source in dao.sourcesOf(playlistId, group)) dao.insert(GroupEdit(playlistId, source, name, edits[source]?.kind))
            dao.renameInChannelEdits(playlistId, group, name)
            // Hidden follows the name; merging into a visible category leaves that one as it was.
            if (!targetExists) dao.renameHiddenGroup(playlistId, group, name)
            dao.unhideGroup(playlistId, group)
        }
    }

    /** Moves a whole category to another section, replacing exceptions made for single channels in it. */
    suspend fun setGroupKind(playlistId: Long, group: String, kind: Int) = edit(playlistId) {
        dao.clearChannelKinds(playlistId, group)
        val edits = dao.groupEdits(playlistId).associateBy { it.sourceGrp }
        for (source in dao.sourcesOf(playlistId, group)) dao.insert(GroupEdit(playlistId, source, edits[source]?.name, kind))
        dao.moveInChannelEdits(playlistId, group, kind)
    }

    suspend fun moveChannel(playlistId: Long, key: String, group: String) = edit(playlistId) {
        dao.insert(ChannelEdit(playlistId, key, group.trim(), dao.channelEdit(playlistId, key)?.kind))
    }

    suspend fun setChannelKind(playlistId: Long, key: String, kind: Int) = edit(playlistId) {
        dao.insert(ChannelEdit(playlistId, key, dao.channelEdit(playlistId, key)?.grp, kind))
    }

    suspend fun resetChannel(playlistId: Long, key: String) = edit(playlistId) { dao.deleteChannelEdit(playlistId, key) }

    /** Back to the playlist's own categories. What is hidden or favourite is not touched. */
    suspend fun resetCategories(playlistId: Long) = edit(playlistId) {
        dao.deleteGroupEdits(playlistId)
        dao.deleteChannelEdits(playlistId)
    }

    /** A backup's edits arrive before the channels; they take effect at the next import. */
    suspend fun restoreEdits(playlistId: Long, groups: List<GroupEdit>, channels: List<ChannelEdit>) = edit(playlistId) {
        groups.forEach { dao.insert(it) }
        channels.forEach { dao.insert(it) }
    }

    /** Moves a favourite one place up (-1) or down (+1). */
    suspend fun moveFavourite(playlistId: Long, key: String, by: Int) = db.withTransaction {
        val list = dao.favourites(playlistId).toMutableList()
        val i = list.indexOfFirst { it.key == key }
        val j = i + by
        if (i < 0 || j !in list.indices) return@withTransaction
        list.add(j, list.removeAt(i))
        list.forEachIndexed { n, f -> dao.insert(f.copy(position = n.toLong())) }
    }

    suspend fun setHidden(row: ChannelRow, on: Boolean) =
        if (on) dao.insert(Hidden(row.playlistId, row.key)) else dao.unhide(row.playlistId, row.key)

    suspend fun setGroupHidden(playlistId: Long, group: String, on: Boolean) =
        if (on) dao.insert(HiddenGroup(playlistId, group)) else dao.unhideGroup(playlistId, group)

    suspend fun searchGuide(playlistId: Long, text: String): List<SearchHit> {
        val term = fold(text.trim())
        if (term.length < 2) return emptyList()
        val pattern = "%" + term.replace("\\", "\\\\").replace("%", "\\%").replace("_", "\\_") + "%"
        return dao.searchAirings(playlistId, pattern, now())
    }

    /** Refreshes whatever is due. Failures are logged and left for the next round. */
    suspend fun refreshDue(log: (String) -> Unit) {
        dao.deleteOldAirings(now() - 86_400)
        for (p in dao.playlists()) {
            if (p.refreshHours > 0 && now() - p.refreshed >= p.refreshHours * 3600L) {
                runCatching { refreshPlaylist(p.id) }.onFailure { log("playlist refresh failed: ${it.message}") }
            }
            val current = dao.playlist(p.id) ?: continue
            if (current.epgHours > 0 && now() - current.epgUpdated >= current.epgHours * 3600L && guideSources(current).isNotEmpty()) {
                runCatching { refreshGuide(p.id) }
                    .onSuccess { r -> if (r.failed.isNotEmpty()) log("guides not loaded: ${r.failed.joinToString()}") }
                    .onFailure { log("guide refresh failed: ${it.message}") }
            }
        }
    }

    private suspend fun <T> withTemp(block: suspend (File) -> T): T {
        val temp = File.createTempFile("fetch", ".tmp", context.cacheDir)
        try {
            return block(temp)
        } finally {
            temp.delete()
        }
    }

    private fun openLocal(source: String): InputStream {
        if (!source.startsWith("content://") && !source.startsWith("file://")) throw PlaylistException(tr("That address is not supported."))
        return try {
            context.contentResolver.openInputStream(Uri.parse(source))
        } catch (_: Exception) {
            null
        } ?: throw PlaylistException(tr("The file could not be opened. Pick it again."))
    }

    private fun fetch(address: String, target: File, maxBytes: Long, etag: String? = null, modified: String? = null): Download {
        val url = address.toHttpUrlOrNull() ?: throw PlaylistException(tr("That is not a valid web address."))
        val request = Request.Builder().url(url).header("User-Agent", "QuackTV")
        if (url.username.isNotEmpty()) request.header("Authorization", Credentials.basic(url.username, url.password))
        if (etag != null) request.header("If-None-Match", etag)
        if (modified != null) request.header("If-Modified-Since", modified)
        try {
            http.newCall(request.build()).execute().use { response ->
                if (response.code == 304) return Download(true, null)
                if (!response.isSuccessful) throw PlaylistException(tr("The server answered with error %s.", response.code))
                response.body.byteStream().use { input ->
                    target.outputStream().use { output ->
                        val buffer = ByteArray(64 * 1024)
                        var total = 0L
                        while (true) {
                            val n = input.read(buffer)
                            if (n < 0) break
                            total += n
                            if (total > maxBytes) throw PlaylistException(tr("The download is too large."))
                            output.write(buffer, 0, n)
                        }
                    }
                }
                return Download(false, response.request.url.toString(), response.header("ETag"), response.header("Last-Modified"))
            }
        } catch (e: IOException) {
            // The library's message would contain the address.
            throw PlaylistException(tr("Could not download. Check the address and your connection."))
        }
    }

    private fun now() = System.currentTimeMillis() / 1000
}
