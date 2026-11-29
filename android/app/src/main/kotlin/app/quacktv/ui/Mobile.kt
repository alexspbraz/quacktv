package app.quacktv.ui

import app.quacktv.tr
import android.app.Activity
import android.content.res.Configuration
import android.media.AudioManager
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.gestures.detectVerticalDragGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.material3.AssistChip
import androidx.compose.material3.FilterChip
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.NavigationRail
import androidx.compose.material3.NavigationRailItem
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.movableContentOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.unit.dp
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.paging.compose.collectAsLazyPagingItems
import app.quacktv.core.Kind
import app.quacktv.data.Airing
import app.quacktv.data.ChannelRow
import app.quacktv.data.Filter

private fun tabOf(kind: Int) = when (kind) { Kind.VOD -> Tab.VOD; Kind.RADIO -> Tab.RADIO; else -> Tab.LIVE }
private val Tab.kind get() = when (this) { Tab.LIVE, Tab.GUIDE -> Kind.LIVE; Tab.VOD -> Kind.VOD; Tab.RADIO -> Kind.RADIO; else -> null }

private enum class Tab(val label: String, val symbol: String) {
    HOME("Home", "⌂"), LIVE("Live TV", "▶"), VOD("Movies", "▣"), RADIO("Radio", "♫"), GUIDE("Guide", "▤"), FAVOURITES("Favourites", "★"), MORE("More", "⋯")
}

@Composable
fun MobileRoot(vm: AppViewModel, startFullscreen: Boolean, onVideoVisible: (Boolean) -> Unit) {
    var tab by rememberSaveable { mutableStateOf(Tab.HOME) }
    var fullscreen by rememberSaveable { mutableStateOf(startFullscreen) }
    val wide = LocalConfiguration.current.screenWidthDp >= 600

    val videoVisible = fullscreen || tab == Tab.LIVE || tab == Tab.VOD || tab == Tab.RADIO
    LaunchedEffect(videoVisible) { onVideoVisible(videoVisible) }

    fun watch(id: Long) = vm.play(id) { kind -> tab = tabOf(kind) }
    val addressPlayed by vm.addressPlayed.collectAsStateWithLifecycle()
    var addressShown by rememberSaveable { mutableStateOf(0) }
    LaunchedEffect(addressPlayed) {
        if (addressPlayed > addressShown) fullscreen = true
        addressShown = addressPlayed
    }
    // Movies and Radio appear only when the playlist has something for them.
    val kinds by vm.kinds.collectAsStateWithLifecycle()
    val tabs = Tab.entries.filter { (it != Tab.VOD || Kind.VOD in kinds) && (it != Tab.RADIO || Kind.RADIO in kinds) }
    LaunchedEffect(tab) {
        tab.kind?.let(vm::section)
    }

    // Before the full-screen return, so it also shows over the picture.
    ReminderBanner(vm) { watch(it) }
    if (fullscreen) {
        BackHandler { fullscreen = false }
        FullscreenPlayer(vm) { fullscreen = false }
        return
    }
    BackHandler(tab != Tab.HOME) { tab = Tab.HOME }

    val content: @Composable (Modifier) -> Unit = { modifier ->
        Box(modifier) {
            when (tab) {
                Tab.HOME -> Home(vm, ::watch, browse = { filter, group, kind ->
                    vm.section(kind)
                    vm.show(filter, group, kind)
                    tab = tabOf(kind)
                }) { tab = Tab.MORE }
                Tab.LIVE, Tab.VOD, Tab.RADIO -> Live(vm) { fullscreen = true }
                Tab.GUIDE -> Guide(vm, ::watch)
                Tab.FAVOURITES -> Favourites(vm, ::watch)
                Tab.MORE -> More(vm)
            }
        }
    }
    if (wide) {
        Row(Modifier.fillMaxSize().safeDrawingPadding()) {
            NavigationRail {
                tabs.forEach {
                    NavigationRailItem(tab == it, { tab = it }, { Text(it.symbol) }, label = { Text(tr(it.label)) })
                }
            }
            content(Modifier.weight(1f).fillMaxHeight())
        }
    } else {
        Scaffold(
            bottomBar = {
                NavigationBar {
                    tabs.forEach {
                        NavigationBarItem(tab == it, { tab = it }, { Text(it.symbol) }, label = { Text(tr(it.label), maxLines = 1) }, alwaysShowLabel = tabs.size <= 5)
                    }
                }
            },
        ) { padding -> content(Modifier.padding(padding).fillMaxSize()) }
    }
}

@Composable
private fun Heading(text: String) =
    Text(text, Modifier.padding(16.dp, 16.dp, 16.dp, 8.dp), style = MaterialTheme.typography.titleMedium, color = MaterialTheme.colorScheme.primary)

@Composable
private fun Home(vm: AppViewModel, watch: (Long) -> Unit, browse: (Filter, String, Int) -> Unit, addPlaylist: () -> Unit) {
    val groups by vm.allGroups.collectAsStateWithLifecycle()
    val kinds by vm.kinds.collectAsStateWithLifecycle()
    var categories by remember { mutableStateOf(false) }
    if (categories) CategoriesDialog(vm) { categories = false }
    val playlists by vm.playlists.collectAsStateWithLifecycle()
    val playlist by vm.playlistId.collectAsStateWithLifecycle()
    val player by vm.player.collectAsStateWithLifecycle()
    val settings by vm.settings.collectAsStateWithLifecycle()
    val busy by vm.busy.collectAsStateWithLifecycle()
    val status by vm.status.collectAsStateWithLifecycle()
    val recent by produceState(emptyList<ChannelRow>(), playlist, player.channel?.id, busy) { value = vm.rows(Filter.RECENT, 8) }
    val favourites by produceState(emptyList<ChannelRow>(), playlist, busy) { value = vm.rows(Filter.FAVOURITES, 8) }

    LazyColumn(Modifier.fillMaxSize()) {
        item { Text("QuackTV", Modifier.padding(16.dp), style = MaterialTheme.typography.headlineMedium) }
        status?.let { item { Text(it, Modifier.padding(horizontal = 16.dp)) } }
        if (playlists.isEmpty()) item { Line(tr("Add your first playlist"), onClick = addPlaylist) }
        else {
            if (settings.lastChannelId > 0) item { Line(tr("▶ Continue watching")) { watch(settings.lastChannelId) } }
            if (playlists.size > 1) item {
                LazyRow(Modifier.padding(horizontal = 12.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    items(playlists, key = { it.id }) { FilterChip(it.id == playlist, { vm.selectPlaylist(it.id) }, { Text(it.name) }) }
                }
            }
            if (recent.isNotEmpty()) item { Heading(tr("Recently watched")) }
            items(recent, key = { "r${it.id}" }) { row -> ChannelLine(vm, row) { watch(row.id) } }
            if (favourites.isNotEmpty()) item { Heading(tr("Favourites")) }
            items(favourites, key = { "f${it.id}" }) { row -> ChannelLine(vm, row) { watch(row.id) } }
            for (kind in kinds) {
                item { Heading(sectionName(kind)) }
                item { Line(allName(kind)) { browse(Filter.ALL, "", kind) } }
                items(groups.filter { !it.hidden && it.kind == kind }, key = { "g$kind/${it.grp}" }) { g ->
                    Line(g.grp, value = "${g.count}") { browse(Filter.GROUP, g.grp, kind) }
                }
            }
            if (groups.isNotEmpty()) item { Line(tr("✎ Edit categories")) { categories = true } }
        }
    }
}

@Composable
private fun Filters(vm: AppViewModel) {
    val browse by vm.browse.collectAsStateWithLifecycle()
    val groups by vm.groups.collectAsStateWithLifecycle()
    val settings by vm.settings.collectAsStateWithLifecycle()
    val vod = browse.kind == Kind.VOD
    LazyRow(Modifier.padding(horizontal = 12.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        // One row for everything: a second would leave little room for the posters on a small phone.
        if (vod) {
            item { FilterChip(!browse.series, { vm.showSeries(false) }, { Text(tr("Films")) }) }
            item { FilterChip(browse.series, { vm.showSeries(true) }, { Text(tr("Series")) }) }
            item { AssistChip({ vm.update { it.copy(posterGrid = !it.posterGrid) } }, { Text(if (settings.posterGrid) tr("List view") else tr("Grid view")) }) }
        }
        items(listOf(Filter.ALL to tr("All"), Filter.RECENT to tr("Recent"), Filter.HIDDEN to tr("Hidden"))) { (filter, name) ->
            FilterChip(browse.filter == filter, { vm.show(filter) }, { Text(name) })
        }
        items(groups.filter { !it.hidden }, key = { it.grp }) { g ->
            val count = if (!vod) g.count else if (browse.series) g.shows else g.films
            FilterChip(browse.filter == Filter.GROUP && browse.group == g.grp, { vm.show(Filter.GROUP, g.grp) }, { Text("${g.grp} ($count)") })
        }
    }
}

@Composable
private fun Channels(vm: AppViewModel, modifier: Modifier, watch: (Long) -> Unit) {
    val channels = vm.channels.collectAsLazyPagingItems()
    val browse by vm.browse.collectAsStateWithLifecycle()
    var menu by remember { mutableStateOf<ChannelRow?>(null) }
    menu?.let { ChannelMenu(vm, it) { menu = null } }
    val settings by vm.settings.collectAsStateWithLifecycle()
    Column(modifier) {
        // An open show has its own heading; searching and categories belong to the list it came from.
        if (browse.show == null) {
            Field(browse.search, if (browse.kind == Kind.LIVE) tr("Search channels") else tr("Search %s", sectionName(browse.kind).lowercase()), Modifier.padding(horizontal = 12.dp)) { vm.browse.value = browse.copy(search = it) }
            Filters(vm)
        }
        if (browse.kind == Kind.VOD) {
            Titles(vm, Modifier.fillMaxSize(), grid = settings.posterGrid, remote = false, onPlay = watch)
        } else LazyColumn(Modifier.fillMaxSize().testTag("channels")) {
            items(channels.itemCount) { index ->
                val row = channels[index]
                ChannelLine(
                    vm, row, onLongClick = { menu = row },
                    trailing = {
                        if (row != null) TextButton({ vm.toggleFavourite(row) }) { Text(if (row.favourite) "★" else "☆") }
                    },
                ) { row?.let { watch(it.id) } }
            }
        }
    }
}

@Composable
private fun Live(vm: AppViewModel, fullscreen: () -> Unit) {
    val landscape = LocalConfiguration.current.orientation == Configuration.ORIENTATION_LANDSCAPE
    val picture: @Composable (Modifier) -> Unit = { modifier ->
        Box(modifier) {
            Video(vm, Modifier.fillMaxSize())
            Box(Modifier.fillMaxSize().pointerInput(Unit) { detectTapGestures(onTap = { fullscreen() }) })
        }
    }
    val browse by vm.browse.collectAsStateWithLifecycle()
    val player by vm.player.collectAsStateWithLifecycle()
    val films = browse.kind == Kind.VOD
    // Movable: when the picture appears the list moves in the layout but keeps its place.
    val list = remember { movableContentOf<Modifier> { modifier -> Channels(vm, modifier) { vm.play(it) } } }
    // Choosing a channel here keeps the list on screen.
    if (films && player.channel == null) {
        // Nothing plays: the posters get the whole screen.
        list(Modifier.fillMaxSize())
    } else if (landscape) {
        Row(Modifier.fillMaxSize()) {
            list(Modifier.width(340.dp).fillMaxHeight())
            Column(Modifier.weight(1f)) {
                picture(Modifier.fillMaxWidth().aspectRatio(16f / 9f, matchHeightConstraintsFirst = false))
                NowPlaying(vm)
            }
        }
    } else {
        // Split screen and very small phones: leave the channel list room to be used.
        val height = LocalConfiguration.current.screenHeightDp
        Column(Modifier.fillMaxSize()) {
            // Posters need more room than lines.
            if (height >= if (films) 800 else 600) {
                picture(Modifier.fillMaxWidth().aspectRatio(16f / 9f))
                NowPlaying(vm)
            } else {
                // Same controls, drawn over the picture so they take no room from the list.
                Box(Modifier.fillMaxWidth().height((height / 3).dp)) {
                    picture(Modifier.fillMaxSize())
                    Column(Modifier.align(Alignment.BottomCenter).background(Color.Black.copy(alpha = 0.6f))) { NowPlaying(vm, compact = true) }
                }
            }
            list(Modifier.weight(1f))
        }
    }
}

@Composable
private fun rememberNowNext(vm: AppViewModel): Pair<ChannelRow?, List<Airing>> {
    val state by vm.player.collectAsStateWithLifecycle()
    val minute by vm.minute.collectAsStateWithLifecycle()
    val value by produceState<Pair<ChannelRow?, List<Airing>>>(null to emptyList(), state.channel?.id, minute) {
        val row = state.channel?.let { vm.row(it.id) }
        value = row to (row?.let { vm.nowNext(it) }.orEmpty())
    }
    return value
}

@Composable
private fun NowPlaying(vm: AppViewModel, compact: Boolean = false) {
    val state by vm.player.collectAsStateWithLifecycle()
    val (row, airings) = rememberNowNext(vm)
    val channel = state.channel ?: return
    var playback by remember { mutableStateOf(false) }
    var details by remember { mutableStateOf<Airing?>(null) }
    if (playback) PlaybackDialog(vm) { playback = false }
    details?.let { ProgrammeDialog(vm, row, it, onPlay = { details = null }) { details = null } }
    SeekBar(vm, Modifier.padding(horizontal = 12.dp), touch = true)
    Row(Modifier.fillMaxWidth().padding(horizontal = 8.dp), verticalAlignment = Alignment.CenterVertically) {
        Column(Modifier.weight(1f)) {
            if (!compact || airings.isEmpty()) Text(channel.name, style = MaterialTheme.typography.titleMedium, maxLines = 1)
            airings.take(if (compact) 1 else airings.size).forEachIndexed { i, a ->
                TextButton({ details = a }) { Text("${timeText(a.start)} ${a.title}".let { if (i == 0) it else tr("Next %s", it) }, maxLines = 1) }
            }
        }
        TextButton({ vm.engine.togglePause() }) { Text(if (state.playing) "❚❚" else "▶") }
        TextButton({ playback = true }) { Text("⚙") }
    }
}

@Composable
private fun FullscreenPlayer(vm: AppViewModel, exit: () -> Unit) {
    val context = LocalContext.current
    val activity = context as Activity
    val audio = remember { context.getSystemService(AudioManager::class.java) }
    val state by vm.player.collectAsStateWithLifecycle()
    var controls by remember { mutableStateOf(true) }
    var playback by remember { mutableStateOf(false) }
    val currentExit by rememberUpdatedState(exit)
    val (_, airings) = rememberNowNext(vm)

    DisposableEffect(Unit) {
        val bars = WindowCompat.getInsetsController(activity.window, activity.window.decorView)
        bars.systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
        bars.hide(WindowInsetsCompat.Type.systemBars())
        onDispose {
            bars.show(WindowInsetsCompat.Type.systemBars())
            activity.window.attributes = activity.window.attributes.apply { screenBrightness = -1f }
        }
    }
    var used by remember { mutableIntStateOf(0) }
    LaunchedEffect(controls, playback, used) {
        if (controls && !playback) {
            kotlinx.coroutines.delay(5000)
            controls = false
        }
    }
    if (playback) PlaybackDialog(vm) { playback = false }

    Box(Modifier.fillMaxSize().testTag("fullscreen")) {
        Video(vm, Modifier.fillMaxSize())
        // Gestures: tap shows controls; a vertical swipe on the left changes brightness, on the right volume,
        // and in the middle zaps.
        Box(
            Modifier.fillMaxSize()
                .pointerInput(Unit) { detectTapGestures(onTap = { controls = !controls }) }
                .pointerInput(Unit) {
                    var travelled = 0f
                    var side = 1
                    detectVerticalDragGestures(
                        onDragStart = {
                            travelled = 0f
                            side = when {
                                it.x < size.width / 3 -> 0
                                it.x > size.width * 2 / 3 -> 2
                                else -> 1
                            }
                        },
                        onDragEnd = { if (side == 1 && kotlin.math.abs(travelled) > size.height / 6) vm.zap(if (travelled < 0) 1 else -1) },
                    ) { _, delta ->
                        travelled += delta
                        val step = size.height / 20f
                        if (side == 2 && kotlin.math.abs(travelled) >= step) {
                            audio.adjustStreamVolume(
                                AudioManager.STREAM_MUSIC,
                                if (travelled < 0) AudioManager.ADJUST_RAISE else AudioManager.ADJUST_LOWER,
                                AudioManager.FLAG_SHOW_UI,
                            )
                            travelled = 0f
                        }
                        if (side == 0) {
                            val attributes = activity.window.attributes
                            val now = if (attributes.screenBrightness < 0) 0.5f else attributes.screenBrightness
                            attributes.screenBrightness = (now - delta / size.height).coerceIn(0.01f, 1f)
                            activity.window.attributes = attributes
                        }
                    }
                },
        )
        if (controls) {
            Column(Modifier.align(Alignment.BottomCenter).fillMaxWidth().background(Color.Black.copy(alpha = 0.7f)).safeDrawingPadding().padding(8.dp)) {
                Text(state.channel?.name.orEmpty(), color = Color.White, style = MaterialTheme.typography.titleMedium)
                airings.firstOrNull()?.let { Text("${timeText(it.start)} – ${timeText(it.stop)}  ${it.title}", color = Color.White) }
                SeekBar(vm, touch = true, color = Color.White) { used++ }
                Row(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                    if (state.seekable) {
                        TextButton({ vm.engine.seekBy(-10_000); used++ }) { Text("-10 s") }
                        TextButton({ vm.engine.seekBy(10_000); used++ }) { Text("+10 s") }
                    }
                    TextButton({ vm.zap(-1) }) { Text(tr("Previous")) }
                    TextButton({ vm.engine.togglePause() }) { Text(if (state.playing) tr("Pause") else tr("Play")) }
                    TextButton({ vm.engine.stop(); currentExit() }) { Text(tr("Stop")) }
                    TextButton({ vm.zap(1) }) { Text(tr("Next")) }
                    TextButton({ playback = true }) { Text(tr("Options")) }
                    TextButton({ currentExit() }) { Text(tr("Exit")) }
                }
            }
        }
    }
}

@Composable
private fun Guide(vm: AppViewModel, watch: (Long) -> Unit) {
    var search by remember { mutableStateOf(false) }
    if (search) GuideSearchDialog(vm, { search = false; watch(it) }) { search = false }
    val wide = LocalConfiguration.current.screenWidthDp >= 600
    Column(Modifier.fillMaxSize()) {
        TextButton({ search = true }) { Text(tr("Search programmes")) }
        Filters(vm)
        GuideGrid(
            vm, Modifier.fillMaxSize(), channelWidth = if (wide) 200.dp else 110.dp,
            spanSeconds = if (wide) 3 * 3600L else 3600L + 1800, rowHeight = 64.dp, onPlay = watch,
        )
    }
}

@Composable
private fun Favourites(vm: AppViewModel, watch: (Long) -> Unit) {
    val channels = vm.favourites.collectAsLazyPagingItems()
    var menu by remember { mutableStateOf<ChannelRow?>(null) }
    menu?.let {
        // Reordering is offered while the favourites list is the one being browsed.
        ChannelMenu(vm, it) { menu = null }
    }
    LaunchedEffect(Unit) { vm.show(Filter.FAVOURITES) }
    DisposableEffect(Unit) { onDispose { vm.show(Filter.ALL) } }
    LazyColumn(Modifier.fillMaxSize()) {
        item { Heading(if (channels.itemCount == 0) tr("No favourites yet. Tap ☆ next to a channel.") else tr("Favourites")) }
        items(channels.itemCount) { index ->
            val row = channels[index]
            ChannelLine(vm, row, onLongClick = { menu = row }) { row?.let { watch(it.id) } }
        }
    }
}

@Composable
private fun More(vm: AppViewModel) {
    var settings by rememberSaveable { mutableStateOf(false) }
    Column(Modifier.fillMaxSize()) {
        Row(Modifier.padding(12.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            FilterChip(!settings, { settings = false }, { Text(tr("Playlists")) })
            FilterChip(settings, { settings = true }, { Text(tr("Settings")) })
        }
        if (settings) {
            val items = settingItems(vm)
            val status by vm.status.collectAsStateWithLifecycle()
            LazyColumn {
                status?.let { item { Text(it, Modifier.padding(16.dp)) } }
                items(items) { Line(it.title, value = it.value, onClick = it.onClick) }
            }
        } else {
            PlaylistsPane(vm)
        }
    }
}
