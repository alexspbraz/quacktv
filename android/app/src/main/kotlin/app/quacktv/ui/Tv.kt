package app.quacktv.ui

import app.quacktv.tr
import android.app.Activity
import android.os.SystemClock
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.focusGroup
import androidx.compose.foundation.focusable
import androidx.compose.foundation.gestures.BringIntoViewSpec
import androidx.compose.foundation.gestures.LocalBringIntoViewSpec
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Alignment
import androidx.compose.ui.ExperimentalComposeUiApi
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusDirection
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusProperties
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.focusRestorer
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.nativeKeyCode
import androidx.compose.ui.input.key.onPreviewKeyEvent
import androidx.compose.ui.input.key.type
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Density
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.paging.compose.collectAsLazyPagingItems
import androidx.tv.material3.Surface
import androidx.tv.material3.Text as TvText
import app.quacktv.core.Kind
import app.quacktv.core.RemoteAction
import app.quacktv.core.remoteAction
import app.quacktv.data.Airing
import app.quacktv.data.ChannelRow
import app.quacktv.data.Filter

private enum class Screen(val label: String) {
    HOME("Home"), LIVE("Live TV"), VOD("Movies & Series"), RADIO("Radio & Music"), GUIDE("TV Guide"), PLAYLISTS("Playlists"), SETTINGS("Settings")
}

/** Keeps the focused row about a third of the way down, so what comes next is always visible. */
@kotlin.OptIn(androidx.compose.foundation.ExperimentalFoundationApi::class)
private val pivot = object : BringIntoViewSpec {
    override fun calculateScrollDistance(offset: Float, size: Float, containerSize: Float): Float =
        offset - (containerSize * 0.3f).coerceAtMost((containerSize - size).coerceAtLeast(0f))
}

/** The interface for a screen across the room, driven only by a remote. */
@kotlin.OptIn(androidx.compose.foundation.ExperimentalFoundationApi::class)
@Composable
fun TvRoot(vm: AppViewModel, startOnLive: Boolean, onVideoVisible: (Boolean) -> Unit) {
    // Larger text than a phone, for reading from the sofa.
    val density = LocalDensity.current
    val tvColors = androidx.tv.material3.darkColorScheme(
        surface = Color(0xFF1B2029), onSurface = Color(0xFFE8EAED),
        inverseSurface = Accent, inverseOnSurface = Color.Black,
        background = Color(0xFF0E1116), onBackground = Color(0xFFE8EAED),
    )
    androidx.tv.material3.MaterialTheme(colorScheme = tvColors) {
        CompositionLocalProvider(
            LocalDensity provides Density(density.density, density.fontScale * 1.15f),
            LocalBringIntoViewSpec provides pivot,
        ) {
            TvScreens(vm, startOnLive, onVideoVisible)
        }
    }
}

@kotlin.OptIn(ExperimentalComposeUiApi::class)
@Composable
private fun TvScreens(vm: AppViewModel, startOnLive: Boolean, onVideoVisible: (Boolean) -> Unit) {
    var screen by rememberSaveable { mutableStateOf(if (startOnLive) Screen.LIVE else Screen.HOME) }
    val settings by vm.settings.collectAsStateWithLifecycle()
    val context = LocalContext.current
    // With the poster grid, films have a screen of their own; as a list they lie over the picture as before.
    val player = screen == Screen.LIVE || screen == Screen.RADIO || (screen == Screen.VOD && !settings.posterGrid)
    LaunchedEffect(player) { onVideoVisible(player) }
    val kinds by vm.kinds.collectAsStateWithLifecycle()
    /** Where Back goes from the picture. */
    var returnTo by rememberSaveable { mutableStateOf(Screen.HOME) }

    fun watch(id: Long) {
        vm.play(id)
        returnTo = if (screen == Screen.VOD) Screen.VOD else Screen.HOME
        screen = Screen.LIVE
    }
    val addressPlayed by vm.addressPlayed.collectAsStateWithLifecycle()
    var addressShown by rememberSaveable { mutableStateOf(0) }
    LaunchedEffect(addressPlayed) {
        if (addressPlayed > addressShown) screen = Screen.LIVE
        addressShown = addressPlayed
    }

    // Before the full-screen return, so it also shows over the picture.
    ReminderBanner(vm) { watch(it) }

    // All three are the full-screen player; they differ in which list lies over it.
    if (player) {
        TvLive(vm, grid = { screen = Screen.VOD }) {
            screen = returnTo
            returnTo = Screen.HOME
        }
        return
    }

    var exitAt by remember { mutableStateOf(0L) }
    val exitHint = tr("Press Back again to leave")
    LaunchedEffect(exitAt) {
        kotlinx.coroutines.delay(2500)
        vm.status.compareAndSet(exitHint, null)
    }
    BackHandler {
        when {
            screen != Screen.HOME -> screen = Screen.HOME
            SystemClock.elapsedRealtime() - exitAt < 2500 -> (context as Activity).finish()
            else -> {
                exitAt = SystemClock.elapsedRealtime()
                vm.status.value = exitHint
            }
        }
    }

    val menu = remember { Screen.entries.associateWith { FocusRequester() } }
    // Also after a screen change started from the content: the focused item is gone, so park on the menu.
    // The poster screen takes the focus itself.
    LaunchedEffect(screen) {
        withFrameNanos {}
        if (screen != Screen.VOD) runCatching { menu.getValue(screen).requestFocus() }
    }
    val margin = if (settings.overscan) PaddingValues(horizontal = 40.dp, vertical = 24.dp) else PaddingValues(8.dp)

    Row(Modifier.fillMaxSize().padding(margin)) {
        Column(Modifier.width(170.dp).focusRestorer(), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Text("QuackTV", Modifier.padding(12.dp), color = MaterialTheme.colorScheme.primary, style = MaterialTheme.typography.titleLarge)
            Screen.entries.filter { (it != Screen.VOD || Kind.VOD in kinds) && (it != Screen.RADIO || Kind.RADIO in kinds) }.forEach { item ->
                Surface(onClick = {
                    when (item) {
                        Screen.LIVE, Screen.GUIDE -> vm.section(Kind.LIVE)
                        Screen.VOD -> vm.section(Kind.VOD)
                        Screen.RADIO -> vm.section(Kind.RADIO)
                        else -> {}
                    }
                    screen = item
                }, modifier = Modifier.fillMaxWidth().focusRequester(menu.getValue(item)).testTag("menu-${item.name}")) {
                    TvText((if (item == screen) "▌ " else "   ") + tr(item.label), Modifier.padding(horizontal = 8.dp, vertical = 12.dp))
                }
            }
        }
        Box(Modifier.weight(1f).fillMaxHeight().padding(start = 24.dp)) {
            when (screen) {
                Screen.HOME -> TvHome(vm, ::watch, { filter, group, kind ->
                    vm.section(kind)
                    vm.show(filter, group, kind)
                    returnTo = Screen.HOME
                    screen = if (kind == Kind.VOD && settings.posterGrid) Screen.VOD else Screen.LIVE
                }) { screen = Screen.PLAYLISTS }
                Screen.GUIDE -> TvGuide(vm, ::watch)
                Screen.PLAYLISTS -> PlaylistsPane(vm, Modifier.fillMaxSize())
                Screen.SETTINGS -> {
                    val items = settingItems(vm)
                    val status by vm.status.collectAsStateWithLifecycle()
                    Column {
                        status?.let { Text(it, color = MaterialTheme.colorScheme.primary) }
                        LazyColumn(Modifier.fillMaxSize()) { items(items) { Line(it.title, value = it.value, onClick = it.onClick) } }
                    }
                }
                Screen.VOD -> TvFilms(vm, ::watch)
                Screen.LIVE, Screen.RADIO -> {}
            }
        }
    }
}

@Composable
private fun Card(vm: AppViewModel, title: String, subtitle: String? = null, logo: String? = null, onClick: () -> Unit) {
    val settings by vm.settings.collectAsStateWithLifecycle()
    Surface(onClick = onClick, modifier = Modifier.width(210.dp).height(96.dp)) {
        Row(Modifier.fillMaxSize().padding(12.dp), verticalAlignment = Alignment.CenterVertically) {
            if (logo != null) {
                Logo(logo, title, settings.showLogos)
                Box(Modifier.width(10.dp))
            }
            Column {
                TvText(title, maxLines = 2, overflow = TextOverflow.Ellipsis)
                subtitle?.let { TvText(it, maxLines = 1, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.bodySmall) }
            }
        }
    }
}

@kotlin.OptIn(ExperimentalComposeUiApi::class)
@Composable
private fun <T> Shelf(title: String, items: List<T>, card: @Composable (T) -> Unit) {
    if (items.isEmpty()) return
    Text(title, Modifier.padding(top = 16.dp, bottom = 6.dp), color = MaterialTheme.colorScheme.primary, style = MaterialTheme.typography.titleMedium)
    // The padding leaves room for the focused card to grow.
    LazyRow(Modifier.focusRestorer(), contentPadding = PaddingValues(8.dp), horizontalArrangement = Arrangement.spacedBy(14.dp)) {
        items(items) { card(it) }
    }
}

@Composable
private fun TvHome(vm: AppViewModel, watch: (Long) -> Unit, browse: (Filter, String, Int) -> Unit, addPlaylist: () -> Unit) {
    val playlists by vm.playlists.collectAsStateWithLifecycle()
    val playlist by vm.playlistId.collectAsStateWithLifecycle()
    val settings by vm.settings.collectAsStateWithLifecycle()
    val groups by vm.allGroups.collectAsStateWithLifecycle()
    val kinds by vm.kinds.collectAsStateWithLifecycle()
    val busy by vm.busy.collectAsStateWithLifecycle()
    val status by vm.status.collectAsStateWithLifecycle()
    val recent by produceState(emptyList<ChannelRow>(), playlist, busy) { value = vm.rows(Filter.RECENT) }
    val favourites by produceState(emptyList<ChannelRow>(), playlist, busy) { value = vm.rows(Filter.FAVOURITES) }
    var categories by remember { mutableStateOf(false) }
    if (categories) CategoriesDialog(vm) { categories = false }
    val last by produceState<ChannelRow?>(null, settings.lastChannelId, busy) { value = vm.row(settings.lastChannelId) }

    LazyColumn(Modifier.fillMaxSize()) {
        item {
            Column {
                status?.let { Text(it) }
                if (playlists.isEmpty()) {
                    Shelf(tr("Get started"), listOf(tr("Add a playlist"))) { Card(vm, it, onClick = addPlaylist) }
                }
                Shelf(tr("Continue watching"), listOfNotNull(last)) { Card(vm, it.name, tr("Resume"), it.logo) { watch(it.id) } }
                Shelf(tr("Recently watched"), recent) { Card(vm, it.name, it.grp, it.logo) { watch(it.id) } }
                Shelf(tr("Favourites"), favourites) { Card(vm, it.name, it.grp, it.logo) { watch(it.id) } }
                for (kind in kinds) {
                    Shelf(tr("%s categories", sectionName(kind)), groups.filter { !it.hidden && it.kind == kind }) { g ->
                        Card(vm, g.grp, "${g.count}") { browse(Filter.GROUP, g.grp, kind) }
                    }
                }
                if (playlists.isNotEmpty()) {
                    Shelf(tr("Everything"), kinds) { kind -> Card(vm, allName(kind)) { browse(Filter.ALL, "", kind) } }
                }
                Shelf(tr("Manage"), if (groups.isEmpty()) emptyList() else listOf(tr("✎ Edit categories"))) { Card(vm, it) { categories = true } }
                if (playlists.size > 1) {
                    Shelf(tr("Playlists"), playlists) { p -> Card(vm, p.name, if (p.id == playlist) tr("In use") else null) { vm.selectPlaylist(p.id) } }
                }
            }
        }
    }
}

@Composable
private fun TvGuide(vm: AppViewModel, watch: (Long) -> Unit) {
    var search by remember { mutableStateOf(false) }
    val focus = remember { FocusRequester() }
    if (search) GuideSearchDialog(vm, { search = false; watch(it) }) { search = false }
    Column(Modifier.fillMaxSize()) {
        Row(horizontalArrangement = Arrangement.spacedBy(12.dp), verticalAlignment = Alignment.CenterVertically) {
            Surface(onClick = { search = true }) { TvText(tr("Search programmes"), Modifier.padding(12.dp)) }
            Text(tr("OK: watch · hold OK: details · CH±: page"), style = MaterialTheme.typography.bodySmall)
        }
        GuideGrid(vm, Modifier.fillMaxSize().padding(top = 8.dp), channelWidth = 180.dp, spanSeconds = 3 * 3600L, rowHeight = 52.dp, focus = focus, onPlay = watch)
    }
}

@Composable
private fun TvButton(text: String, modifier: Modifier = Modifier, selected: Boolean = false, onClick: () -> Unit) {
    Surface(onClick = onClick, modifier = modifier) {
        TvText((if (selected) "▌ " else "") + text, Modifier.padding(horizontal = 14.dp, vertical = 10.dp), maxLines = 1, overflow = TextOverflow.Ellipsis)
    }
}

/** The films screen: a switch and a category chooser above the posters. */
@Composable
@kotlin.OptIn(ExperimentalComposeUiApi::class)
private fun TvFilms(vm: AppViewModel, watch: (Long) -> Unit) {
    val browse by vm.browse.collectAsStateWithLifecycle()
    val groups by vm.groups.collectAsStateWithLifecycle()
    var choosing by remember { mutableStateOf(false) }
    val first = remember { FocusRequester() }
    // The posters take the focus when they arrive; until then, and when there are none, the switch has it.
    LaunchedEffect(Unit) { withFrameNanos {}; runCatching { first.requestFocus() } }
    val choices = listOf(Filter.ALL to "", Filter.FAVOURITES to "", Filter.RECENT to "") + groups.filter { !it.hidden }.map { Filter.GROUP to it.grp }
    fun name(filter: Filter, group: String) = when (filter) {
        Filter.ALL -> allName(Kind.VOD)
        Filter.FAVOURITES -> tr("Favourites")
        Filter.RECENT -> tr("Recently watched")
        Filter.HIDDEN -> tr("Hidden")
        Filter.GROUP -> group
    }
    if (choosing) {
        CategoryChooser(choices.map { name(it.first, it.second) }, { choosing = false }) {
            vm.show(choices[it].first, choices[it].second)
            choosing = false
        }
    }
    // Down on the last row stays there; without this it jumps to a menu item lower on the screen.
    Column(Modifier.fillMaxSize().focusProperties { exit = { if (it == FocusDirection.Down) FocusRequester.Cancel else FocusRequester.Default } }.focusGroup()) {
        if (browse.show == null) {
            Row(Modifier.padding(4.dp), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                TvButton(tr("Films"), Modifier.focusRequester(first), selected = !browse.series) { vm.showSeries(false) }
                TvButton(tr("Series"), selected = browse.series) { vm.showSeries(true) }
                TvButton(tr("List view")) { vm.update { it.copy(posterGrid = false) } }
                TvButton(name(browse.filter, browse.group) + " ▾", Modifier.weight(1f, fill = false)) { choosing = true }
            }
        }
        Titles(vm, Modifier.fillMaxSize(), grid = true, remote = true, cell = 120.dp, onPlay = watch)
    }
}

private enum class Overlay { NONE, BANNER, CHANNELS, OPTIONS }

/** Full-screen live television. The video is always there; everything else lies on top and goes away. */
@Composable
private fun TvLive(vm: AppViewModel, grid: () -> Unit, exit: () -> Unit) {
    val state by vm.player.collectAsStateWithLifecycle()
    var overlay by remember { mutableStateOf(Overlay.NONE) }
    var digits by remember { mutableStateOf("") }
    var touched by remember { mutableIntStateOf(0) }
    val root = remember { FocusRequester() }

    // Nothing to show yet: open the list.
    LaunchedEffect(Unit) {
        kotlinx.coroutines.delay(300)
        if (vm.player.value.channel == null && !vm.starting) overlay = Overlay.CHANNELS
    }
    LaunchedEffect(overlay) {
        if (overlay == Overlay.NONE || overlay == Overlay.BANNER) {
            withFrameNanos {}
            runCatching { root.requestFocus() }
        }
    }
    LaunchedEffect(state.channel?.id) {
        if (state.channel != null && overlay != Overlay.CHANNELS) overlay = Overlay.BANNER
        touched++
    }
    LaunchedEffect(overlay, touched) {
        if (overlay == Overlay.BANNER) {
            kotlinx.coroutines.delay(5000)
            overlay = Overlay.NONE
        }
    }
    LaunchedEffect(digits) {
        if (digits.isNotEmpty()) {
            kotlinx.coroutines.delay(1500)
            digits.toIntOrNull()?.let(vm::playNumber)
            digits = ""
        }
    }

    BackHandler { if (overlay == Overlay.NONE) exit() else overlay = Overlay.NONE }
    if (overlay == Overlay.OPTIONS) PlaybackDialog(vm) { overlay = Overlay.NONE }

    Box(
        Modifier.fillMaxSize()
            .testTag("tv-live")
            .onPreviewKeyEvent { event ->
                // While the list or options are open they handle the D-pad themselves.
                if (overlay == Overlay.CHANNELS || overlay == Overlay.OPTIONS) return@onPreviewKeyEvent false
                val action = remoteAction(event.key.nativeKeyCode, state.seekable) ?: return@onPreviewKeyEvent false
                if (event.type != KeyEventType.KeyDown) return@onPreviewKeyEvent true
                touched++
                when (action) {
                    RemoteAction.ShowBanner -> overlay = if (overlay == Overlay.BANNER) Overlay.CHANNELS else Overlay.BANNER
                    RemoteAction.ChannelList -> overlay = Overlay.CHANNELS
                    RemoteAction.QuickSettings -> overlay = Overlay.OPTIONS
                    RemoteAction.NextChannel -> vm.zap(1)
                    RemoteAction.PreviousChannel -> vm.zap(-1)
                    RemoteAction.LastChannel -> vm.playLastChannel()
                    RemoteAction.PlayPause -> { vm.engine.togglePause(); overlay = Overlay.BANNER }
                    RemoteAction.Stop -> { vm.engine.stop(); exit() }
                    is RemoteAction.Digit -> if (digits.length < 5) digits += action.value
                    is RemoteAction.Seek -> { vm.engine.seekBy(action.seconds * 1000L); overlay = Overlay.BANNER }
                }
                true
            }
            .focusRequester(root)
            .focusable(),
    ) {
        Video(vm, Modifier.fillMaxSize())
        if (digits.isNotEmpty()) {
            Text(
                digits, Modifier.align(Alignment.TopEnd).padding(40.dp).background(Color.Black.copy(alpha = 0.8f)).padding(20.dp),
                color = Color.White, style = MaterialTheme.typography.displaySmall,
            )
        }
        if (overlay == Overlay.BANNER) Banner(vm, Modifier.align(Alignment.BottomCenter))
        if (overlay == Overlay.CHANNELS) ChannelOverlay(vm, grid) { overlay = Overlay.BANNER }
    }
}

@Composable
private fun Banner(vm: AppViewModel, modifier: Modifier) {
    val state by vm.player.collectAsStateWithLifecycle()
    val minute by vm.minute.collectAsStateWithLifecycle()
    val channel = state.channel ?: return
    val info by produceState<Pair<ChannelRow?, List<Airing>>>(null to emptyList(), channel.id, minute) {
        val row = vm.row(channel.id)
        value = row to row?.let { vm.nowNext(it) }.orEmpty()
    }
    val (row, airings) = info
    val settings by vm.settings.collectAsStateWithLifecycle()
    Row(modifier.fillMaxWidth().background(Color.Black.copy(alpha = 0.8f)).padding(horizontal = 48.dp, vertical = 24.dp), verticalAlignment = Alignment.CenterVertically) {
        Logo(row?.logo, channel.name, settings.showLogos, 72.dp)
        Column(Modifier.padding(start = 20.dp).weight(1f)) {
            Text(if (channel.playlistId == 0L) channel.name else "${channel.number}  ${channel.name}", color = Color.White, style = MaterialTheme.typography.headlineSmall)
            val now = airings.firstOrNull()?.takeIf { it.start <= minute }
            if (now != null) {
                Text("${timeText(now.start)} – ${timeText(now.stop)}  ${now.title}", color = Color.White, maxLines = 1)
                LinearProgressIndicator(progress = { progress(now, minute) }, Modifier.fillMaxWidth().padding(vertical = 4.dp).height(4.dp), drawStopIndicator = {})
            }
            airings.firstOrNull { it.start > minute }?.let { Text(tr("Next %s", "${timeText(it.start)}  ${it.title}"), color = Color.LightGray, maxLines = 1) }
            SeekBar(vm, Modifier.padding(vertical = 8.dp), touch = false, color = Color.White)
        }
        Text(
            if (state.seekable) tr("◀ ▶ skip 10 s\nOK OK list · ▼ options") else tr("◀ channels   options ▶"),
            Modifier.padding(start = 20.dp), color = Color.LightGray,
        )
    }
}

/** The channel list over the left of the picture, with the category chooser above it. */
@kotlin.OptIn(ExperimentalComposeUiApi::class)
@Composable
private fun ChannelOverlay(vm: AppViewModel, grid: () -> Unit, chosen: () -> Unit) {
    val channels = vm.channels.collectAsLazyPagingItems()
    val browse by vm.browse.collectAsStateWithLifecycle()
    val groups by vm.groups.collectAsStateWithLifecycle()
    val playing by vm.player.collectAsStateWithLifecycle()
    val list = rememberLazyListState()
    val current = remember { FocusRequester() }
    var menu by remember { mutableStateOf<ChannelRow?>(null) }
    var placed by remember { mutableStateOf(false) }
    menu?.let { ChannelMenu(vm, it) { menu = null } }

    val categories = remember(groups) {
        listOf(Filter.ALL to "", Filter.FAVOURITES to "", Filter.RECENT to "") + groups.filter { !it.hidden }.map { Filter.GROUP to it.grp }
    }
    val categoryName = when (browse.filter) {
        Filter.ALL -> allName(browse.kind)
        Filter.FAVOURITES -> tr("Favourites")
        Filter.RECENT -> tr("Recently watched")
        Filter.HIDDEN -> tr("Hidden")
        Filter.GROUP -> browse.group
    }
    fun category(step: Int) {
        val at = categories.indexOfFirst { it.first == browse.filter && it.second == browse.group }.coerceAtLeast(0)
        val (filter, group) = categories[Math.floorMod(at + step, categories.size)]
        vm.show(filter, group)
    }

    // Start on the channel that is playing, or the first one.
    var target by remember { mutableIntStateOf(0) }
    val films = browse.kind == Kind.VOD
    LaunchedEffect(channels.itemCount > 0, browse) {
        // Films place the focus themselves.
        if (films || channels.itemCount == 0) return@LaunchedEffect
        val playingIndex = playing.channel?.let { vm.position(it.id) }?.coerceAtMost(channels.itemCount - 1) ?: 0
        target = playingIndex
        list.scrollToItem((playingIndex - 3).coerceAtLeast(0))
        withFrameNanos {}
        runCatching { current.requestFocus() }
        placed = true
    }

    Column(
        Modifier.fillMaxHeight().width(460.dp).background(Color.Black.copy(alpha = 0.88f)).padding(16.dp).testTag("tv-channels")
            .onPreviewKeyEvent { event ->
                val step = when (event.key.nativeKeyCode) {
                    android.view.KeyEvent.KEYCODE_DPAD_LEFT -> -1
                    android.view.KeyEvent.KEYCODE_DPAD_RIGHT -> 1
                    else -> return@onPreviewKeyEvent false
                }
                if (browse.show != null) return@onPreviewKeyEvent false
                // Left and right change category.
                if (event.type == KeyEventType.KeyDown) category(step)
                true
            },
    ) {
        Text("◀  $categoryName  ▶", Modifier.padding(8.dp), color = Accent, style = MaterialTheme.typography.titleMedium)
        if (films) {
            val first = remember { FocusRequester() }
            LaunchedEffect(Unit) { withFrameNanos {}; runCatching { first.requestFocus() } }
            if (browse.show == null) {
                Line(tr("Films"), Modifier.focusRequester(first), selected = !browse.series) { vm.showSeries(false) }
                Line(tr("Series"), selected = browse.series) { vm.showSeries(true) }
                Line(tr("Grid view")) {
                    vm.update { it.copy(posterGrid = true) }
                    grid()
                }
            }
            Titles(vm, Modifier.fillMaxSize(), grid = false, remote = true) {
                vm.play(it)
                chosen()
            }
        } else if (channels.itemCount == 0) {
            val empty = remember { FocusRequester() }
            LaunchedEffect(Unit) { withFrameNanos {}; runCatching { empty.requestFocus() } }
            Line(tr("Nothing here"), Modifier.focusRequester(empty)) { vm.show(Filter.ALL) }
        }
        if (!films) LazyColumn(Modifier.fillMaxSize().focusRestorer(), state = list) {
            items(channels.itemCount) { index ->
                val row = channels[index]
                ChannelLine(
                    vm, row, if (index == target) Modifier.focusRequester(current) else Modifier,
                    onLongClick = { menu = row },
                ) {
                    row?.let { vm.play(it.id) }
                    chosen()
                }
            }
        }
    }
}
