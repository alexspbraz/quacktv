package app.quacktv.data

import app.quacktv.tr
import android.content.Context
import android.net.Uri
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import androidx.room.withTransaction
import androidx.sqlite.db.SimpleSQLiteQuery
import app.quacktv.core.ChannelMatcher
import app.quacktv.core.EpgChannel
import app.quacktv.core.M3uParser
import app.quacktv.core.MatchChannel
import app.quacktv.core.PlaylistException
import app.quacktv.core.Programme
import app.quacktv.core.UrlPolicy
import app.quacktv.core.UrlSource
import app.quacktv.core.Xmltv
import app.quacktv.core.fold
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

enum class Filter { ALL, FAVOURITES, RECENT, HIDDEN, GROUP }

data class ChannelQuery(
    val playlistId: Long,
    val filter: Filter = Filter.ALL,
    val group: String = "",
    val search: String = "",
    val byName: Boolean = false,
    /** One section ([app.quacktv.core.Kind]), or (null) everything. */
    val kind: Int? = null,
)

private const val ROW = """SELECT c.id, c.playlistId, c.`key`, c.name, c.grp, c.logo, c.number, c.shift,
    f.`key` IS NOT NULL AS favourite, (h.`key` IS NOT NULL OR g.grp IS NOT NULL) AS hidden, m.xmltvId AS epgId, c.kind AS kind"""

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
    if (q.search.isNotBlank()) {
        sql.append(" AND instr(c.search, ?) > 0")
        args.add(fold(q.search.trim()))
    }
    sql.append(
        when {
            q.filter == Filter.RECENT -> " ORDER BY w.watched DESC LIMIT 100"
            q.byName -> " ORDER BY c.search, c.id"
            q.filter == Filter.FAVOURITES -> " ORDER BY f.position, c.id"
            else -> " ORDER BY c.id"
        },
    )
    return sql.toString() to args
}

fun rowsSql(q: ChannelQuery): SimpleSQLiteQuery = from(q).let { (sql, args) -> SimpleSQLiteQuery(ROW + sql, args.toTypedArray()) }
fun idsSql(q: ChannelQuery): SimpleSQLiteQuery = from(q).let { (sql, args) -> SimpleSQLiteQuery("SELECT c.id$sql", args.toTypedArray()) }

/**
 * Fetches playlists and guides and stores them. Error messages never contain an address.
 */
class Repository(private val context: Context, val db: AppDb, private val http: OkHttpClient) {
    val dao = db.dao()
    // One import at a time: two refreshes of the same list must not interleave.
    private val lock = Mutex()

    suspend fun addPlaylist(name: String, source: String, refreshHours: Int, epg: String?): Long =
        dao.insert(Playlist(name = name, source = Vault.seal(source), refreshHours = refreshHours, epgOverride = epg?.ifBlank { null }?.let(Vault::seal)))

    suspend fun editPlaylist(id: Long, name: String, source: String, refreshHours: Int, epg: String?, epgHours: Int) {
        val old = dao.playlist(id) ?: return
        val guide = epg?.trim()?.ifEmpty { null }
        // A different guide address must be downloaded, whatever the old one's validators say.
        val changed = Vault.open(old.epgOverride).ifEmpty { null } != guide
        dao.update(
            old.copy(
                name = name, source = Vault.seal(source), refreshHours = refreshHours, epgHours = epgHours,
                epgOverride = guide?.let(Vault::seal),
                epgEtag = if (changed) null else old.epgEtag,
                epgModified = if (changed) null else old.epgModified,
                epgUpdated = if (changed) 0 else old.epgUpdated,
            ),
        )
    }

    /** The guide address the user entered, else the first usable one the playlist advertises. */
    fun guideSource(p: Playlist): String? = Vault.open(p.epgOverride).ifEmpty { null }
        // Only web addresses from a playlist: a file path there would be the playlist reading this device.
        ?: Vault.open(p.epgUrl).split(',').map { it.trim() }
            .firstOrNull { UrlPolicy.isRemote(it) && !it.substringBefore('?').endsWith(".xz", true) }

    suspend fun refreshPlaylist(id: Long, progress: (Int) -> Unit = {}): ImportResult = withContext(Dispatchers.IO) {
        lock.withLock {
            val playlist = dao.playlist(id) ?: throw PlaylistException(tr("That playlist no longer exists."))
            val source = Vault.open(playlist.source)
            if (source.isEmpty()) throw PlaylistException(tr("The playlist address could not be read. Enter it again."))
            if (UrlPolicy.isRemote(source)) {
                // Downloaded in full first so the database is write-locked only while parsing.
                withTemp { temp ->
                    val download = fetch(source, temp, 500L * 1024 * 1024)
                    temp.inputStream().use { import(id, it, UrlSource.REMOTE_PLAYLIST, download.finalAddress, progress) }
                }
            } else {
                openLocal(source).use { import(id, it, UrlSource.LOCAL_PLAYLIST, null, progress) }
            }
        }.also { matchGuide(id) }
    }

    /** Swaps in a new channel list atomically. An empty or failing source leaves the old one in place. */
    private suspend fun import(id: Long, input: InputStream, source: UrlSource, base: String?, progress: (Int) -> Unit): ImportResult {
        val parser = M3uParser(source, base)
        var count = 0
        db.withTransaction {
            dao.deleteChannels(id)
            val digest = MessageDigest.getInstance("SHA-256")
            for (batch in parser.parse(input).chunked(2000)) {
                kotlin.coroutines.coroutineContext.ensureActive()
                dao.insertChannels(
                    batch.map { c ->
                        count++
                        Channel(
                            playlistId = id,
                            key = digest.digest("${c.tvgId ?: ""}\n${c.url}".toByteArray()).take(16).joinToString("") { "%02x".format(it) },
                            name = c.name, search = fold(c.name), grp = c.group ?: "", url = c.url, tvgId = c.tvgId,
                            tvgName = c.tvgName, logo = c.logo?.takeIf(UrlPolicy::isRemote),
                            number = c.channelNumber?.toIntOrNull() ?: count, shift = c.shift,
                            userAgent = c.userAgent, referrer = c.referrer, headers = c.headers, kind = c.kind,
                        )
                    },
                )
                progress(count)
            }
            if (count == 0) throw PlaylistException(tr("No playable channels were found."))
            applyEdits(id)
            val playlist = dao.playlist(id) ?: return@withTransaction
            dao.update(playlist.copy(refreshed = now(), epgUrl = parser.epgUrl?.let(Vault::seal)))
        }
        return ImportResult(count, parser.rejected)
    }

    /** @return null when the server says nothing changed, else the number of programmes stored. */
    suspend fun refreshGuide(id: Long, force: Boolean = false): Int? = withContext(Dispatchers.IO) {
        val stored = lock.withLock {
            val playlist = dao.playlist(id) ?: throw PlaylistException(tr("That playlist no longer exists."))
            val source = guideSource(playlist) ?: throw PlaylistException(tr("This playlist has no guide address."))
            if (UrlPolicy.isRemote(source)) {
                withTemp { temp ->
                    val download = fetch(
                        source, temp, 1024L * 1024 * 1024,
                        if (force) null else playlist.epgEtag, if (force) null else playlist.epgModified,
                    )
                    if (download.notModified) {
                        dao.update(playlist.copy(epgUpdated = now()))
                        null
                    } else {
                        temp.inputStream().use { importGuide(id, it, download.etag, download.modified) }
                    }
                }
            } else {
                openLocal(source).use { importGuide(id, it, null, null) }
            }
        }
        if (stored != null) matchGuide(id)
        stored
    }

    private suspend fun importGuide(id: Long, input: InputStream, etag: String?, modified: String?): Int {
        val from = now() - 86_400
        val to = now() + 7 * 86_400
        var count = 0
        db.withTransaction {
            dao.deleteAirings(id)
            dao.deleteGuideChannels(id)
            val channels = ArrayList<GuideChannel>()
            val airings = ArrayList<Airing>(2000)
            for (item in Xmltv.read(input)) {
                when (item) {
                    is EpgChannel -> {
                        channels.add(GuideChannel(id, item.id, item.names.joinToString("\n"), item.icon))
                        if (channels.size >= 1000) { dao.insertGuideChannels(channels); channels.clear() }
                    }
                    is Programme -> if (item.start < to && (if (item.stop == 0L) item.start else item.stop) > from) {
                        airings.add(
                            Airing(
                                playlistId = id, channel = item.channel, start = item.start, stop = item.stop,
                                title = item.title, search = fold(item.title), subTitle = item.subTitle,
                                description = item.description, category = item.category, episode = item.episode,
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
            if (count == 0) throw PlaylistException(tr("The guide has no programmes for the coming days."))
            dao.fillStops(id)
            val playlist = dao.playlist(id) ?: return@withTransaction
            dao.update(playlist.copy(epgEtag = etag, epgModified = modified, epgUpdated = now()))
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
            if (current.epgHours > 0 && now() - current.epgUpdated >= current.epgHours * 3600L && guideSource(current) != null) {
                runCatching { refreshGuide(p.id) }.onFailure { log("guide refresh failed: ${it.message}") }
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
