package app.quacktv.ui

import app.quacktv.tr
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.focusable
import androidx.compose.foundation.gestures.Orientation
import androidx.compose.foundation.gestures.draggable
import androidx.compose.foundation.gestures.rememberDraggableState
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.nativeKeyCode
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.onKeyEvent
import androidx.compose.ui.input.key.type
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.paging.compose.collectAsLazyPagingItems
import app.quacktv.core.GuideCursor
import app.quacktv.core.Slot
import app.quacktv.data.Airing
import app.quacktv.data.ChannelRow
import android.view.KeyEvent as Keys

private const val HALF_HOUR = 1800L

/**
 * The timeline guide: channels down, time across. One focus target for the whole grid with its own cursor,
 * which keeps D-pad movement predictable at any list size. Touch drags the time and taps programmes.
 */
@Composable
fun GuideGrid(
    vm: AppViewModel,
    modifier: Modifier = Modifier,
    channelWidth: Dp,
    spanSeconds: Long,
    rowHeight: Dp,
    focus: FocusRequester = remember { FocusRequester() },
    onPlay: (Long) -> Unit,
) {
    val channels = vm.channels.collectAsLazyPagingItems()
    val minute by vm.minute.collectAsStateWithLifecycle()
    val list = rememberLazyListState()
    var row by rememberSaveable { mutableIntStateOf(0) }
    var time by rememberSaveable { mutableLongStateOf(System.currentTimeMillis() / 1000) }
    var start by rememberSaveable { mutableLongStateOf(time - time % HALF_HOUR) }
    var focused by remember { mutableStateOf(false) }
    var longPress by remember { mutableStateOf(false) }
    var details by remember { mutableStateOf<Pair<ChannelRow, Airing>?>(null) }
    val loaded = remember { mutableStateMapOf<Long, List<Airing>>() }

    details?.let { (channel, airing) ->
        ProgrammeDialog(vm, channel, airing, onPlay = { details = null; onPlay(channel.id) }) { details = null }
    }

    fun current(): ChannelRow? = if (row in 0 until channels.itemCount) channels[row] else null
    fun slots() = current()?.let { loaded[it.id] }.orEmpty().map { Slot(it.start, it.stop) }
    fun airingAtCursor() = current()?.let { c -> loaded[c.id]?.firstOrNull { time >= it.start && time < it.stop }?.let { c to it } }

    fun moveTime(to: Long) {
        val now = System.currentTimeMillis() / 1000
        time = to.coerceIn(now - 86_400, now + 7 * 86_400)
        if (time < start) start = time - time % HALF_HOUR
        if (time >= start + spanSeconds - HALF_HOUR) start = time - time % HALF_HOUR - spanSeconds / 2
    }

    LaunchedEffect(row) {
        val visible = list.layoutInfo.visibleItemsInfo
        val first = visible.firstOrNull()?.index ?: 0
        val full = (visible.size - 1).coerceAtLeast(1)
        if (row <= first) list.scrollToItem((row - 1).coerceAtLeast(0))
        else if (row >= first + full - 1) list.scrollToItem((row - full + 2).coerceAtLeast(0))
    }

    Column(
        modifier
            .testTag("guide")
            .focusRequester(focus)
            .onFocusChanged { focused = it.isFocused }
            .onKeyEvent { event ->
                val code = event.key.nativeKeyCode
                val down = event.type == KeyEventType.KeyDown
                val ok = code == Keys.KEYCODE_DPAD_CENTER || code == Keys.KEYCODE_ENTER
                if (ok) {
                    // Short press plays, holding shows the programme.
                    if (down && event.nativeKeyEvent.repeatCount == 0) longPress = false
                    else if (down && !longPress) {
                        longPress = true
                        details = airingAtCursor()
                    } else if (!down && !longPress) current()?.let { onPlay(it.id) }
                    return@onKeyEvent true
                }
                if (!down) return@onKeyEvent false
                when (code) {
                    // At the top, let focus leave the grid upwards.
                    Keys.KEYCODE_DPAD_UP -> if (row == 0) false else { row--; true }
                    Keys.KEYCODE_DPAD_DOWN -> { row = (row + 1).coerceAtMost((channels.itemCount - 1).coerceAtLeast(0)); true }
                    Keys.KEYCODE_CHANNEL_UP, Keys.KEYCODE_PAGE_UP -> { row = (row - 8).coerceAtLeast(0); true }
                    Keys.KEYCODE_CHANNEL_DOWN, Keys.KEYCODE_PAGE_DOWN -> { row = (row + 8).coerceAtMost((channels.itemCount - 1).coerceAtLeast(0)); true }
                    Keys.KEYCODE_DPAD_RIGHT -> { moveTime(GuideCursor.right(slots(), time)); true }
                    Keys.KEYCODE_DPAD_LEFT -> {
                        // Already at "now" with nothing earlier to see: let focus move left, to the menu.
                        if (time <= System.currentTimeMillis() / 1000 && start <= time && time < start + HALF_HOUR) false
                        else { moveTime(maxOf(GuideCursor.left(slots(), time), System.currentTimeMillis() / 1000 - 3600)); true }
                    }
                    Keys.KEYCODE_INFO, Keys.KEYCODE_MENU -> { details = airingAtCursor(); true }
                    else -> false
                }
            }
            .focusable(),
    ) {
        // Time header
        Row(Modifier.fillMaxWidth().height(32.dp), verticalAlignment = Alignment.CenterVertically) {
            Text(dayText(start), Modifier.width(channelWidth).padding(start = 8.dp), color = MaterialTheme.colorScheme.primary)
            val steps = (spanSeconds / HALF_HOUR).toInt()
            repeat(steps) { Text(timeText(start + it * HALF_HOUR), Modifier.weight(1f), maxLines = 1) }
        }
        if (channels.itemCount == 0) Text(tr("No channels"), Modifier.padding(16.dp))
        var drag by remember { mutableFloatStateOf(0f) }
        val stepPixels = with(LocalDensity.current) { 80.dp.toPx() }
        LazyColumn(
            Modifier.fillMaxSize().draggable(
                rememberDraggableState { delta ->
                    drag += delta
                    while (drag > stepPixels) { start -= HALF_HOUR; drag -= stepPixels }
                    while (drag < -stepPixels) { start += HALF_HOUR; drag += stepPixels }
                },
                Orientation.Horizontal,
            ),
            state = list,
        ) {
            items(channels.itemCount) { index ->
                val channel = channels[index]
                // Programmes are fetched in six-hour blocks, so scrolling in time does not query on every step.
                val block = start - start % (6 * 3600)
                val airings by produceState(emptyList<Airing>(), channel, block) {
                    if (channel != null) {
                        value = vm.schedule(channel, block - 3600, block + 18 * 3600)
                        // Only the rows around the cursor are ever looked up here.
                        if (loaded.size > 100) loaded.clear()
                        loaded[channel.id] = value
                    }
                }
                Row(Modifier.fillMaxWidth().height(rowHeight).padding(vertical = 1.dp)) {
                    Box(
                        Modifier.width(channelWidth).fillMaxHeight()
                            .background(if (focused && index == row) MaterialTheme.colorScheme.secondaryContainer else MaterialTheme.colorScheme.surfaceVariant)
                            .clickable(enabled = channel != null) { channel?.let { onPlay(it.id) } }
                            .padding(horizontal = 8.dp),
                        contentAlignment = Alignment.CenterStart,
                    ) {
                        Text(channel?.let { "${it.number}  ${it.name}" } ?: "…", maxLines = 2, overflow = TextOverflow.Ellipsis)
                    }
                    BoxWithConstraints(Modifier.weight(1f).fillMaxHeight().clipToBounds()) {
                        val perSecond = maxWidth / spanSeconds.toFloat()
                        val selected = focused && index == row
                        var covered = false
                        for (a in airings) {
                            if (a.stop <= start || a.start >= start + spanSeconds) continue
                            val on = selected && time >= a.start && time < a.stop
                            if (on) covered = true
                            val from = maxOf(a.start, start)
                            val live = minute >= a.start && minute < a.stop
                            Box(
                                Modifier.offset(x = perSecond * (from - start).toFloat())
                                    .width((perSecond * (minOf(a.stop, start + spanSeconds) - from).toFloat() - 2.dp).coerceAtLeast(1.dp))
                                    .fillMaxHeight()
                                    .background(
                                        when {
                                            on -> Accent
                                            live -> MaterialTheme.colorScheme.secondaryContainer
                                            else -> MaterialTheme.colorScheme.surfaceVariant
                                        },
                                        RoundedCornerShape(4.dp),
                                    )
                                    .clickable { if (channel != null) details = channel to a }
                                    .padding(horizontal = 6.dp),
                                contentAlignment = Alignment.CenterStart,
                            ) {
                                Text(a.title, maxLines = 2, overflow = TextOverflow.Ellipsis, color = if (on) Color.Black else MaterialTheme.colorScheme.onSurface)
                            }
                        }
                        if (airings.none { it.stop > start && it.start < start + spanSeconds }) {
                            Text(tr("No guide"), Modifier.align(Alignment.CenterStart).padding(start = 8.dp), color = MaterialTheme.colorScheme.onSurfaceVariant)
                        }
                        if (selected && !covered) Box(Modifier.fillMaxSize().border(2.dp, Accent))
                        // The "now" line.
                        if (minute >= start && minute < start + spanSeconds) {
                            Box(Modifier.offset(x = perSecond * (minute - start).toFloat()).width(2.dp).fillMaxHeight().background(Color.Red))
                        }
                    }
                }
            }
        }
    }
}
