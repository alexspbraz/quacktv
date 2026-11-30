package app.quacktv

import app.quacktv.ui.UpdateDialog
import app.quacktv.core.UrlSource
import androidx.lifecycle.ViewModelProvider
import app.quacktv.tr
import app.quacktv.Language
import android.app.PendingIntent
import android.app.PictureInPictureParams
import android.app.RemoteAction
import android.app.UiModeManager
import android.content.BroadcastReceiver
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.PackageManager
import android.content.res.Configuration
import android.graphics.drawable.Icon
import android.os.Build
import android.os.Bundle
import android.util.Rational
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.viewModels
import androidx.annotation.OptIn
import androidx.annotation.RequiresApi
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveableStateHolder
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.core.content.ContextCompat
import androidx.core.splashscreen.SplashScreen.Companion.installSplashScreen
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.lifecycleScope
import androidx.media3.common.util.UnstableApi
import androidx.media3.session.MediaController
import androidx.media3.session.SessionToken
import app.quacktv.playback.PlaybackService
import app.quacktv.ui.AppViewModel
import app.quacktv.ui.MobileRoot
import app.quacktv.ui.QuackTheme
import app.quacktv.ui.TvRoot
import app.quacktv.ui.Video
import com.google.common.util.concurrent.ListenableFuture
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch

private const val PIP_ACTION = "app.quacktv.PIP"

@OptIn(UnstableApi::class)
class MainActivity : ComponentActivity() {
    private val vm: AppViewModel by viewModels()
    private var inPip by mutableStateOf(false)
    private var startOnLive by mutableStateOf<Boolean?>(null)
    private var videoVisible = false
    private var resumeOnReturn = false
    private var controller: ListenableFuture<MediaController>? = null

    private val television by lazy {
        getSystemService(UiModeManager::class.java).currentModeType == Configuration.UI_MODE_TYPE_TELEVISION ||
            packageManager.hasSystemFeature(PackageManager.FEATURE_LEANBACK)
    }
    private val canPip by lazy { Build.VERSION.SDK_INT >= 26 && packageManager.hasSystemFeature(PackageManager.FEATURE_PICTURE_IN_PICTURE) }

    /** A television (or the TV interface) only gets picture-in-picture when the user has switched it on. */
    private val pipAllowed: Boolean
        get() {
            val settings = vm.settings.value
            return canPip && (settings.tvPictureInPicture || !(television || settings.interfaceMode == 1))
        }

    private val pipReceiver = object : BroadcastReceiver() {
        override fun onReceive(context: Context, intent: Intent) {
            when (intent.getIntExtra("step", 0)) {
                0 -> vm.engine.togglePause()
                else -> vm.zap(intent.getIntExtra("step", 0))
            }
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        installSplashScreen()
        enableEdgeToEdge()
        super.onCreate(savedInstanceState)
        ContextCompat.registerReceiver(this, pipReceiver, IntentFilter(PIP_ACTION), ContextCompat.RECEIVER_NOT_EXPORTED)
        controller = MediaController.Builder(this, SessionToken(this, ComponentName(this, PlaybackService::class.java))).buildAsync()

        val app = application as QuackApp
        lifecycleScope.launch {
            val saved = app.prefs.flow.first()
            Language.set(saved.language) // before the first screen is drawn
            val resume = saved.startOnLastChannel && saved.lastChannelId > 0 && savedInstanceState == null && intent?.action != WATCH_REMINDER
            if (resume) vm.play(saved.lastChannelId)
            startOnLive = resume
        }
        lifecycleScope.launch {
            vm.player.map { it.playing }.distinctUntilChanged().collect { updatePip() }
        }
        // Switching the setting (or the interface) must reach Android at once: it enters by itself from version 12.
        lifecycleScope.launch {
            vm.settings.map { it.tvPictureInPicture to it.interfaceMode }.distinctUntilChanged().collect { updatePip() }
        }

        if (savedInstanceState == null) openFrom(intent)
        setContent {
            val settings by vm.settings.collectAsStateWithLifecycle()
            val tv = when (settings.interfaceMode) { 1 -> true; 2 -> false; else -> television }
            // The TV interface is always dark.
            val light = settings.lightTheme && !tv
            // The system bar icons must follow the app's theme, not the device's.
            // Declared through edge-to-edge so it survives rotation and other configuration changes.
            SideEffect {
                val bars = if (light) {
                    SystemBarStyle.light(android.graphics.Color.TRANSPARENT, android.graphics.Color.TRANSPARENT)
                } else {
                    SystemBarStyle.dark(android.graphics.Color.TRANSPARENT)
                }
                enableEdgeToEdge(bars, bars)
            }
            QuackTheme(lightTheme = light) {
                val start = startOnLive ?: return@QuackTheme
                // The PiP window replaces the interface; this keeps which screen was open for the way back.
                val screens = rememberSaveableStateHolder()
                if (!inPip) UpdateDialog(vm)
                if (inPip) {
                    Video(vm, Modifier.fillMaxSize())
                } else {
                    screens.SaveableStateProvider("ui") {
                        if (tv) TvRoot(vm, start, ::onVideoVisible) else MobileRoot(vm, start, ::onVideoVisible)
                    }
                }
            }
        }
    }

    /** Nothing is decoded while no screen shows the picture. */
    private fun onVideoVisible(visible: Boolean) {
        // The PiP window replaces the whole interface; that is not leaving the video.
        if (inPip || visible == videoVisible) return
        videoVisible = visible
        if (visible) vm.engine.resume() else vm.engine.suspend()
        updatePip()
    }

    @RequiresApi(26)
    private fun pipParams(): PictureInPictureParams {
        fun action(step: Int, icon: Int, title: String) = RemoteAction(
            Icon.createWithResource(this, icon), title, title,
            PendingIntent.getBroadcast(
                this, step + 1, Intent(PIP_ACTION).setPackage(packageName).putExtra("step", step),
                PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
            ),
        )
        val playing = vm.player.value.playing
        val builder = PictureInPictureParams.Builder()
            .setAspectRatio(Rational(16, 9))
            .setActions(
                listOf(
                    action(-1, android.R.drawable.ic_media_previous, tr("Previous channel")),
                    action(0, if (playing) android.R.drawable.ic_media_pause else android.R.drawable.ic_media_play, tr("Play or pause")),
                    action(1, android.R.drawable.ic_media_next, tr("Next channel")),
                ),
            )
        if (Build.VERSION.SDK_INT >= 31) builder.setAutoEnterEnabled(pipAllowed && videoVisible && playing)
        return builder.build()
    }

    private fun updatePip() {
        if (Build.VERSION.SDK_INT >= 26 && canPip) runCatching { setPictureInPictureParams(pipParams()) }
    }

    // A stream or video handed over by another app. Network addresses only: never a file or content of this device.
    private fun openFrom(intent: Intent?) {
        if (intent?.action == WATCH_REMINDER) {
            // The Watch button of a reminder's notification.
            (application as QuackApp).reminders.dismiss(intent.getIntExtra("id", 0))
            ViewModelProvider(this)[AppViewModel::class.java]
                .watchChannel(intent.getLongExtra("playlist", 0), intent.getStringExtra("key").orEmpty())
        }
        if (intent?.action != Intent.ACTION_VIEW) return
        intent.dataString?.let { ViewModelProvider(this)[AppViewModel::class.java].playAddress(it, UrlSource.REMOTE_PLAYLIST) }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        openFrom(intent)
    }

    override fun onUserLeaveHint() {
        super.onUserLeaveHint()
        // Android 12 and later enter by themselves (see setAutoEnterEnabled).
        if (Build.VERSION.SDK_INT in 26..30 && pipAllowed && videoVisible && vm.player.value.playing) {
            runCatching { enterPictureInPictureMode(pipParams()) }
        }
    }

    override fun onPictureInPictureModeChanged(isInPictureInPictureMode: Boolean, newConfig: Configuration) {
        super.onPictureInPictureModeChanged(isInPictureInPictureMode, newConfig)
        inPip = isInPictureInPictureMode
    }

    override fun onStart() {
        super.onStart()
        (application as QuackApp).reminders.foreground.value = true
        if (resumeOnReturn && videoVisible) vm.engine.resume()
        resumeOnReturn = false
    }

    override fun onStop() {
        super.onStop()
        if (isChangingConfigurations) return
        val app = application as QuackApp
        app.reminders.foreground.value = false
        // An alarm ignored while the app was open must be set again now the timer is off.
        app.scope.launch { app.reminders.arm() }
        val state = vm.player.value
        // A message means a reconnect may be pending; it must not start playing behind the user's back.
        val active = state.playing || state.buffering || state.message != null
        if (state.channel != null && !(vm.settings.value.backgroundAudio && state.playing)) {
            resumeOnReturn = active
            vm.engine.suspend()
        }
    }

    override fun onDestroy() {
        unregisterReceiver(pipReceiver)
        controller?.let(MediaController::releaseFuture)
        if (isFinishing && !vm.settings.value.backgroundAudio) vm.engine.release()
        super.onDestroy()
    }
}
