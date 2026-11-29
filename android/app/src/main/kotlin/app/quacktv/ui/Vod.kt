// Films and series: the poster grid, the list, and the way from a show to its episodes. Used by both interfaces.
package app.quacktv.ui

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.background
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.rememberLazyGridState
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.paging.LoadState
import androidx.paging.compose.collectAsLazyPagingItems
import app.quacktv.data.ChannelRow
import app.quacktv.tr
import coil3.compose.AsyncImage

/** One poster: the picture with the title under it, or the title alone when logos are off. */
@kotlin.OptIn(ExperimentalFoundationApi::class)
@Composable
private fun Poster(row: ChannelRow?, picture: Boolean, modifier: Modifier, onLongClick: (() -> Unit)?, onClick: () -> Unit) {
    Column(
        modifier.fillMaxWidth().focusRing().clip(RoundedCornerShape(8.dp))
            // Placeholders stay focusable, so a held D-pad key never loses its place.
            .combinedClickable(onClick = { if (row != null) onClick() }, onLongClick = onLongClick)
            .padding(6.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        if (picture) {
            Box(
                Modifier.fillMaxWidth().aspectRatio(2f / 3f).clip(RoundedCornerShape(6.dp)).background(MaterialTheme.colorScheme.surfaceVariant),
                contentAlignment = Alignment.Center,
            ) {
                var loaded by remember(row?.logo) { mutableStateOf(false) }
                if (!loaded) Text(row?.name?.take(2)?.uppercase() ?: "…", color = MaterialTheme.colorScheme.onSurfaceVariant)
                // Coil decodes to the size on screen, not the size of the file.
                row?.logo?.let { AsyncImage(it, contentDescription = null, Modifier.fillMaxSize(), contentScale = ContentScale.Fit, onSuccess = { loaded = true }) }
            }
        }
        // Always two lines, so rows line up and a placeholder is as tall as a poster.
        Text(
            row?.let { (if (it.favourite && !it.show) "★ " else "") + it.name } ?: "…",
            Modifier.fillMaxWidth().padding(top = 4.dp), minLines = 2, maxLines = 2, overflow = TextOverflow.Ellipsis,
            textAlign = TextAlign.Center, style = MaterialTheme.typography.bodySmall,
        )
    }
}

/**
 * What the films section is showing: posters or lines, or the seasons and episodes of the open show.
 * [remote]: take the focus when the content under it changes, since there is no touch to put it back.
 */
@Composable
fun Titles(vm: AppViewModel, modifier: Modifier, grid: Boolean, remote: Boolean, cell: Dp = 110.dp, onPlay: (Long) -> Unit) {
    val channels = vm.channels.collectAsLazyPagingItems()
    val browse by vm.browse.collectAsStateWithLifecycle()
    val settings by vm.settings.collectAsStateWithLifecycle()
    val seasons by vm.seasons.collectAsStateWithLifecycle()
    val status by vm.showStatus.collectAsStateWithLifecycle()
    val show = browse.show
    val choosingSeason = show != null && browse.season == null && seasons.size > 1
    var menu by remember { mutableStateOf<ChannelRow?>(null) }
    menu?.let { ChannelMenu(vm, it) { menu = null } }
    BackHandler(show != null) { vm.closeShow() }

    // Both kept while a show is open, so coming back finds the same place.
    val posters = rememberLazyGridState()
    val lines = rememberLazyListState()
    val episodes = rememberLazyListState()
    val focus = remember { FocusRequester() }
    var target by remember { mutableIntStateOf(0) }
    LaunchedEffect(show?.key, choosingSeason, browse.season, channels.itemCount > 0) {
        if (!remote) return@LaunchedEffect
        if (!choosingSeason) {
            if (channels.itemCount == 0) {
                // The back line holds the focus while a show loads.
                if (show == null) return@LaunchedEffect
                target = -1
            } else {
                target = vm.titleIndex().coerceIn(0, channels.itemCount - 1)
                val at = (target - 3).coerceAtLeast(0)
                if (show != null) episodes.scrollToItem(at) else if (grid) posters.scrollToItem(target) else lines.scrollToItem(at)
            }
        }
        withFrameNanos {}
        runCatching { focus.requestFocus() }
    }

    fun open(index: Int, row: ChannelRow) {
        if (show == null) vm.titleAt = index
        if (row.show) vm.openShow(row) else onPlay(row.id)
    }
    fun here(index: Int) = if (index == target) Modifier.focusRequester(focus) else Modifier

    @Composable
    fun line(index: Int, row: ChannelRow?) = ChannelLine(
        vm, row, here(index),
        // A show's tile stands for all its episodes, so there is nothing to do with it but open it.
        onLongClick = { if (row?.show == false) menu = row },
        trailing = { if (!remote && row?.show == false) TextButton({ vm.toggleFavourite(row) }) { Text(if (row.favourite) "★" else "☆") } },
    ) { row?.let { open(index, it) } }

    Column(modifier.testTag("titles")) {
        if (show != null) {
            Line("‹  " + show.name, if (target < 0) Modifier.focusRequester(focus) else Modifier, value = browse.season?.let { tr("Season %s", it) }) { vm.closeShow() }
            status?.let { Text(it, Modifier.padding(16.dp), color = MaterialTheme.colorScheme.primary) }
            if (choosingSeason) {
                LazyColumn(Modifier.fillMaxSize()) {
                    items(seasons) { season ->
                        Line(tr("Season %s", season), if (season == seasons.first()) Modifier.focusRequester(focus) else Modifier) { vm.season(season) }
                    }
                }
            } else {
                if (status == null && channels.itemCount == 0 && channels.loadState.refresh is LoadState.NotLoading) {
                    Text(tr("No episodes found."), Modifier.padding(16.dp))
                }
                LazyColumn(Modifier.fillMaxSize(), state = episodes) { items(channels.itemCount) { line(it, channels[it]) } }
            }
        } else {
            if (channels.itemCount == 0 && channels.loadState.refresh is LoadState.NotLoading) Text(tr("Nothing here"), Modifier.padding(16.dp))
            if (grid) {
                LazyVerticalGrid(
                    GridCells.Adaptive(cell), Modifier.fillMaxSize().testTag("posters"), state = posters,
                    contentPadding = PaddingValues(6.dp), horizontalArrangement = Arrangement.spacedBy(4.dp),
                ) {
                    items(channels.itemCount) { index ->
                        val row = channels[index]
                        Poster(row, settings.showLogos, here(index), onLongClick = { if (row?.show == false) menu = row }) { row?.let { open(index, it) } }
                    }
                }
            } else {
                LazyColumn(Modifier.fillMaxSize().testTag("channels"), state = lines) { items(channels.itemCount) { line(it, channels[it]) } }
            }
        }
    }
}
