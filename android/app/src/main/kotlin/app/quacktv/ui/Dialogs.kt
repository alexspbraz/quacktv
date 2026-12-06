package app.quacktv.ui

import app.quacktv.core.UpdateCheck
import android.net.Uri
import android.content.Intent
import app.quacktv.playback.DeviceDrm

import app.quacktv.core.fold
import app.quacktv.tr
import app.quacktv.Language
import android.Manifest
import android.app.UiModeManager
import android.content.ActivityNotFoundException
import android.content.pm.PackageManager
import android.content.res.Configuration
import androidx.core.app.NotificationManagerCompat
import app.quacktv.core.ReminderRules
import app.quacktv.reminderText
import android.media.MediaCodecList
import android.os.Build
import androidx.activity.compose.ManagedActivityResultLauncher
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusDirection
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.onPreviewKeyEvent
import androidx.compose.ui.input.key.type
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.media3.common.C
import app.quacktv.BuildConfig
import app.quacktv.data.Airing
import app.quacktv.data.ChannelRow
import app.quacktv.data.Filter
import app.quacktv.core.Kind
import app.quacktv.data.GroupInfo
import app.quacktv.data.GuideChannel
import app.quacktv.data.SearchHit

/** A text field a remote can leave: up and down move on instead of moving the text cursor. */
@Composable
fun Field(
    value: String, label: String, modifier: Modifier = Modifier, address: Boolean = false,
    /** For a box that is the whole question: the keyboard's confirm key answers it. */
    onDone: (() -> Unit)? = null,
    /** For a box that takes a list, one per line. */
    lines: Int = 1,
    secret: Boolean = false,
    onChange: (String) -> Unit,
) {
    // A list keeps the keyboard's Enter key, to start the next line.
    val action = if (lines > 1) ImeAction.Default else if (onDone != null) ImeAction.Done else ImeAction.Next
    val focus = LocalFocusManager.current
    OutlinedTextField(
        value, onChange, label = { Text(label) }, singleLine = lines == 1, maxLines = lines,
        visualTransformation = if (secret) PasswordVisualTransformation() else VisualTransformation.None,
        keyboardOptions = if (secret) {
            KeyboardOptions(keyboardType = KeyboardType.Password, autoCorrectEnabled = false, imeAction = action)
        } else if (address) {
            KeyboardOptions(keyboardType = KeyboardType.Uri, autoCorrectEnabled = false, imeAction = action)
        } else {
            KeyboardOptions(imeAction = action)
        },
        // The keyboard's own key moves on: on TV it is the only way out while the keyboard is open.
        keyboardActions = KeyboardActions(onNext = { focus.moveFocus(FocusDirection.Down) }, onDone = { onDone?.invoke() }),
        modifier = modifier.fillMaxWidth().onPreviewKeyEvent {
            val direction = when (it.key) {
                Key.DirectionUp -> FocusDirection.Up
                Key.DirectionDown -> FocusDirection.Down
                else -> return@onPreviewKeyEvent false
            }
            if (it.type == KeyEventType.KeyDown) focus.moveFocus(direction)
            true
        },
    )
}

@Composable
private fun Sheet(title: String, onDismiss: () -> Unit, confirm: @Composable () -> Unit = {}, content: @Composable () -> Unit) {
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(title, maxLines = 2) },
        text = { content() },
        confirmButton = confirm,
        dismissButton = { TextButton(onDismiss, Modifier.focusRing(20.dp)) { Text(tr("Close")) } },
    )
}

/** Picking files needs a system file picker, which many TV boxes do not have. */
fun <T> ManagedActivityResultLauncher<T, *>.launchOr(input: T, missing: () -> Unit) {
    try {
        launch(input)
    } catch (_: ActivityNotFoundException) {
        missing()
    }
}

val noPicker get() = tr("This device has no file picker. Use a web address instead.")

private val hourChoices = listOf(0, 6, 12, 24, 72)
private fun hours(value: Int) = if (value == 0) tr("Manual") else tr("Every %s h", value)
private fun nextHours(value: Int) = hourChoices[(hourChoices.indexOf(value) + 1) % hourChoices.size]

@Composable
fun PlaylistDialog(vm: AppViewModel, initial: PlaylistForm, onDismiss: () -> Unit) {
    var form by remember { mutableStateOf(initial) }
    val status by vm.status.collectAsStateWithLifecycle()
    val pick = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        if (uri != null) {
            vm.keepAccess(uri)
            form = form.copy(source = uri.toString())
        }
    }
    val first = remember { FocusRequester() }
    LaunchedEffect(Unit) { runCatching { first.requestFocus() } }
    Sheet(
        if (initial.id == 0L) tr("Add playlist") else tr("Edit playlist"), onDismiss,
        confirm = { TextButton({ if (vm.save(form)) onDismiss() }, Modifier.focusRing(20.dp)) { Text(tr("Save")) } },
    ) {
        Column(Modifier.verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Field(form.name, tr("Name"), Modifier.focusRequester(first)) { form = form.copy(name = it) }
            Line(tr("Type"), value = if (form.xtream) "Xtream Codes" else tr("M3U address or file")) { form = form.copy(xtream = !form.xtream) }
            if (form.xtream) {
                Field(form.server, tr("Server address"), address = true) { form = form.copy(server = it) }
                Field(form.user, tr("Username"), address = true) { form = form.copy(user = it) }
                Field(form.password, tr("Password"), secret = true) { form = form.copy(password = it) }
            } else {
                Field(form.source, tr("M3U address"), address = true) { form = form.copy(source = it) }
                Line(tr("Pick a file instead")) { pick.launchOr(arrayOf("*/*")) { vm.status.value = noPicker } }
            }
            Field(form.guide, tr("Guide (XMLTV) addresses, optional, one per line"), address = true, lines = 5) { form = form.copy(guide = it) }
            Line(tr("Refresh playlist"), value = hours(form.refreshHours)) { form = form.copy(refreshHours = nextHours(form.refreshHours)) }
            if (initial.id != 0L) {
                Line(tr("Refresh guide"), value = hours(form.guideHours)) { form = form.copy(guideHours = nextHours(form.guideHours)) }
            }
            Line(
                tr("Protected channels (licensed playback)"),
                value = when (form.drmSystem) { "widevine" -> "Widevine"; "playready" -> "PlayReady"; else -> tr("Not used") },
            ) { form = form.copy(drmSystem = when (form.drmSystem) { "" -> "widevine"; "widevine" -> "playready"; else -> "" }) }
            if (form.drmSystem.isNotEmpty()) {
                Text(tr("Only with the license your provider gave you. Stored encrypted, and not included in backups."), style = MaterialTheme.typography.bodySmall)
                remember { DeviceDrm.describe() }.forEach { Text(it, style = MaterialTheme.typography.bodySmall) }
                Field(form.license, tr("License server"), address = true) { form = form.copy(license = it) }
                Field(form.licenseHeaders, tr("License headers, one per line as Name: value"), address = true, lines = 4) { form = form.copy(licenseHeaders = it) }
            }
            status?.let { Text(it, color = MaterialTheme.colorScheme.primary) }
        }
    }
}

@Composable
fun CategoryChooser(names: List<String>, onDismiss: () -> Unit, onChoose: (Int) -> Unit) {
    val first = remember { FocusRequester() }
    LaunchedEffect(Unit) { runCatching { first.requestFocus() } }
    Sheet(tr("Category"), onDismiss) {
        LazyColumn(Modifier.heightIn(max = 360.dp)) {
            items(names.size) { Line(names[it], if (it == 0) Modifier.focusRequester(first) else Modifier) { onChoose(it) } }
        }
    }
}

/** Everything that can be done with one channel. */
@Composable
fun ChannelMenu(vm: AppViewModel, row: ChannelRow, onDismiss: () -> Unit) {
    var mapping by remember { mutableStateOf(false) }
    var moving by remember { mutableStateOf(false) }
    if (moving) {
        NameDialog(vm, tr("Move to category"), row.grp, offerCategories = true, onDismiss) { vm.moveChannel(row, it) }
        return
    }
    val query by vm.query.collectAsStateWithLifecycle()
    val next by produceState(emptyList<Airing>(), row) { value = vm.nowNext(row) }
    if (mapping) {
        MappingDialog(vm, row, onDismiss)
        return
    }
    val first = remember { FocusRequester() }
    LaunchedEffect(Unit) { runCatching { first.requestFocus() } }
    Sheet(row.name, onDismiss) {
        Column(Modifier.verticalScroll(rememberScrollState())) {
            next.forEach { Text("${timeText(it.start)}  ${it.title}", style = MaterialTheme.typography.bodySmall) }
            Line(if (row.favourite) tr("Remove from favourites") else tr("Add to favourites"), Modifier.focusRequester(first)) {
                vm.toggleFavourite(row); onDismiss()
            }
            if (row.favourite && query.filter == Filter.FAVOURITES) {
                Line(tr("Move up")) { vm.moveFavourite(row, -1); onDismiss() }
                Line(tr("Move down")) { vm.moveFavourite(row, 1); onDismiss() }
            }
            Line(if (row.hidden) tr("Unhide channel") else tr("Hide channel")) { vm.toggleHidden(row); onDismiss() }
            if (row.grp.isNotEmpty()) {
                Line(if (row.hidden) tr("Unhide category %s", row.grp) else tr("Hide category %s", row.grp)) {
                    vm.setGroupHidden(row.grp, !row.hidden); onDismiss()
                }
            }
            Line(tr("Choose guide channel")) { mapping = true }
            Line(tr("Move to category")) { moving = true }
            for (kind in listOf(Kind.LIVE, Kind.VOD, Kind.RADIO)) {
                if (kind != row.kind) Line(tr("Move to %s", sectionName(kind))) { vm.setChannelKind(row, kind); onDismiss() }
            }
            Line(tr("Undo changes to this channel")) { vm.resetChannel(row); onDismiss() }
        }
    }
}

@Composable
private fun MappingDialog(vm: AppViewModel, row: ChannelRow, onDismiss: () -> Unit) {
    var search by remember { mutableStateOf("") }
    val all by produceState(emptyList<GuideChannel>(), row.playlistId) { value = vm.guideChannels(row.playlistId) }
    val shown = remember(all, search) {
        all.filter { search.isBlank() || it.names.contains(search, true) || it.xmltvId.contains(search, true) }.take(200)
    }
    Sheet(tr("Guide for %s", row.name), onDismiss) {
        Column {
            Field(search, tr("Search the guide")) { search = it }
            LazyColumn(Modifier.heightIn(max = 360.dp)) {
                item { Line(tr("Automatic")) { vm.setMapping(row, null); onDismiss() } }
                item { Line(tr("No guide")) { vm.setMapping(row, ""); onDismiss() } }
                items(shown, key = { it.xmltvId }) { g ->
                    Line(g.names.substringBefore('\n').ifEmpty { g.xmltvId }, selected = g.xmltvId == row.epgId) {
                        vm.setMapping(row, g.xmltvId); onDismiss()
                    }
                }
            }
        }
    }
}

@Composable
fun ProgrammeDialog(vm: AppViewModel, row: ChannelRow?, airing: Airing, onPlay: () -> Unit, onDismiss: () -> Unit) {
    val first = remember { FocusRequester() }
    val context = LocalContext.current
    val reminders by vm.reminders.collectAsStateWithLifecycle()
    val set = row != null && reminders.any { it.playlistId == row.playlistId && it.key == row.key && it.start == airing.start }
    var allowed by remember { mutableStateOf(NotificationManagerCompat.from(context).areNotificationsEnabled()) }
    val ask = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { allowed = it }
    // Televisions show no notifications, so there is nothing to ask for.
    val television = context.getSystemService(UiModeManager::class.java).currentModeType == Configuration.UI_MODE_TYPE_TELEVISION
    LaunchedEffect(Unit) { runCatching { first.requestFocus() } }
    Sheet(
        airing.title, onDismiss,
        confirm = { TextButton(onPlay, Modifier.focusRequester(first).focusRing(20.dp)) { Text(tr("Watch channel")) } },
    ) {
        Column(Modifier.verticalScroll(rememberScrollState())) {
            Text("${dayText(airing.start)}, ${timeText(airing.start)} – ${timeText(airing.stop)}")
            listOfNotNull(airing.subTitle, airing.episode, airing.category).takeIf { it.isNotEmpty() }?.let {
                Text(it.joinToString(" · "), color = MaterialTheme.colorScheme.primary)
            }
            airing.description?.let { Text(it, Modifier.padding(top = 8.dp)) }
            if (row != null && (set || airing.start - ReminderRules.LEAD > System.currentTimeMillis() / 1000)) {
                Line(if (set) tr("Remove reminder") else tr("Remind me"), Modifier.padding(top = 8.dp)) {
                    if (!set && !television && Build.VERSION.SDK_INT >= 33) ask.launch(Manifest.permission.POST_NOTIFICATIONS)
                    vm.toggleReminder(row, airing)
                }
                if (set && (television || !allowed)) {
                    Text(tr("This reminder shows only while QuackTV is open."), color = MaterialTheme.colorScheme.primary)
                }
            }
        }
    }
}

/** The announcement over whatever is on screen. [watch] opens the channel the way this interface does. */
@Composable
fun ReminderBanner(vm: AppViewModel, watch: (Long) -> Unit) {
    val banners by vm.reminderBanners.collectAsStateWithLifecycle()
    val request by vm.watchRequest.collectAsStateWithLifecycle()
    LaunchedEffect(request) {
        request?.let {
            vm.watchRequest.value = null
            watch(it)
        }
    }
    val r = banners.firstOrNull() ?: return
    // Left over from before the app was put away.
    if (ReminderRules.isPast(r.start, System.currentTimeMillis() / 1000)) {
        LaunchedEffect(r) { vm.dismissReminder(r) }
        return
    }
    val first = remember(r) { FocusRequester() }
    LaunchedEffect(r) { runCatching { first.requestFocus() } }
    AlertDialog(
        onDismissRequest = { vm.dismissReminder(r) },
        text = { Text(reminderText(r), style = MaterialTheme.typography.titleMedium) },
        confirmButton = {
            TextButton({ vm.dismissReminder(r); vm.watchChannel(r.playlistId, r.key) }, Modifier.focusRequester(first).focusRing(20.dp)) { Text(tr("Watch")) }
        },
        dismissButton = { TextButton({ vm.dismissReminder(r) }, Modifier.focusRing(20.dp)) { Text(tr("Dismiss")) } },
    )
}

/** What is waiting to be announced; choosing one cancels it. */
@Composable
private fun RemindersDialog(vm: AppViewModel, onDismiss: () -> Unit) {
    val reminders by vm.reminders.collectAsStateWithLifecycle()
    Sheet(tr("Reminders"), onDismiss) {
        if (reminders.isEmpty()) {
            Text(tr("No reminders. Choose a programme in the guide to set one."))
        } else {
            LazyColumn(Modifier.heightIn(max = 420.dp)) {
                items(reminders) { r ->
                    Line("${r.title}\n${dayText(r.start)} ${timeText(r.start)} · ${r.channel.orEmpty()}", value = tr("Remove")) {
                        vm.removeReminder(r)
                    }
                }
            }
        }
    }
}

@Composable
fun GuideSearchDialog(vm: AppViewModel, onPlay: (Long) -> Unit, onDismiss: () -> Unit) {
    var text by remember { mutableStateOf("") }
    val hits by produceState(emptyList<SearchHit>(), text) {
        kotlinx.coroutines.delay(250) // wait for typing to pause
        value = vm.searchGuide(text)
    }
    val first = remember { FocusRequester() }
    LaunchedEffect(Unit) { runCatching { first.requestFocus() } }
    Sheet(tr("Search programmes"), onDismiss) {
        Column {
            Field(text, tr("Title"), Modifier.focusRequester(first)) { text = it }
            LazyColumn(Modifier.heightIn(max = 360.dp)) {
                items(hits) { hit ->
                    Line("${hit.title}\n${dayText(hit.start)} ${timeText(hit.start)} · ${hit.channelName}") { onPlay(hit.channelId) }
                }
            }
        }
    }
}

/** Audio, subtitle, aspect, speed and volume choices for what is playing. */
@Composable
fun PlaybackDialog(vm: AppViewModel, onDismiss: () -> Unit) {
    val state by vm.player.collectAsStateWithLifecycle()
    val settings by vm.settings.collectAsStateWithLifecycle()
    val pick = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        if (uri != null) {
            vm.engine.addSubtitle(uri)
            onDismiss()
        }
    }
    val first = remember { FocusRequester() }
    LaunchedEffect(Unit) { runCatching { first.requestFocus() } }
    val speeds = listOf(0.75f, 1f, 1.25f, 1.5f, 2f)
    Sheet(tr("Playback"), onDismiss) {
        Column(Modifier.verticalScroll(rememberScrollState())) {
            // First, so a stuck picture is two presses away.
            Line(tr("Reload channel"), Modifier.focusRequester(first)) { vm.engine.reload(); onDismiss() }
            Line(tr("Picture"), value = aspectName(settings.aspect)) {
                vm.update { it.copy(aspect = (it.aspect + 1) % ASPECTS) }
            }
            Line(if (state.volume == 0f) tr("Unmute") else tr("Mute")) { vm.engine.setVolume(if (state.volume == 0f) 1f else 0f) }
            Line(tr("Volume up"), value = "${(state.volume * 100).toInt()}%") { vm.engine.setVolume(state.volume + 0.1f) }
            Line(tr("Volume down")) { vm.engine.setVolume(state.volume - 0.1f) }
            Line(tr("Last channel")) { vm.playLastChannel(); onDismiss() }
            val sleep by vm.engine.sleepMinutes.collectAsStateWithLifecycle()
            Line(tr("Sleep timer"), value = if (sleep == 0) tr("Off") else tr("%s min", sleep)) {
                val choices = listOf(0, 30, 60, 90)
                vm.engine.sleepAfter(choices[(choices.indexOf(sleep) + 1) % choices.size])
            }
            if (state.seekable) Line(tr("Start from the beginning")) { vm.engine.seekTo(0); onDismiss() }
            if (!state.live) {
                Line(tr("Speed"), value = "${state.speed}×") {
                    vm.engine.setSpeed(speeds[(speeds.indexOf(state.speed) + 1) % speeds.size])
                }
            }
            for ((type, heading) in listOf(C.TRACK_TYPE_AUDIO to tr("Audio"), C.TRACK_TYPE_TEXT to tr("Subtitles"))) {
                val groups = state.tracks.groups.filter { it.type == type }
                if (groups.isEmpty()) continue
                Text(heading, Modifier.padding(top = 12.dp), color = MaterialTheme.colorScheme.primary)
                if (type == C.TRACK_TYPE_TEXT) {
                    Line(tr("Off"), selected = groups.none { it.isSelected }) { vm.engine.selectTrack(groups.first(), null) }
                }
                var number = 0
                for (group in groups) for (i in 0 until group.length) {
                    number++
                    val format = group.getTrackFormat(i)
                    val name = listOfNotNull(format.label, format.language, format.codecs).joinToString(" · ").ifEmpty { tr("Track %s", number) }
                    val channels = if (format.channelCount > 2) " (${format.channelCount} ch)" else ""
                    Line(name + channels + if (group.isTrackSupported(i)) "" else " (${tr("not supported")})", selected = group.isTrackSelected(i)) {
                        vm.engine.selectTrack(group, i)
                    }
                }
            }
            Line(tr("Load a subtitle file")) { pick.launchOr(arrayOf("*/*")) { vm.status.value = noPicker } }
            val showInfo by vm.engine.showInfo.collectAsStateWithLifecycle()
            Line(tr("Stream information"), value = if (showInfo) tr("On") else tr("Off")) { vm.engine.showInfo(!showInfo) }
            if (state.width > 0) Text(tr("Video %s", "${state.width}×${state.height}"), Modifier.padding(top = 8.dp))
        }
    }
}

const val ASPECTS = 6
fun aspectName(value: Int) = when (value) { 1 -> tr("Stretch"); 2 -> tr("Zoom"); 3 -> "16:9"; 4 -> "4:3"; 5 -> "21:9"; else -> tr("Fit") }

private fun diagnostics(): List<String> {
    val decoders = MediaCodecList(MediaCodecList.REGULAR_CODECS).codecInfos.filter { !it.isEncoder }
        .flatMap { info -> info.supportedTypes.map { type -> type to (Build.VERSION.SDK_INT < 29 || info.isHardwareAccelerated) } }
        .filter { it.first.startsWith("video/") || it.first.startsWith("audio/") }
        .groupBy({ it.first }, { it.second })
        .toSortedMap()
        .map { (type, hardware) -> type + "  (" + (if (hardware.any { it }) tr("hardware") else tr("software")) + ")" }
    return listOf(
        "QuackTV ${BuildConfig.VERSION_NAME} (${BuildConfig.VERSION_CODE})",
        "${Build.MANUFACTURER} ${Build.MODEL}, Android ${Build.VERSION.RELEASE}",
        tr("Protected playback on this device:"),
    ) + DeviceDrm.describe() + tr("Decoders on this device:") + decoders
}

@Composable
fun DiagnosticsDialog(onDismiss: () -> Unit) {
    val lines = remember { diagnostics() }
    Sheet(tr("Diagnostics"), onDismiss) {
        LazyColumn(Modifier.heightIn(max = 420.dp)) {
            // Each line is focusable so a remote can scroll the list.
            items(lines) { Line(it) {} }
        }
    }
}

/** Says there is a newer version, with its address in text for devices that have no browser. */
@Composable
fun UpdateDialog(vm: AppViewModel) {
    val version by vm.newVersion.collectAsStateWithLifecycle()
    val newer = version ?: return
    val context = LocalContext.current
    val first = remember { FocusRequester() }
    LaunchedEffect(Unit) { runCatching { first.requestFocus() } }
    Sheet(
        tr("New version"), { vm.newVersion.value = null },
        confirm = {
            TextButton({
                runCatching { context.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(UpdateCheck.PAGE))) }
                vm.newVersion.value = null
            }, Modifier.focusRequester(first).focusRing(20.dp)) { Text(tr("Open")) }
        },
    ) {
        Text(tr("QuackTV %s is available.", newer) + "\n" + UpdateCheck.PAGE)
    }
}

@Composable
fun AboutDialog(onDismiss: () -> Unit) = Sheet(tr("About QuackTV"), onDismiss) {
    Column(Modifier.verticalScroll(rememberScrollState())) {
        Text(
            tr("A player for your own playlists. It contains no channels, has no accounts and sends no telemetry.\n\n" +
                "Free software under the GPL 3.0.\nUses AndroidX Media3, FFmpeg through NextLib (GPL 3.0), OkHttp, Coil and Room."),
        )
    }
}

/** A name to type, or one of the categories to pick. */
@Composable
private fun NameDialog(vm: AppViewModel, title: String, initial: String, offerCategories: Boolean, onDismiss: () -> Unit, onName: (String) -> Unit) {
    var text by remember { mutableStateOf(initial) }
    val groups by vm.allGroups.collectAsStateWithLifecycle()
    fun choose(name: String) {
        if (name.isNotBlank()) onName(name.trim())
        onDismiss()
    }
    val first = remember { FocusRequester() }
    LaunchedEffect(Unit) { runCatching { first.requestFocus() } }
    Sheet(title, onDismiss, confirm = { TextButton({ choose(text) }, Modifier.focusRing(20.dp)) { Text(tr("Save")) } }) {
        Column {
            Field(text, tr("Name"), Modifier.focusRequester(first), onDone = { choose(text) }) { text = it }
            if (offerCategories) {
                LazyColumn(Modifier.heightIn(max = 300.dp)) {
                    items(groups.map { it.grp }.distinct()) { name -> Line(name) { choose(name) } }
                }
            }
        }
    }
}

/** Every category of the current playlist; choosing one offers to hide, rename or move it. */
@kotlin.OptIn(ExperimentalLayoutApi::class)
@Composable
fun CategoriesDialog(vm: AppViewModel, onDismiss: () -> Unit) {
    val groups by vm.allGroups.collectAsStateWithLifecycle()
    var chosen by remember { mutableStateOf<GroupInfo?>(null) }
    var renaming by remember { mutableStateOf<String?>(null) }
    // Null unless several categories are being picked to change together.
    var picked by remember { mutableStateOf<Set<String>?>(null) }
    var search by remember { mutableStateOf("") }
    // The sections to move to are listed only when asked for: they would push the categories away.
    var moving by remember { mutableStateOf(false) }
    // What is listed; Select all and Unselect all act on these.
    val listed = groups.filter { fold(search.trim()) in fold(it.grp) }
    val first = remember { FocusRequester() }
    LaunchedEffect(groups.isNotEmpty(), chosen, renaming) { runCatching { first.requestFocus() } }

    renaming?.let { group ->
        NameDialog(vm, tr("Rename category"), group, offerCategories = false, { renaming = null }) { vm.renameGroup(group, it) }
        return
    }
    chosen?.let { g ->
        Sheet(g.grp, { chosen = null }) {
            Column(Modifier.verticalScroll(rememberScrollState())) {
                Line(if (g.hidden) tr("Unhide category %s", g.grp) else tr("Hide category %s", g.grp), Modifier.focusRequester(first)) {
                    vm.setGroupHidden(g.grp, !g.hidden); chosen = null
                }
                Line(tr("Rename category")) { renaming = g.grp; chosen = null }
                for (kind in listOf(Kind.LIVE, Kind.VOD, Kind.RADIO)) {
                    if (kind != g.kind) Line(tr("Move to %s", sectionName(kind))) { vm.setGroupKind(g.grp, kind); chosen = null }
                }
            }
        }
        return
    }
    Sheet(tr("Edit categories"), onDismiss) {
        if (groups.isEmpty()) {
            Text(tr("This playlist has no categories."))
        } else {
            LazyColumn(Modifier.heightIn(max = 420.dp)) {
                // Everything scrolls together: on a short screen fixed parts would leave no room for the categories.
                item {
                    Column {
                    Field(search, tr("Search categories")) { search = it }
                    // Compact buttons so the ticked categories stay close.
                    FlowRow {
                        @Composable
                        fun action(text: String, run: () -> Unit) {
                            TextButton(run, Modifier.focusRing(20.dp)) { Text(text) }
                        }
                        action(if (picked == null) tr("Select several") else tr("Done")) { picked = if (picked == null) emptySet() else null }
                        // While picking they tick the listed categories; otherwise they show or hide them.
                        action(tr("Select all")) {
                            val names = listed.map { it.grp }.toSet()
                            picked?.let { picked = it + names } ?: vm.setGroups(names, false)
                        }
                        action(tr("Unselect all")) {
                            val names = listed.map { it.grp }.toSet()
                            picked?.let { picked = it - names } ?: vm.setGroups(names, true)
                        }
                        picked?.takeIf { it.isNotEmpty() }?.let { names ->
                            action(tr("Show selected")) { vm.setGroups(names, false); picked = null }
                            action(tr("Hide selected")) { vm.setGroups(names, true); picked = null }
                            action(tr("Move selected…")) { moving = !moving }
                            if (moving) {
                                for (kind in listOf(Kind.LIVE, Kind.VOD, Kind.RADIO)) {
                                    action(tr("Move selected to %s", sectionName(kind))) { vm.moveGroups(names, kind); picked = null; moving = false }
                                }
                            }
                        }
                    }
                    picked?.let { Text(tr("%s selected", it.size), Modifier.padding(horizontal = 16.dp), color = MaterialTheme.colorScheme.primary) }
                    }
                }
                items(listed, key = { "${it.kind}/${it.grp}" }) { g ->
                    // A heading over the first category of each section.
                    if (listed.first { it.kind == g.kind } == g) {
                        Text(sectionName(g.kind), Modifier.padding(16.dp, 12.dp), color = MaterialTheme.colorScheme.primary)
                    }
                    // A box in front of the name while picking: colour alone did not show what was chosen.
                    val box = picked?.let { if (g.grp in it) "☑  " else "☐  " }.orEmpty()
                    Line(
                        "$box${g.grp} (${g.count})",
                        if (g == listed.first()) Modifier.focusRequester(first) else Modifier,
                        value = if (g.hidden) tr("Not shown") else tr("Shown"),
                        selected = picked?.contains(g.grp) == true,
                    ) {
                        val names = picked
                        if (names == null) chosen = g else picked = if (g.grp in names) names - g.grp else names + g.grp
                    }
                }
                item { Line(tr("Undo all changes")) { vm.resetCategories(); onDismiss() } }
            }
        }
    }
}

/** One stream or video, without adding a playlist. */
@Composable
private fun AddressDialog(vm: AppViewModel, onDismiss: () -> Unit) {
    var text by remember { mutableStateOf("") }
    val status by vm.status.collectAsStateWithLifecycle()
    val first = remember { FocusRequester() }
    LaunchedEffect(Unit) { runCatching { first.requestFocus() } }
    fun play() {
        if (vm.playAddress(text)) onDismiss()
    }
    Sheet(tr("Play an address"), onDismiss, confirm = { TextButton({ play() }, Modifier.focusRing(20.dp)) { Text(tr("Play")) } }) {
        Column {
            Field(text, tr("Address"), Modifier.focusRequester(first), address = true, onDone = { play() }) { text = it }
            status?.let { Text(it, color = MaterialTheme.colorScheme.primary) }
        }
    }
}

/** One line of the settings screen; both interfaces draw the same list. */
class SettingItem(val title: String, val value: String? = null, val onClick: () -> Unit)

@Composable
fun settingItems(vm: AppViewModel): List<SettingItem> {
    val s by vm.settings.collectAsStateWithLifecycle()
    val pending by vm.reminders.collectAsStateWithLifecycle()
    var dialog by remember { mutableStateOf<String?>(null) }
    val context = LocalContext.current
    var includeAddresses by remember { mutableStateOf(false) }
    val export = rememberLauncherForActivityResult(ActivityResultContracts.CreateDocument("application/json")) {
        if (it != null) vm.export(it, includeAddresses)
    }
    val import = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { if (it != null) vm.import(it) }
    val log = rememberLauncherForActivityResult(ActivityResultContracts.CreateDocument("text/plain")) {
        if (it != null) vm.exportLog(it)
    }

    val restored by vm.restored.collectAsStateWithLifecycle()
    restored?.let { summary ->
        Sheet(tr("Restore backup"), { vm.restored.value = null }) { Line(summary) { vm.restored.value = null } }
    }

    when (dialog) {
        "language" -> Sheet(tr("Language"), { dialog = null }) {
            Column(Modifier.verticalScroll(rememberScrollState())) {
                // Each language is shown under its own name; only "System default" is translated.
                (listOf("" to tr("System default")) + Language.choices).forEach { (tag, name) ->
                    Line(name, selected = s.language == tag) {
                        vm.status.value = null // it holds text already translated
                        vm.update { it.copy(language = tag) }
                        dialog = null
                    }
                }
            }
        }
        "categories" -> CategoriesDialog(vm) { dialog = null }
        "reminders" -> RemindersDialog(vm) { dialog = null }
        "address" -> AddressDialog(vm) { dialog = null }
        "diagnostics" -> DiagnosticsDialog { dialog = null }
        "about" -> AboutDialog { dialog = null }
        "export" -> Sheet(tr("Export backup"), { dialog = null }) {
            Column {
                Text(tr("Playlist addresses often contain your password."))
                Line(tr("Without addresses")) { includeAddresses = false; dialog = null; export.launchOr("quacktv-backup.json") { vm.status.value = noPicker } }
                Line(tr("With addresses (keep the file private)")) { includeAddresses = true; dialog = null; export.launchOr("quacktv-backup.json") { vm.status.value = noPicker } }
            }
        }
    }

    fun <T> cycle(list: List<T>, current: T) = list[(list.indexOf(current) + 1) % list.size]
    fun onOff(value: Boolean) = if (value) tr("On") else tr("Off")
    fun toggle(title: String, value: Boolean, change: (Boolean) -> app.quacktv.data.Settings) =
        SettingItem(title, onOff(value)) { vm.update { change(!value) } }
    val languages = listOf("", "en", "pt", "es", "fr", "de", "it")

    // Offered where it applies: on a television, or with the TV interface.
    val onTv = s.interfaceMode == 1 ||
        context.getSystemService(UiModeManager::class.java).currentModeType == Configuration.UI_MODE_TYPE_TELEVISION ||
        context.packageManager.hasSystemFeature(PackageManager.FEATURE_LEANBACK)

    return listOfNotNull(
        SettingItem(tr("Play an address")) { vm.status.value = null; dialog = "address" },
        SettingItem(tr("Edit categories")) { dialog = "categories" },
        SettingItem(tr("Reminders"), pending.size.takeIf { it > 0 }?.toString()) { dialog = "reminders" },
        SettingItem(tr("Language"), Language.name(s.language) ?: tr("System default")) { dialog = "language" },
        SettingItem(tr("Network buffer"), "${s.bufferSeconds} s") { vm.update { it.copy(bufferSeconds = cycle(listOf(2, 5, 10, 20, 30, 60), it.bufferSeconds)) } },
        SettingItem(tr("Audio decoder"), if (s.preferFfmpeg) tr("FFmpeg first") else tr("Device first")) { vm.update { it.copy(preferFfmpeg = !it.preferFfmpeg) } },
        toggle(tr("Audio passthrough to TV/receiver"), s.passthrough) { v -> s.copy(passthrough = v) },
        SettingItem(tr("Video surface"), if (s.textureView) "TextureView" else tr("Standard")) { vm.update { it.copy(textureView = !it.textureView) } },
        toggle(tr("Reconnect automatically"), s.autoReconnect) { v -> s.copy(autoReconnect = v) },
        SettingItem(tr("Picture"), aspectName(s.aspect)) { vm.update { it.copy(aspect = (it.aspect + 1) % ASPECTS) } },
        SettingItem(tr("Audio language"), s.audioLanguage.ifEmpty { tr("Stream default") }) {
            vm.update { it.copy(audioLanguage = cycle(languages, it.audioLanguage)) }
        },
        SettingItem(tr("Subtitle language"), s.subtitleLanguage.ifEmpty { tr("Stream default") }) {
            vm.update { it.copy(subtitleLanguage = cycle(languages, it.subtitleLanguage)) }
        },
        SettingItem(tr("Subtitle size"), "${s.subtitlePercent}%") { vm.update { it.copy(subtitlePercent = cycle(listOf(75, 100, 125, 150), it.subtitlePercent)) } },
        toggle(tr("Resume last channel at start"), s.startOnLastChannel) { v -> s.copy(startOnLastChannel = v) },
        toggle(tr("Keep audio playing in background"), s.backgroundAudio) { v -> s.copy(backgroundAudio = v) },
        if (onTv) toggle(tr("Picture-in-picture on TV"), s.tvPictureInPicture) { v -> s.copy(tvPictureInPicture = v) } else null,
        toggle(tr("Light theme (phone and tablet)"), s.lightTheme) { v -> s.copy(lightTheme = v) },
        toggle(tr("Channel logos"), s.showLogos) { v -> s.copy(showLogos = v) },
        toggle(tr("Poster grid for films and series"), s.posterGrid) { v -> s.copy(posterGrid = v) },
        toggle(tr("Sort channels by name"), s.sortByName) { v -> s.copy(sortByName = v) },
        toggle(tr("Check for new versions at start (asks GitHub)"), s.checkForUpdates) { v -> s.copy(checkForUpdates = v) },
        toggle(tr("TV edge margin (overscan)"), s.overscan) { v -> s.copy(overscan = v) },
        SettingItem(tr("Interface"), listOf(tr("Automatic"), tr("TV"), tr("Phone/tablet"))[s.interfaceMode]) { vm.update { it.copy(interfaceMode = (it.interfaceMode + 1) % 3) } },
        SettingItem(tr("Guide time correction"), "${if (s.guideOffsetHours > 0) "+" else ""}${s.guideOffsetHours} h") {
            vm.update { it.copy(guideOffsetHours = if (it.guideOffsetHours >= 12) -12 else it.guideOffsetHours + 1) }
        },
        SettingItem(tr("Export backup")) { dialog = "export" },
        SettingItem(tr("Restore backup")) { import.launchOr(arrayOf("*/*")) { vm.status.value = noPicker } },
        SettingItem(tr("Export log")) { log.launchOr("quacktv-log.txt") { vm.status.value = noPicker } },
        SettingItem(tr("Clear cache and history")) { vm.clearCache() },
        SettingItem(tr("Diagnostics")) { dialog = "diagnostics" },
        SettingItem(tr("About"), BuildConfig.VERSION_NAME) { dialog = "about" },
    )
}

/** Playlists with their actions. */
@Composable
fun PlaylistsPane(vm: AppViewModel, modifier: Modifier = Modifier) {
    val playlists by vm.playlists.collectAsStateWithLifecycle()
    val current by vm.playlistId.collectAsStateWithLifecycle()
    val status by vm.status.collectAsStateWithLifecycle()
    var editing by remember { mutableStateOf<PlaylistForm?>(null) }
    var actions by remember { mutableStateOf<Long?>(null) }
    editing?.let { PlaylistDialog(vm, it) { editing = null } }
    playlists.firstOrNull { it.id == actions }?.let { p ->
        Sheet(p.name, { actions = null }) {
            Column {
                Line(tr("Use this playlist")) { vm.selectPlaylist(p.id); actions = null }
                Line(tr("Refresh now")) { vm.refresh(p.id); actions = null }
                Line(tr("Refresh guide now")) { vm.refreshGuide(p.id); actions = null }
                Line(tr("Edit")) { editing = vm.form(p); actions = null }
                Line(tr("Remove")) { vm.delete(p.id); actions = null }
            }
        }
    }
    LazyColumn(modifier) {
        item { Line(tr("＋ Add playlist")) { vm.status.value = null; editing = PlaylistForm() } }
        items(playlists, key = { it.id }) { p ->
            Line(
                p.name, selected = p.id == current,
                value = if (p.refreshed == 0L) tr("Not imported") else "${dayText(p.refreshed)} ${timeText(p.refreshed)}",
            ) { actions = p.id }
        }
        status?.let { item { Text(it, Modifier.padding(16.dp), color = MaterialTheme.colorScheme.primary) } }
    }
}
