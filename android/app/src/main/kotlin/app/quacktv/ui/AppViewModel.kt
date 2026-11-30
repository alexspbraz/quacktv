package app.quacktv.ui

import kotlinx.coroutines.withContext
import kotlinx.coroutines.Dispatchers
import okhttp3.Request
import app.quacktv.core.UpdateCheck
import app.quacktv.BuildConfig
import app.quacktv.core.DrmSettings

import app.quacktv.data.Channel
import app.quacktv.core.UrlSource
import app.quacktv.tr
import android.app.Application
import android.content.Intent
import android.net.Uri
import androidx.annotation.OptIn
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import androidx.media3.common.util.UnstableApi
import androidx.paging.Pager
import androidx.paging.PagingConfig
import androidx.paging.cachedIn
import app.quacktv.QuackApp
import app.quacktv.core.Kind
import app.quacktv.core.UrlPolicy
import app.quacktv.data.Airing
import app.quacktv.data.Backup
import app.quacktv.data.ChannelQuery
import app.quacktv.data.ChannelRow
import app.quacktv.data.Filter
import app.quacktv.data.GuideChannel
import app.quacktv.data.GuideResult
import app.quacktv.data.PendingReminder
import app.quacktv.notificationId
import app.quacktv.core.splitGuides
import app.quacktv.core.XtreamAccount
import app.quacktv.data.Playlist
import app.quacktv.data.Settings
import app.quacktv.data.Vault
import app.quacktv.data.VodView
import app.quacktv.data.idsSql
import app.quacktv.data.rowsSql
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.flatMapLatest
import kotlinx.coroutines.flow.flow
import kotlinx.coroutines.flow.flowOf
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch

data class Browse(
    val filter: Filter = Filter.ALL,
    val group: String = "",
    val search: String = "",
    val kind: Int = Kind.LIVE,
    /** In the films section: shows rather than films. */
    val series: Boolean = false,
    /** The show that is open, and the season chosen in it. */
    val show: ShowRef? = null,
    val season: Int? = null,
)

data class ShowRef(val key: String, val name: String)

data class PlaylistForm(
    val id: Long = 0,
    val name: String = "",
    val source: String = "",
    val guide: String = "",
    val refreshHours: Int = 24,
    val guideHours: Int = 12,
    /** Licensed playback: "" (not used), "widevine" or "playready". */
    val drmSystem: String = "",
    val license: String = "",
    val licenseHeaders: String = "",
    /** An Xtream login instead of [source]. */
    val xtream: Boolean = false,
    val server: String = "",
    val user: String = "",
    val password: String = "",
)

@OptIn(UnstableApi::class)
@kotlin.OptIn(ExperimentalCoroutinesApi::class)
class AppViewModel(application: Application) : AndroidViewModel(application) {
    private val app = application as QuackApp
    private val repo = app.repository
    private val dao = repo.dao
    val engine = app.engine
    val player = engine.states

    val settings = app.prefs.flow.stateIn(viewModelScope, SharingStarted.Eagerly, Settings())
    val playlists = dao.playlistsFlow().stateIn(viewModelScope, SharingStarted.Eagerly, emptyList())

    /** The playlist being browsed: the saved choice, or the first one. */
    val playlistId = combine(settings, playlists) { s, list -> list.firstOrNull { it.id == s.playlistId }?.id ?: list.firstOrNull()?.id ?: 0 }
        .distinctUntilChanged()
        .stateIn(viewModelScope, SharingStarted.Eagerly, 0L)

    val browse = MutableStateFlow(Browse())
    /** Status line for imports and errors. */
    val status = MutableStateFlow<String?>(null)
    val busy = MutableStateFlow(false)

    val query = combine(playlistId, browse, settings.map { it.sortByName }.distinctUntilChanged()) { id, b, byName ->
        val view = if (b.kind != Kind.VOD) null else if (b.series) VodView.SHOWS else VodView.FILMS
        if (b.show != null) ChannelQuery(id, kind = Kind.VOD, show = b.show.key, season = b.season)
        else ChannelQuery(id, b.filter, b.group, b.search, byName, b.kind, view)
    }.stateIn(viewModelScope, SharingStarted.Eagerly, ChannelQuery(0))

    /** The seasons of the open show. */
    val seasons = combine(playlistId, browse.map { it.show?.key }.distinctUntilChanged()) { id, show -> id to show }
        .flatMapLatest { (id, show) -> if (show == null) flowOf(emptyList()) else dao.seasons(id, show) }
        .stateIn(viewModelScope, SharingStarted.WhileSubscribed(), emptyList())

    /** Loading, or why the episodes of the open show could not be read. */
    val showStatus = MutableStateFlow<String?>(null)

    /** The title last chosen, where the remote's focus goes back to. */
    var titleAt = 0

    /** The playing title if it is in the list, else [titleAt]. */
    suspend fun titleIndex(): Int {
        val playing = player.value.channel?.id ?: return titleAt
        return dao.ids(idsSql(query.value)).indexOf(playing).let { if (it < 0) titleAt else it }
    }

    /** The same section and tab with nothing chosen. */
    private fun unfiltered() = browse.value.let { Browse(kind = it.kind, series = it.series) }

    fun showSeries(on: Boolean) {
        titleAt = 0
        browse.update { Browse(kind = Kind.VOD, search = it.search, series = on) }
    }

    private var opening: kotlinx.coroutines.Job? = null

    fun openShow(row: ChannelRow) {
        val key = row.showKey ?: return
        // A slower answer for the show opened before must not speak for this one.
        opening?.cancel()
        showStatus.value = null
        browse.update { it.copy(kind = Kind.VOD, show = ShowRef(key, row.name), season = null) }
        val showId = row.showId ?: return
        opening = viewModelScope.launch {
            showStatus.value = tr("Loading episodes…")
            showStatus.value = try {
                repo.openShow(row.playlistId, showId)
                null
            } catch (e: kotlin.coroutines.cancellation.CancellationException) {
                throw e
            } catch (e: Exception) {
                app.log.write("episodes ${e.javaClass.simpleName}: ${e.message}")
                // Only our own messages are shown: library errors can contain the address.
                if (e is app.quacktv.core.PlaylistException) tr(e.message.orEmpty()) else tr("That did not work. You can export the log in Settings.")
            }
        }
    }

    fun season(number: Int) = browse.update { it.copy(season = number) }

    /** One level up: from a season to the seasons, else out of the show. */
    fun closeShow() = browse.update {
        if (it.season != null && seasons.value.size > 1) it.copy(season = null) else it.copy(show = null, season = null)
    }

    val channels = query.flatMapLatest { q -> pager(q) }.cachedIn(viewModelScope)
    val favourites = playlistId.flatMapLatest { pager(ChannelQuery(it, Filter.FAVOURITES)) }.cachedIn(viewModelScope)
    val allGroups = playlistId.flatMapLatest { dao.groups(it) }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptyList())
    /** Sections that have something in them; Live TV is always offered. */
    val kinds = playlistId.flatMapLatest { dao.kinds(it) }.map { found -> Kind.all.filter { it == Kind.LIVE || it in found } }
        .stateIn(viewModelScope, SharingStarted.Eagerly, listOf(Kind.LIVE))
    /** The categories of the section (and, for films, the tab) being browsed. */
    val groups = combine(allGroups, browse.map { it.kind to it.series }.distinctUntilChanged()) { all, (kind, series) ->
        all.filter { it.kind == kind && (kind != Kind.VOD || (if (series) it.shows else it.films) > 0) }
    }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptyList())

    private fun pager(q: ChannelQuery) =
        Pager(PagingConfig(pageSize = 60, initialLoadSize = 120, enablePlaceholders = true, jumpThreshold = 600)) {
            dao.pagedChannels(rowsSql(q))
        }.flow

    /** Where a channel sits in the list being browsed, even when that page is not loaded. */
    suspend fun position(channelId: Long): Int = dao.ids(idsSql(query.value)).indexOf(channelId).coerceAtLeast(0)

    suspend fun rows(filter: Filter, limit: Int = 20): List<ChannelRow> =
        dao.channelRows(rowsSql(ChannelQuery(playlistId.value, filter))).take(limit)

    // ---- Playback ----

    /** The list that was being browsed when the channel was chosen: CH+/- moves within it. */
    private var zapQuery = ChannelQuery(0)

    /** True from choosing a channel until the player has it. */
    var starting = false
        private set

    // The channel on now and the one before it, by key: ids change when a playlist is refreshed.
    private var current: Pair<Long, String>? = null
    private var before: Pair<Long, String>? = null

    /** Back to the channel watched before this one; asking again returns. */
    fun playLastChannel() {
        before?.let { (playlist, key) -> watchChannel(playlist, key) }
    }

    fun play(channelId: Long, from: ChannelQuery = query.value, started: (kind: Int) -> Unit = {}) {
        starting = true
        viewModelScope.launch {
            // A show's own row has no address; it is opened, never played.
            val channel = dao.channel(channelId)?.takeIf { it.url.isNotEmpty() } ?: run {
                starting = false
                return@launch
            }
            val episodeOf = if (channel.kind == Kind.VOD && channel.series != null) channel.showId ?: channel.series else null
            val browsing = from.search.isBlank() && (from.filter == Filter.ALL || from.filter == Filter.GROUP)
            zapQuery = when {
                // An episode chosen from the library moves through its show.
                episodeOf != null && browsing -> ChannelQuery(channel.playlistId, kind = Kind.VOD, show = episodeOf)
                from.playlistId == channel.playlistId && from.filter != Filter.RECENT && (from.kind == null || from.kind == channel.kind) -> from
                else -> ChannelQuery(channel.playlistId, kind = channel.kind)
            }.copy(playable = true)
            // The lists follow what is playing: a film opened from Home belongs with the films.
            if (browse.value.kind != channel.kind) browse.value = Browse(kind = channel.kind, series = episodeOf != null)
            // Choosing the film that is already running must not jump back to the last saved point.
            val running = player.value.let { it.channel?.id == channel.id && it.message == null && (it.playing || it.buffering) }
            if (!(running && channel.kind == Kind.VOD)) {
                engine.play(channel, if (channel.kind == Kind.VOD) dao.resumePosition(channel.playlistId, channel.key) ?: 0 else 0, repo.drm(channel.playlistId))
            }
            starting = false
            val now = channel.playlistId to channel.key
            current?.takeIf { it != now }?.let { before = it }
            current = now
            dao.addHistory(channel.playlistId, channel.key)
            app.prefs.update { it.copy(lastChannelId = channel.id, playlistId = channel.playlistId) }
            started(channel.kind)
        }
    }

    /** Switches section; whatever plays from another one stops. */
    fun section(kind: Int) {
        if (player.value.channel.let { it != null && it.kind != kind }) engine.stop()
        if (browse.value.kind != kind) browse.value = Browse(kind = kind)
    }

    fun playLast() {
        viewModelScope.launch {
            val id = app.prefs.flow.first().lastChannelId
            if (id > 0) play(id)
        }
    }

    fun zap(step: Int) {
        viewModelScope.launch {
            val current = player.value.channel ?: return@launch playLast()
            val ids = dao.ids(idsSql(zapQuery))
            if (ids.isEmpty()) return@launch
            val at = ids.indexOf(current.id)
            play(ids[Math.floorMod(if (at < 0) 0 else at + step, ids.size)], zapQuery)
        }
    }

    fun playNumber(number: Int) {
        viewModelScope.launch {
            val id = dao.channelByNumber(playlistId.value, number, browse.value.kind)
            if (id != null) play(id) else status.value = tr("No channel %s", number)
        }
    }

    // ---- Channels ----

    fun toggleFavourite(row: ChannelRow) = viewModelScope.launch { repo.setFavourite(row, !row.favourite) }
    fun moveFavourite(row: ChannelRow, by: Int) = viewModelScope.launch { repo.moveFavourite(row.playlistId, row.key, by) }
    fun toggleHidden(row: ChannelRow) = viewModelScope.launch { repo.setHidden(row, !row.hidden) }
    fun setGroupHidden(group: String, hidden: Boolean) = viewModelScope.launch {
        // Do not leave the list showing a category that was just hidden.
        if (hidden && browse.value.group == group) browse.value = unfiltered()
        repo.setGroupHidden(playlistId.value, group, hidden)
    }
    /** Counts addresses played without a playlist, so the screens know to show the player. */
    val addressPlayed = MutableStateFlow(0)

    /** Plays one address. Nothing about it is remembered: it belongs to no playlist. */
    fun playAddress(address: String, source: UrlSource = UrlSource.TYPED): Boolean {
        val url = address.trim()
        if (!UrlPolicy.isAllowed(url, source)) {
            status.value = tr("That address is not allowed.")
            return false
        }
        // Only the server or file name is shown: the address itself may hold a password.
        val name = Uri.parse(url).let { it.host?.takeIf(String::isNotEmpty) ?: it.lastPathSegment }.orEmpty()
        engine.play(
            Channel(playlistId = 0, key = "", name = name, search = "", grp = "", url = url, tvgId = null, tvgName = null,
                logo = null, number = 0, shift = 0.0, userAgent = null, referrer = null, headers = null),
        )
        addressPlayed.value++
        return true
    }

    fun setGroups(groups: Collection<String>, hidden: Boolean) = viewModelScope.launch {
        browse.value = unfiltered()
        groups.forEach { repo.setGroupHidden(playlistId.value, it, hidden) }
    }
    fun moveGroups(groups: Collection<String>, kind: Int) = viewModelScope.launch {
        browse.value = unfiltered()
        groups.forEach { repo.setGroupKind(playlistId.value, it, kind) }
    }

    fun renameGroup(group: String, newName: String) = viewModelScope.launch {
        if (browse.value.group == group) browse.value = unfiltered()
        repo.renameGroup(playlistId.value, group, newName)
    }
    fun setGroupKind(group: String, kind: Int) = viewModelScope.launch {
        if (browse.value.group == group) browse.value = unfiltered()
        repo.setGroupKind(playlistId.value, group, kind)
    }
    fun moveChannel(row: ChannelRow, group: String) = viewModelScope.launch { repo.moveChannel(row.playlistId, row.key, group) }
    fun setChannelKind(row: ChannelRow, kind: Int) = viewModelScope.launch { repo.setChannelKind(row.playlistId, row.key, kind) }
    fun resetChannel(row: ChannelRow) = viewModelScope.launch { repo.resetChannel(row.playlistId, row.key) }
    fun resetCategories() = viewModelScope.launch {
        browse.value = unfiltered()
        repo.resetCategories(playlistId.value)
    }
    fun selectPlaylist(id: Long) = viewModelScope.launch {
        browse.value = Browse()
        app.prefs.update { it.copy(playlistId = id) }
    }
    fun update(change: (Settings) -> Settings) = viewModelScope.launch { app.prefs.update(change) }
    fun show(filter: Filter, group: String = "", kind: Int = browse.value.kind) {
        titleAt = 0
        val half = allGroups.value.firstOrNull { filter == Filter.GROUP && it.grp == group && it.kind == kind }
        browse.update {
            // A category with only films, or only shows, opens on that tab.
            val series = if (half?.films == 0) true else if (half?.shows == 0) false else it.kind == kind && it.series
            Browse(filter, group, kind = kind, series = series)
        }
    }

    // ---- Reminders ----

    val reminders = dao.reminders().stateIn(viewModelScope, SharingStarted.Eagerly, emptyList())
    val reminderBanners get() = app.reminders.banners

    /** A channel asked for from a reminder; the interface on screen shows it its own way. */
    val watchRequest = MutableStateFlow<Long?>(null)

    fun watchChannel(playlistId: Long, key: String) {
        // The channel's id changes with every refresh; its key does not.
        app.scope.launch { dao.channelId(playlistId, key)?.let { watchRequest.value = it } }
    }

    /** A newer version found by the check at start; shown once. */
    val newVersion = MutableStateFlow<String?>(null)

    init {
        viewModelScope.launch {
            val saved = app.prefs.flow.first()
            val now = System.currentTimeMillis()
            if (!UpdateCheck.due(saved.checkForUpdates, saved.lastUpdateCheck, now)) return@launch
            app.prefs.update { it.copy(lastUpdateCheck = now) }
            newVersion.value = withContext(Dispatchers.IO) {
                // Offline, refused or rate-limited: only the log hears of it.
                runCatching {
                    val request = Request.Builder().url(UpdateCheck.LIST).header("User-Agent", "QuackTV").build()
                    app.http.newCall(request).execute().use { response ->
                        // peekBody caps what is read, whatever the server sends.
                        if (!response.isSuccessful) null
                        else UpdateCheck.newer(response.peekBody(4L * 1024 * 1024).string(), "android-v", BuildConfig.VERSION_NAME)
                    }
                }.getOrNull()
            }
        }
    }

    fun toggleReminder(row: ChannelRow, airing: Airing) = app.scope.launch {
        if (reminders.value.any { it.playlistId == row.playlistId && it.key == row.key && it.start == airing.start }) {
            app.reminders.remove(row.playlistId, row.key, airing.start)
        } else {
            app.reminders.add(row.playlistId, row.key, airing.start, airing.title)
        }
    }

    fun removeReminder(r: PendingReminder) = app.scope.launch { app.reminders.remove(r.playlistId, r.key, r.start) }
    fun dismissReminder(r: PendingReminder) = app.reminders.dismiss(r.notificationId)

    // ---- Guide ----

    /** Programmes of one channel overlapping [from, to), in the channel's own (shifted) time. */
    suspend fun schedule(row: ChannelRow, from: Long, to: Long, limit: Int = 200): List<Airing> {
        val epg = row.epgId ?: return emptyList()
        val shift = (row.shift * 3600).toLong() + settings.value.guideOffsetHours * 3600L
        return dao.schedule(row.playlistId, epg, from - shift, to - shift, limit).map { it.copy(start = it.start + shift, stop = it.stop + shift) }
    }

    /** The programme on air and the one after. */
    suspend fun nowNext(row: ChannelRow): List<Airing> {
        val now = System.currentTimeMillis() / 1000
        return schedule(row, now, now + 48 * 3600, 2)
    }

    suspend fun row(channelId: Long): ChannelRow? {
        val channel = dao.channel(channelId) ?: return null
        return dao.channelRows(rowsSql(ChannelQuery(channel.playlistId, Filter.ALL, search = channel.name)))
            .firstOrNull { it.id == channelId }
    }

    /** Ticks each minute, only while something is collecting it. */
    val minute = flow {
        while (true) {
            val now = System.currentTimeMillis()
            emit(now / 1000)
            kotlinx.coroutines.delay(60_000 - now % 60_000)
        }
    }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(), System.currentTimeMillis() / 1000)

    suspend fun searchGuide(text: String) = repo.searchGuide(playlistId.value, text)
    suspend fun guideChannels(playlistId: Long): List<GuideChannel> = dao.guideChannels(playlistId)
    fun setMapping(row: ChannelRow, xmltvId: String?) = viewModelScope.launch { repo.setMapping(row.playlistId, row.key, xmltvId) }

    // ---- Playlists ----

    fun form(p: Playlist): PlaylistForm {
        val source = Vault.open(p.source)
        val drm = p.drm?.let { DrmSettings.fromJson(Vault.open(it)) }
        val form = PlaylistForm(
            p.id, p.name, source, Vault.open(p.epgOverride), p.refreshHours, p.epgHours,
            drmSystem = drm?.system.orEmpty(), license = drm?.license.orEmpty(), licenseHeaders = drm?.headers.orEmpty(),
        )
        // An Xtream login is edited as its parts: the address would show the password.
        val account = XtreamAccount.parse(source) ?: return form
        return form.copy(source = "", xtream = true, server = account.server, user = account.user, password = account.password)
    }

    /** @return false when the address is not usable, with the reason in [status]. */
    fun save(form: PlaylistForm): Boolean {
        var source = form.source.trim()
        val guide = form.guide.trim()
        if (form.xtream) {
            source = XtreamAccount.from(form.server, form.user.trim(), form.password)?.source ?: run {
                status.value = tr("Enter the server, username and password.")
                return false
            }
        } else if (!UrlPolicy.isAllowed(source) || !(source.startsWith("content:") || source.startsWith("file:") || UrlPolicy.isRemote(source))) {
            status.value = tr("Enter an http(s) address or pick a file.")
            return false
        }
        if (splitGuides(guide).any { !(UrlPolicy.isRemote(it) || it.startsWith("content:")) }) {
            status.value = tr("The guide address must start with http:// or https://.")
            return false
        }
        val drm = if (form.drmSystem.isEmpty()) null else DrmSettings(form.drmSystem, form.license.trim(), form.licenseHeaders.trim())
        drm?.problem()?.let {
            status.value = tr(it)
            return false
        }
        val name = form.name.trim().ifEmpty { tr("Playlist") }
        viewModelScope.launch {
            val id = if (form.id == 0L) {
                repo.addPlaylist(name, source, form.refreshHours, guide)
            } else {
                repo.editPlaylist(form.id, name, source, form.refreshHours, guide, form.guideHours)
                form.id
            }
            repo.setDrm(id, drm)
            app.prefs.update { it.copy(playlistId = id) }
            refresh(id, added = form.id == 0L)
        }
        return true
    }

    /** Keeps read access to a picked file across restarts. */
    fun keepAccess(uri: Uri) {
        runCatching { app.contentResolver.takePersistableUriPermission(uri, Intent.FLAG_GRANT_READ_URI_PERMISSION) }
    }

    fun delete(id: Long) = viewModelScope.launch {
        if (player.value.channel?.playlistId == id) engine.stop()
        dao.deletePlaylist(id)
    }

    // The application scope: an import must finish even if the screen is rebuilt or closed.
    fun refresh(id: Long, added: Boolean = false) = work(tr("Importing playlist…")) {
        val result = try {
            repo.refreshPlaylist(id) { status.value = tr("Importing playlist… %s channels", it) }
        } catch (e: app.quacktv.core.LoginRefusedException) {
            // A new login the provider rejects is not kept.
            if (added) dao.deletePlaylist(id)
            throw e
        }
        val skipped = if (result.rejected > 0) ", " + tr("%s skipped", result.rejected) else ""
        val summary = tr("%s channels", result.channels) + skipped
        status.value = summary
        val playlist = dao.playlist(id)
        if (playlist != null && repo.guideSources(playlist).isNotEmpty()) {
            status.value = "$summary. " + tr("Loading the guide…")
            val guide = repo.refreshGuide(id)
            status.value = "$summary. " + (guide.programmes?.let { tr("%s programmes", it) } ?: tr("Guide unchanged")) + failedText(guide)
        }
    }

    fun refreshGuide(id: Long) = work(tr("Loading the guide…")) {
        val guide = repo.refreshGuide(id, force = true)
        status.value = tr("%s programmes, %s channels with a guide", guide.programmes ?: 0, repo.matchGuide(id)) + failedText(guide)
    }

    private fun failedText(guide: GuideResult) =
        if (guide.failed.isEmpty()) "" else ". " + tr("Guides not loaded: %s", guide.failed.joinToString())

    private fun work(title: String, block: suspend () -> Unit) {
        app.scope.launch {
            busy.value = true
            status.value = title
            try {
                block()
            } catch (e: kotlin.coroutines.cancellation.CancellationException) {
                throw e
            } catch (e: Exception) {
                app.log.write("$title ${e.javaClass.simpleName}: ${e.message}")
                // Only our own messages are shown: library errors can contain the address.
                status.value = if (e is app.quacktv.core.PlaylistException || e is app.quacktv.core.GuideException) {
                    tr(e.message.orEmpty())
                } else {
                    tr("That did not work. You can export the log in Settings.")
                }
            } finally {
                busy.value = false
            }
        }
    }

    // ---- Data ----

    fun export(uri: Uri, includeAddresses: Boolean) = work(tr("Exporting…")) {
        val text = Backup.export(repo, settings.value, includeAddresses)
        app.contentResolver.openOutputStream(uri, "wt")!!.use { it.write(text.toByteArray()) }
        status.value = tr("Backup saved")
    }

    /** What the last restore did, shown until dismissed: the settings screen has no status line. */
    val restored = MutableStateFlow<String?>(null)

    fun import(uri: Uri) = work(tr("Restoring…")) {
        val text = app.contentResolver.openInputStream(uri)!!.use { it.readNBytesLimited(4 * 1024 * 1024) }
        val result = Backup.import(repo, app.prefs, text)
        result.ids.forEach { refresh(it) }
        restored.value = listOfNotNull(
            tr("Playlists restored: %s", result.added),
            if (result.updated > 0) tr("Playlists updated: %s", result.updated) else null,
            if (result.skipped > 0) {
                tr("Not restored: %s. The backup holds no address for them. Add each playlist with the same name, then restore again.", result.skipped)
            } else null,
        ).joinToString("\n")
    }

    fun exportLog(uri: Uri) = work(tr("Exporting log…")) {
        app.contentResolver.openOutputStream(uri, "wt")!!.use { it.write(app.log.read().toByteArray()) }
        status.value = tr("Log saved")
    }

    fun clearCache() = work(tr("Clearing cache…")) {
        kotlinx.coroutines.withContext(kotlinx.coroutines.Dispatchers.IO) {
            app.cacheDir.listFiles()?.forEach { it.deleteRecursively() }
        }
        coil3.SingletonImageLoader.get(app).memoryCache?.clear()
        dao.clearHistory()
        dao.clearAllResume()
        status.value = tr("Cache and history cleared")
    }

    init {
        // Only what existed at start: a playlist added later is imported by save().
        app.scope.launch { repo.refreshDue(app.log::write) }
    }
}

private fun java.io.InputStream.readNBytesLimited(limit: Int): String {
    val out = java.io.ByteArrayOutputStream()
    val buffer = ByteArray(8192)
    while (true) {
        val n = read(buffer)
        if (n < 0) break
        require(out.size() + n <= limit) { tr("The file is too large.") }
        out.write(buffer, 0, n)
    }
    return out.toString("UTF-8")
}
