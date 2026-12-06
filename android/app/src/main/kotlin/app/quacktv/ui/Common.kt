package app.quacktv.ui

import app.quacktv.tr
import app.quacktv.Language
import android.view.LayoutInflater
import android.view.View
import androidx.annotation.OptIn
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Slider
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.media3.common.util.UnstableApi
import androidx.media3.ui.AspectRatioFrameLayout
import androidx.media3.ui.PlayerView
import androidx.compose.runtime.key
import app.quacktv.R
import app.quacktv.core.Kind
import app.quacktv.data.Airing
import app.quacktv.playback.PlayerState
import app.quacktv.data.ChannelRow
import coil3.compose.AsyncImage
import java.time.Instant
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.time.format.FormatStyle

val Accent = Color(0xFFFFC83D)

private val dark = darkColorScheme(
    primary = Accent, onPrimary = Color.Black, secondaryContainer = Color(0xFF3A3320), onSecondaryContainer = Color.White,
    background = Color(0xFF0E1116), onBackground = Color(0xFFE8EAED),
    surface = Color(0xFF0E1116), onSurface = Color(0xFFE8EAED),
    surfaceVariant = Color(0xFF1B2029), onSurfaceVariant = Color(0xFFB4BAC4),
    surfaceContainer = Color(0xFF161A22), surfaceContainerHigh = Color(0xFF1B2029),
)
private val light = lightColorScheme(primary = Color(0xFF7A5900), onPrimary = Color.White)

@Composable
fun QuackTheme(lightTheme: Boolean, content: @Composable () -> Unit) {
    MaterialTheme(colorScheme = if (lightTheme) light else dark) {
        Surface(color = MaterialTheme.colorScheme.background, content = content)
    }
}

fun sectionName(kind: Int) = when (kind) { Kind.VOD -> tr("Movies & Series"); Kind.RADIO -> tr("Radio & Music"); else -> tr("Live TV") }
fun allName(kind: Int) = when (kind) { Kind.VOD -> tr("All movies & series"); Kind.RADIO -> tr("All radio & music"); else -> tr("All channels") }

private val clock: DateTimeFormatter get() = DateTimeFormatter.ofLocalizedTime(FormatStyle.SHORT).withLocale(Language.locale)
private val day: DateTimeFormatter get() = DateTimeFormatter.ofPattern("EEE d MMM", Language.locale)

fun timeText(seconds: Long): String = clock.format(Instant.ofEpochSecond(seconds).atZone(ZoneId.systemDefault()))
fun dayText(seconds: Long): String = day.format(Instant.ofEpochSecond(seconds).atZone(ZoneId.systemDefault()))
fun progress(airing: Airing, now: Long): Float =
    if (airing.stop <= airing.start) 0f else ((now - airing.start).toFloat() / (airing.stop - airing.start)).coerceIn(0f, 1f)

/** A bright outline on whatever the remote or keyboard is pointing at. */
@Composable
fun Modifier.focusRing(radius: Dp = 8.dp): Modifier {
    var focused by remember { mutableStateOf(false) }
    return onFocusChanged { focused = it.isFocused }
        .border(if (focused) 3.dp else 0.dp, if (focused) Accent else Color.Transparent, RoundedCornerShape(radius))
        .background(if (focused) Accent.copy(alpha = 0.16f) else Color.Transparent, RoundedCornerShape(radius))
}

/** One clickable, focusable line: used by lists and dialogs on both platforms. */
@kotlin.OptIn(ExperimentalFoundationApi::class)
@Composable
fun Line(
    title: String,
    modifier: Modifier = Modifier,
    value: String? = null,
    selected: Boolean = false,
    onLongClick: (() -> Unit)? = null,
    onClick: () -> Unit,
) {
    Row(
        modifier.fillMaxWidth().focusRing().clip(RoundedCornerShape(8.dp))
            .combinedClickable(onClick = onClick, onLongClick = onLongClick)
            .padding(horizontal = 16.dp, vertical = 14.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.SpaceBetween,
    ) {
        Text(
            title, Modifier.weight(1f), maxLines = 2, overflow = TextOverflow.Ellipsis,
            color = if (selected) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.onSurface,
            fontWeight = if (selected) FontWeight.Bold else FontWeight.Normal,
        )
        if (value != null) Text(value, color = MaterialTheme.colorScheme.primary, modifier = Modifier.padding(start = 12.dp))
    }
}

@Composable
fun Logo(url: String?, name: String, show: Boolean, size: Dp = 48.dp) {
    if (!show) return
    Box(
        Modifier.size(size).clip(RoundedCornerShape(6.dp)).background(MaterialTheme.colorScheme.surfaceVariant),
        contentAlignment = Alignment.Center,
    ) {
        var loaded by remember(url) { mutableStateOf(false) }
        // Initials stand in until the picture arrives; logos are often transparent.
        if (!loaded) Text(name.take(2).uppercase(), color = MaterialTheme.colorScheme.onSurfaceVariant)
        if (url != null) {
            AsyncImage(url, contentDescription = null, Modifier.size(size), contentScale = ContentScale.Fit, onSuccess = { loaded = true })
        }
    }
}

/** A channel with what is on now. A null row is a placeholder that Paging has not loaded yet. */
@kotlin.OptIn(ExperimentalFoundationApi::class)
@Composable
fun ChannelLine(
    vm: AppViewModel,
    row: ChannelRow?,
    modifier: Modifier = Modifier,
    onLongClick: (() -> Unit)? = null,
    trailing: @Composable () -> Unit = {},
    onClick: () -> Unit,
) {
    val settings by vm.settings.collectAsStateWithLifecycle()
    val minute by vm.minute.collectAsStateWithLifecycle()
    val playing by vm.player.collectAsStateWithLifecycle()
    val now by produceState<Airing?>(null, row, minute, settings.guideOffsetHours) {
        value = row?.let { vm.nowNext(it).firstOrNull() }?.takeIf { it.start <= minute }
    }
    val current = row != null && playing.channel?.id == row.id
    Row(
        modifier.fillMaxWidth().height(72.dp).focusRing().clip(RoundedCornerShape(8.dp))
            .background(if (current) MaterialTheme.colorScheme.secondaryContainer else Color.Transparent)
            // Placeholders stay focusable, so a held D-pad key never loses its place.
            .combinedClickable(onClick = { if (row != null) onClick() }, onLongClick = onLongClick)
            .padding(horizontal = 12.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        if (row == null) {
            Text("…")
            return@Row
        }
        // Wide enough for five digits.
        Text("${row.number}", Modifier.width(56.dp), color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, style = MaterialTheme.typography.bodyMedium)
        Logo(row.logo, row.name, settings.showLogos)
        Spacer(Modifier.width(12.dp))
        Column(Modifier.weight(1f)) {
            Text(
                (if (row.favourite) "★ " else "") + row.name, maxLines = 1, overflow = TextOverflow.Ellipsis,
                fontWeight = if (current) FontWeight.Bold else FontWeight.Normal,
            )
            now?.let {
                Text(
                    "${timeText(it.start)} ${it.title}", maxLines = 1, overflow = TextOverflow.Ellipsis,
                    style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                LinearProgressIndicator(progress = { progress(it, minute) }, Modifier.fillMaxWidth().padding(top = 3.dp).height(3.dp), drawStopIndicator = {})
            }
        }
        trailing()
    }
}

fun durationText(ms: Long): String {
    val s = ms / 1000
    return if (s >= 3600) "%d:%02d:%02d".format(s / 3600, s / 60 % 60, s % 60) else "%d:%02d".format(s / 60, s % 60)
}

/** Whether what plays has a length to move around in. */
val PlayerState.seekable get() = channel?.kind == Kind.VOD && !live

/**
 * Position and length of a film. With [touch] it can be dragged to jump; without, it only shows (a remote
 * skips with Left and Right).
 */
@Composable
fun SeekBar(vm: AppViewModel, modifier: Modifier = Modifier, touch: Boolean, color: Color = Color.Unspecified, onUse: () -> Unit = {}) {
    val state by vm.player.collectAsStateWithLifecycle()
    if (!state.seekable) return
    val progress by produceState(vm.engine.progress(), state.channel?.id) {
        while (true) {
            value = vm.engine.progress()
            kotlinx.coroutines.delay(500)
        }
    }
    val (position, duration) = progress
    if (duration <= 0) return
    var drag by remember(state.channel?.id) { mutableStateOf<Float?>(null) }
    val fraction = drag ?: (position.toFloat() / duration).coerceIn(0f, 1f)
    Row(modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
        Text(durationText(drag?.let { (it * duration).toLong() } ?: position), color = color)
        if (touch) {
            Slider(
                fraction,
                { drag = it; onUse() },
                Modifier.weight(1f).padding(horizontal = 12.dp).testTag("seek"),
                onValueChangeFinished = {
                    drag?.let { vm.engine.seekTo((it * duration).toLong()) }
                    drag = null
                },
            )
        } else {
            LinearProgressIndicator(progress = { fraction }, Modifier.weight(1f).padding(horizontal = 12.dp).height(6.dp), drawStopIndicator = {})
        }
        Text(durationText(duration), color = color)
    }
}

/** The video picture with subtitles, buffering spinner and status message. Controls are drawn by each interface. */
@OptIn(UnstableApi::class)
@Composable
fun Video(vm: AppViewModel, modifier: Modifier = Modifier) {
    val state by vm.player.collectAsStateWithLifecycle()
    val player by vm.engine.player.collectAsStateWithLifecycle()
    val settings by vm.settings.collectAsStateWithLifecycle()
    Box(modifier.background(Color.Black), contentAlignment = Alignment.Center) {
        // A new surface when the player asks for one, or the kind chosen in Settings changes.
        val renewals by vm.engine.surfaces.collectAsStateWithLifecycle()
        val texture = settings.textureView && !state.licensed
        key(renewals, texture) {
            AndroidView(
                factory = { context ->
                    // The view has no parent yet, so there are no layout params to inherit.
                    @Suppress("InflateParams")
                    (if (texture) LayoutInflater.from(context).inflate(R.layout.player_texture, null) as PlayerView else PlayerView(context)).apply {
                        useController = false
                        // The surface must not take the remote's focus.
                        isFocusable = false
                        descendantFocusability = android.view.ViewGroup.FOCUS_BLOCK_DESCENDANTS
                        importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO
                        setShutterBackgroundColor(android.graphics.Color.BLACK)
                    }
                },
                update = { view ->
                    view.player = player
                    view.keepScreenOn = state.playing || state.buffering
                    view.resizeMode = when (settings.aspect) {
                        1 -> AspectRatioFrameLayout.RESIZE_MODE_FILL
                        2 -> AspectRatioFrameLayout.RESIZE_MODE_ZOOM
                        else -> AspectRatioFrameLayout.RESIZE_MODE_FIT
                    }
                    // A forced shape: the frame takes it and the picture fills the frame. Posted, so it follows
                    // the view's own update from the video size.
                    view.post {
                        val frame = view.findViewById<AspectRatioFrameLayout>(androidx.media3.ui.R.id.exo_content_frame)
                        val forced = when (settings.aspect) { 3 -> 16f / 9f; 4 -> 4f / 3f; 5 -> 21f / 9f; else -> null }
                        val natural = if (state.width > 0 && state.height > 0) state.width.toFloat() / state.height else 0f
                        frame?.setAspectRatio(forced ?: natural)
                    }
                    view.subtitleView?.setFractionalTextSize(0.0533f * settings.subtitlePercent / 100f)
                },
                onRelease = { it.player = null },
                modifier = Modifier.matchParentSize(),
            )
        }
        if (state.buffering) CircularProgressIndicator(color = Accent)
        val showInfo by vm.engine.showInfo.collectAsStateWithLifecycle()
        if (showInfo && (state.playing || state.buffering)) {
            var rows by remember { mutableStateOf(emptyList<Pair<String, String>>()) }
            LaunchedEffect(Unit) {
                while (true) {
                    rows = vm.engine.info()
                    kotlinx.coroutines.delay(1000)
                }
            }
            if (rows.isNotEmpty()) {
                val style = MaterialTheme.typography.bodySmall
                Row(
                    Modifier.align(Alignment.TopStart).padding(12.dp)
                        .background(Color.Black.copy(alpha = 0.7f), RoundedCornerShape(6.dp)).padding(8.dp),
                    horizontalArrangement = Arrangement.spacedBy(12.dp),
                ) {
                    // Two columns of single lines, so label and value stay level.
                    Column {
                        rows.forEach { Text(it.first, color = Color.LightGray, style = style, maxLines = 1) }
                    }
                    Column(Modifier.weight(1f, fill = false)) {
                        rows.forEach { Text(it.second, color = Color.White, style = style, maxLines = 1, overflow = TextOverflow.Ellipsis) }
                    }
                }
            }
        }
        state.message?.let {
            Text(
                it, color = Color.White,
                modifier = Modifier.align(Alignment.BottomCenter).padding(24.dp)
                    .background(Color.Black.copy(alpha = 0.75f), RoundedCornerShape(8.dp)).padding(12.dp),
            )
        }
        if (state.channel == null) Text(tr("Choose a channel"), color = Color.Gray)
        // Radio has no picture; show what is on instead of a black screen.
        state.channel?.takeIf { it.kind == Kind.RADIO && state.width == 0 }?.let {
            Text("♫  ${it.name}", color = Accent, style = MaterialTheme.typography.headlineSmall, modifier = Modifier.padding(24.dp))
        }
    }
}
