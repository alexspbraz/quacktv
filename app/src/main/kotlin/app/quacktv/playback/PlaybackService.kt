package app.quacktv.playback

import android.app.PendingIntent
import android.content.Intent
import androidx.media3.common.util.UnstableApi
import androidx.media3.session.MediaSession
import androidx.media3.session.MediaSessionService
import app.quacktv.MainActivity
import app.quacktv.QuackApp
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch

/** Publishes the shared player as a media session, which gives the notification, headset keys and background audio. */
@UnstableApi
class PlaybackService : MediaSessionService() {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private var session: MediaSession? = null

    override fun onCreate() {
        super.onCreate()
        scope.launch {
            (application as QuackApp).engine.player.collect { player ->
                val current = session
                when {
                    player == null -> {
                        current?.let { removeSession(it); it.release() }
                        session = null
                    }
                    current == null -> {
                        val open = PendingIntent.getActivity(
                            this@PlaybackService, 0, Intent(this@PlaybackService, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE,
                        )
                        session = MediaSession.Builder(this@PlaybackService, player).setSessionActivity(open).build()
                            .also(::addSession)
                    }
                    else -> current.player = player
                }
            }
        }
    }

    override fun onGetSession(controllerInfo: MediaSession.ControllerInfo): MediaSession? = session

    override fun onTaskRemoved(rootIntent: Intent?) {
        (application as QuackApp).engine.stop()
        stopSelf()
    }

    override fun onDestroy() {
        scope.cancel()
        session?.release()
        session = null
        super.onDestroy()
    }
}
