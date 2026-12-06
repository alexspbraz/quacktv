package app.quacktv.playback

import app.quacktv.tr
import android.content.Context
import android.net.Uri
import android.net.wifi.WifiManager
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import androidx.media3.common.AudioAttributes
import androidx.media3.common.C
import androidx.media3.common.MediaItem
import androidx.media3.common.MediaMetadata
import androidx.media3.common.MimeTypes
import androidx.media3.common.PlaybackException
import androidx.media3.common.Player
import androidx.media3.common.TrackSelectionOverride
import androidx.media3.common.Tracks
import androidx.media3.common.util.Log
import androidx.media3.common.util.UnstableApi
import androidx.media3.datasource.BaseDataSource
import androidx.media3.datasource.DataSource
import androidx.media3.datasource.DataSpec
import androidx.media3.datasource.DefaultDataSource
import androidx.media3.datasource.okhttp.OkHttpDataSource
import androidx.media3.exoplayer.DefaultLoadControl
import androidx.media3.exoplayer.DefaultRenderersFactory
import androidx.media3.exoplayer.ExoPlayer
import androidx.media3.exoplayer.analytics.AnalyticsListener
import androidx.media3.exoplayer.audio.AudioSink
import androidx.media3.exoplayer.audio.DefaultAudioSink
import androidx.media3.exoplayer.source.DefaultMediaSourceFactory
import app.quacktv.core.DrmSettings
import app.quacktv.core.FreezeWatch
import app.quacktv.core.Kind
import app.quacktv.core.ReconnectPolicy
import app.quacktv.core.UrlPolicy
import app.quacktv.core.rtpPayloadOffset
import app.quacktv.data.Channel
import app.quacktv.data.Settings
import io.github.anilbeesetti.nextlib.media3ext.ffdecoder.NextRenderersFactory
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import okhttp3.OkHttpClient
import java.io.IOException
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.MulticastSocket

data class PlayerState(
    val channel: Channel? = null,
    val playing: Boolean = false,
    val buffering: Boolean = false,
    /** Shown over the video; never contains an address. */
    val message: String? = null,
    val live: Boolean = true,
    val tracks: Tracks = Tracks.EMPTY,
    val speed: Float = 1f,
    val volume: Float = 1f,
    val width: Int = 0,
    val height: Int = 0,
    /** Licensed playback: such pictures can only be drawn on the standard video surface. */
    val licensed: Boolean = false,
)

/** UDP unicast or multicast, with the RTP header removed when there is one. */
@UnstableApi
private class DatagramSource : BaseDataSource(true) {
    private var socket: DatagramSocket? = null
    private var uri: Uri? = null
    private val buffer = ByteArray(65536)
    private var offset = 0
    private var end = 0

    override fun open(dataSpec: DataSpec): Long {
        uri = dataSpec.uri
        val host = dataSpec.uri.host?.trimStart('@').orEmpty()
        val port = dataSpec.uri.port
        if (port <= 0) throw IOException("missing port")
        transferInitializing(dataSpec)
        val address = if (host.isEmpty()) null else InetAddress.getByName(host)
        socket = if (address?.isMulticastAddress == true) {
            MulticastSocket(port).apply {
                reuseAddress = true
                @Suppress("DEPRECATION") joinGroup(address)
            }
        } else {
            DatagramSocket(null).apply { reuseAddress = true; bind(InetSocketAddress(port)) }
        }.apply { soTimeout = 8000; receiveBufferSize = 4 * 1024 * 1024 }
        offset = 0
        end = 0
        transferStarted(dataSpec)
        return C.LENGTH_UNSET.toLong()
    }

    override fun read(target: ByteArray, targetOffset: Int, length: Int): Int {
        if (length == 0) return 0
        val s = socket ?: throw IOException("closed")
        if (offset >= end) {
            val packet = DatagramPacket(buffer, buffer.size)
            s.receive(packet)
            offset = rtpPayloadOffset(buffer, packet.length)
            end = packet.length
        }
        val n = minOf(length, end - offset)
        buffer.copyInto(target, targetOffset, offset, offset + n)
        offset += n
        bytesTransferred(n)
        return n
    }

    override fun getUri() = uri

    override fun close() {
        socket?.close()
        if (socket != null) transferEnded()
        socket = null
        uri = null
    }
}

/** udp:// and rtp:// go to [DatagramSource]; everything else to Media3's own sources. */
@UnstableApi
private class RoutingSource(private val other: DataSource, private val datagram: DataSource = DatagramSource()) : DataSource {
    private var current: DataSource = other
    override fun addTransferListener(listener: androidx.media3.datasource.TransferListener) {
        other.addTransferListener(listener)
        datagram.addTransferListener(listener)
    }
    override fun open(dataSpec: DataSpec): Long {
        current = if (dataSpec.uri.scheme?.lowercase() in listOf("udp", "rtp")) datagram else other
        return current.open(dataSpec)
    }
    override fun read(buffer: ByteArray, offset: Int, length: Int) = current.read(buffer, offset, length)
    override fun getUri() = current.uri
    override fun getResponseHeaders() = current.responseHeaders
    override fun close() = current.close()
}

private val PROTECTED get() = tr("This channel is protected (DRM), which QuackTV does not play.")

/**
 * The one player of the app. It is reused for every channel, so zapping does not rebuild decoders' owners,
 * and only released when playback settings change or the app lets go of it. Main thread only.
 */
@UnstableApi
class PlayerEngine(private val context: Context, private val http: OkHttpClient, private val log: (String) -> Unit) {
    private val state = MutableStateFlow(PlayerState())
    val states = state.asStateFlow()

    private val handler = Handler(Looper.getMainLooper())
    // Its own handler: the other one is emptied on every channel change.
    private val sleeper = Handler(Looper.getMainLooper())
    private val sleeping = MutableStateFlow(0)
    /** The sleep timer's chosen minutes; 0 is off. */
    val sleepMinutes = sleeping.asStateFlow()

    /** Stops playback after [minutes]; 0 switches the timer off. */
    // shortcut: with nothing playing and the screen off, Android may run this late; an alarm if that matters.
    fun sleepAfter(minutes: Int) {
        sleeper.removeCallbacksAndMessages(null)
        sleeping.value = minutes
        if (minutes > 0) {
            sleeper.postDelayed({
                sleeping.value = 0
                stop()
            }, minutes * 60_000L)
        }
    }
    private val infoShown = MutableStateFlow(false)
    /** Whether the stream information is drawn over the picture; kept from channel to channel. */
    val showInfo = infoShown.asStateFlow()
    private var videoDecoder: String? = null
    private var audioUnderruns = 0
    /** Frames drawn and the time, at the last look: the difference is the measured frame rate. */
    private var lastFrames = 0 to 0L
    private val policy = ReconnectPolicy()
    private var settings = Settings()
    private var exo: ExoPlayer? = null
    private var builtWith: List<Any>? = null
    /** The next load gets a new player and a new video surface, as leaving the channel and coming back does. */
    private var renew = false
    private val renewals = MutableStateFlow(0)
    /** Goes up whenever the video surface has to be made anew. */
    val surfaces = renewals.asStateFlow()
    private var asHls = false
    /** The current channel's licensed playback settings; null for ordinary playback. */
    private var drm: DrmSettings? = null
    /** Set when the device's decoder failed on this channel: the bundled software decoders are tried first. */
    private var softwareDecoding = false
    private var subtitle: Uri? = null
    /** Where the next load starts; 0 means the beginning (or the live edge). */
    private var startAt = 0L
    /** Told how far into a film playback is, every so often and whenever it is about to be lost. */
    var onProgress: (Channel, positionMs: Long, durationMs: Long) -> Unit = { _, _, _ -> }
    private val ticker = Handler(Looper.getMainLooper())
    private val tick = object : Runnable {
        override fun run() {
            remember()
            ticker.postDelayed(this, 10_000)
        }
    }
    private val freeze = FreezeWatch()
    /** Whether the picture has somewhere to be drawn; without that (background sound) it rightly stands still. */
    private var onSurface = false
    private val watch = object : Runnable {
        override fun run() {
            lookForFreeze()
            if (exo?.isPlaying == true) ticker.postDelayed(this, 1_000)
        }
    }
    private val multicast by lazy {
        (context.applicationContext.getSystemService(Context.WIFI_SERVICE) as WifiManager)
            .createMulticastLock("quacktv").apply { setReferenceCounted(false) }
    }

    /** Current player for video surfaces and the media session; null until something has been played. */
    private val playerState = MutableStateFlow<ExoPlayer?>(null)
    val player = playerState.asStateFlow()

    fun configure(value: Settings) {
        settings = value
    }

    /** Notes the position of the film that is loaded. Nothing is noted before its length is known. */
    private fun remember() {
        val channel = state.value.channel ?: return
        val player = exo ?: return
        if (channel.kind != Kind.VOD) return
        val duration = player.duration
        val position = player.currentPosition
        if (duration == C.TIME_UNSET || position <= 0) return
        startAt = position
        onProgress(channel, position, duration)
    }

    /** Some devices' decoders stop delivering pictures while the sound goes on; loading the channel again cures it. */
    private fun lookForFreeze() {
        val player = exo ?: return
        val channel = state.value.channel ?: return
        val video = player.videoDecoderCounters
        val audio = player.audioDecoderCounters
        if (!settings.autoReconnect || !onSurface || !player.isPlaying || channel.kind == Kind.VOD ||
            !ReconnectPolicy.applies(channel.url, false) || video == null || audio == null
        ) {
            freeze.reset()
            return
        }
        video.ensureUpdated()
        audio.ensureUpdated()
        if (!freeze.frozen(SystemClock.elapsedRealtime(), video.renderedOutputBufferCount, audio.renderedOutputBufferCount)) return
        log("picture froze (${video.renderedOutputBufferCount} drawn, ${video.droppedBufferCount} dropped); loading the channel again")
        renew = true
        player.stop() // gives the decoders back, as leaving the channel does
        recover(true, tr("The picture froze."))
    }

    private fun build(): ExoPlayer {
        val key = listOf(settings.bufferSeconds, settings.preferFfmpeg || softwareDecoding, settings.passthrough, settings.subtitleLanguage, settings.audioLanguage)
        exo?.let { if (builtWith == key && !renew) return it }
        // The old player goes only once the new one is published, so the media session moves over and stays.
        val old = exo
        ticker.removeCallbacks(tick)
        ticker.removeCallbacks(watch)
        handler.removeCallbacksAndMessages(null)
        old?.removeListener(listener)
        old?.removeAnalyticsListener(analytics)
        if (renew) renewals.value++
        renew = false
        builtWith = key
        onSurface = false

        val renderers = object : NextRenderersFactory(context) {
            override fun buildAudioSink(context: Context, enableFloatOutput: Boolean, enableAudioTrackPlaybackParams: Boolean): AudioSink? =
                if (settings.passthrough) super.buildAudioSink(context, enableFloatOutput, enableAudioTrackPlaybackParams)
                // Without a context the sink assumes a plain stereo device, so everything is decoded here.
                else @Suppress("DEPRECATION") DefaultAudioSink.Builder().build()
        }.setExtensionRendererMode(
            if (settings.preferFfmpeg || softwareDecoding) DefaultRenderersFactory.EXTENSION_RENDERER_MODE_PREFER
            else DefaultRenderersFactory.EXTENSION_RENDERER_MODE_ON,
        ).setEnableDecoderFallback(true)

        val min = settings.bufferSeconds.coerceIn(2, 120) * 1000
        val load = DefaultLoadControl.Builder().setBufferDurationsMs(min, maxOf(min * 2, 20_000), 1000, 2000)
            // On a low-memory device the default (about 140 MB) can exhaust the app, so keep to a quarter.
            // Others keep the default.
            .apply { Runtime.getRuntime().maxMemory().let { if (it < 256L * 1024 * 1024) setTargetBufferBytes((it / 4).toInt()) } }
            .build()
        val player = ExoPlayer.Builder(context, renderers).setLoadControl(load).build()
        player.setAudioAttributes(
            AudioAttributes.Builder().setUsage(C.USAGE_MEDIA).setContentType(C.AUDIO_CONTENT_TYPE_MOVIE).build(), true,
        )
        player.setHandleAudioBecomingNoisy(true)
        player.setWakeMode(C.WAKE_MODE_NETWORK)
        if (settings.subtitleLanguage.isNotEmpty()) {
            player.trackSelectionParameters = player.trackSelectionParameters.buildUpon()
                .setPreferredTextLanguage(settings.subtitleLanguage).build()
        }
        if (settings.audioLanguage.isNotEmpty()) {
            player.trackSelectionParameters = player.trackSelectionParameters.buildUpon()
                .setPreferredAudioLanguage(settings.audioLanguage).build()
        }
        player.volume = state.value.volume
        player.addListener(listener)
        player.addAnalyticsListener(analytics)
        player.setPlaybackSpeed(state.value.speed)
        exo = player
        playerState.value = player
        old?.release()
        return player
    }

    private val analytics = object : AnalyticsListener {
        override fun onSurfaceSizeChanged(eventTime: AnalyticsListener.EventTime, width: Int, height: Int) {
            onSurface = width != 0 && height != 0
        }

        override fun onVideoDecoderInitialized(eventTime: AnalyticsListener.EventTime, decoderName: String, initializedTimestampMs: Long, initializationDurationMs: Long) {
            videoDecoder = decoderName
        }

        override fun onAudioUnderrun(eventTime: AnalyticsListener.EventTime, bufferSize: Int, bufferSizeMs: Long, elapsedSinceLastFeedMs: Long) {
            audioUnderruns++
        }
    }

    private val listener = object : Player.Listener {
        override fun onIsPlayingChanged(isPlaying: Boolean) {
            ticker.removeCallbacks(tick)
            ticker.removeCallbacks(watch)
            freeze.reset()
            if (isPlaying) ticker.postDelayed(watch, 1_000)
            if (isPlaying) ticker.postDelayed(tick, 10_000) else remember()
            if (isPlaying) {
                policy.playing(SystemClock.elapsedRealtime())
                state.update { it.copy(playing = true, message = it.message?.takeIf { m -> m == PROTECTED }) }
            } else {
                state.update { it.copy(playing = false) }
            }
        }

        override fun onPlaybackStateChanged(playbackState: Int) {
            state.update {
                it.copy(
                    buffering = playbackState == Player.STATE_BUFFERING,
                    live = exo?.let { p -> p.isCurrentMediaItemLive || p.duration == C.TIME_UNSET } ?: true,
                )
            }
            if (playbackState == Player.STATE_ENDED) {
                // A finished film stays finished; only live streams are reconnected.
                if (state.value.channel?.kind == Kind.VOD) startAt = 0 else recover(false, tr("The stream ended."))
            }
        }

        override fun onTracksChanged(tracks: Tracks) {
            state.update { it.copy(tracks = tracks) }
            // Tracks exist but none can be used: without saying so this is just a silent black screen.
            if (tracks.groups.isNotEmpty() && tracks.groups.none { it.isSelected }) {
                val protected = tracks.groups.any { g -> (0 until g.length).any { g.getTrackFormat(it).drmInitData != null } }
                state.update { it.copy(buffering = false, message = if (!protected) tr("This device cannot decode the stream.") else if (drm == null) PROTECTED else tr("This device cannot play this kind of protection.")) }
            }
        }

        override fun onVideoSizeChanged(videoSize: androidx.media3.common.VideoSize) =
            state.update { it.copy(width = videoSize.width, height = videoSize.height) }

        override fun onPlayerError(error: PlaybackException) {
            log("playback error ${error.errorCodeName}: ${error.cause?.javaClass?.simpleName}")
            val player = exo ?: return
            when {
                error.errorCode == PlaybackException.ERROR_CODE_BEHIND_LIVE_WINDOW -> {
                    player.seekToDefaultPosition()
                    player.prepare()
                }
                // An address without an extension that turns out to be an HLS playlist.
                error.errorCode == PlaybackException.ERROR_CODE_PARSING_CONTAINER_UNSUPPORTED && !asHls &&
                    state.value.channel?.url?.let(UrlPolicy::isRemote) == true -> {
                    asHls = true
                    load()
                }
                // A hardware decoder can accept a stream and then fail on it. Once per channel, before giving up.
                error.errorCode in 4000..4999 && !softwareDecoding && !settings.preferFfmpeg -> {
                    log("decoder failed; trying the software decoder")
                    remember()
                    softwareDecoding = true
                    handler.post { load() } // not from inside the failing player's own callback
                }
                error.errorCode in 2000..2999 -> recover(true, describe(error))
                else -> state.update { it.copy(buffering = false, message = describe(error)) }
            }
        }
    }

    private fun describe(error: PlaybackException) = when (error.errorCode) {
        PlaybackException.ERROR_CODE_IO_BAD_HTTP_STATUS -> tr("The server refused the stream.")
        in 2000..2999 -> tr("Cannot reach the stream.")
        in 3000..3999 -> tr("This stream's format is not supported.")
        in 4000..4999 -> tr("This device cannot decode the stream.")
        in 5000..5999 -> tr("Audio output failed.")
        in 6000..6999 -> when {
            drm == null -> PROTECTED
            error.errorCode == PlaybackException.ERROR_CODE_DRM_SCHEME_UNSUPPORTED -> tr("This device cannot play this kind of protection.")
            error.errorCode == PlaybackException.ERROR_CODE_DRM_LICENSE_ACQUISITION_FAILED -> tr("The license server refused or could not be reached.")
            error.errorCode == PlaybackException.ERROR_CODE_DRM_LICENSE_EXPIRED -> tr("The license has expired.")
            else -> tr("Protected playback failed.")
        }
        else -> tr("Playback failed.")
    }

    private fun recover(failed: Boolean, reason: String) {
        val url = state.value.channel?.url ?: return
        if (!ReconnectPolicy.applies(url, failed)) {
            if (failed) state.update { it.copy(message = reason, buffering = false) }
            return
        }
        val delay = if (settings.autoReconnect) policy.next(SystemClock.elapsedRealtime()) else null
        if (delay == null) {
            state.update { it.copy(message = reason, buffering = false) }
            return
        }
        remember() // the reload continues where the film broke off
        state.update { it.copy(message = reason + " " + tr("Reconnecting (%s/%s)…", policy.attempt, policy.limit)) }
        handler.removeCallbacksAndMessages(null)
        handler.postDelayed({ load() }, delay)
    }

    fun play(channel: Channel, fromMs: Long = 0, licence: DrmSettings? = null) {
        remember()
        handler.removeCallbacksAndMessages(null)
        policy.reset()
        asHls = false
        softwareDecoding = false
        drm = licence
        videoDecoder = null
        audioUnderruns = 0
        lastFrames = 0 to 0L
        subtitle = null
        startAt = fromMs
        exo?.setPlaybackSpeed(1f)
        state.update { PlayerState(channel = channel, buffering = true, volume = it.volume, licensed = licence != null) }
        load()
    }

    /** Starts the channel over with a new player and video surface; a film goes on from where it was. */
    fun reload() {
        if (state.value.channel == null) return
        remember()
        handler.removeCallbacksAndMessages(null)
        policy.reset()
        renew = true
        exo?.stop()
        state.update { it.copy(message = null, buffering = true) }
        load()
    }

    private fun load() {
        val channel = state.value.channel ?: return
        if (!UrlPolicy.isAllowed(channel.url)) {
            state.update { it.copy(message = tr("That address is not allowed."), buffering = false) }
            return
        }
        val licensed = drm
        if (licensed != null && !DeviceDrm.supports(licensed)) {
            exo?.stop()
            state.update { it.copy(message = tr("This device cannot play this kind of protection."), buffering = false) }
            return
        }
        val player = build()
        val headers = buildMap {
            channel.headers?.lineSequence()?.forEach { line ->
                val colon = line.indexOf(": ")
                if (colon > 0) put(line.substring(0, colon), line.substring(colon + 2))
            }
            channel.referrer?.let { put("Referer", it) }
        }
        val web = OkHttpDataSource.Factory(http)
            .setUserAgent(channel.userAgent ?: "QuackTV")
            .setDefaultRequestProperties(headers)
        val default = DefaultDataSource.Factory(context, web)
        val sources = DataSource.Factory { RoutingSource(default.createDataSource()) }

        val item = MediaItem.Builder()
            .setUri(channel.url)
            .setMediaMetadata(MediaMetadata.Builder().setTitle(channel.name).build())
            .apply { if (asHls) setMimeType(MimeTypes.APPLICATION_M3U8) }
            .apply {
                // Only used if the stream is encrypted. The license address is forced to the user's own, so the
                // headers (often an access token) never go to an address found inside a stream.
                licensed?.let {
                    setDrmConfiguration(
                        MediaItem.DrmConfiguration.Builder(DeviceDrm.uuid(it))
                            .setLicenseUri(it.license)
                            .setLicenseRequestHeaders(it.headerValues())
                            .setForceDefaultLicenseUri(true)
                            .build(),
                    )
                }
            }
            .apply {
                subtitle?.let {
                    val name = it.lastPathSegment.orEmpty().lowercase()
                    val type = when {
                        name.endsWith(".vtt") -> MimeTypes.TEXT_VTT
                        name.endsWith(".ass") || name.endsWith(".ssa") -> MimeTypes.TEXT_SSA
                        else -> MimeTypes.APPLICATION_SUBRIP
                    }
                    setSubtitleConfigurations(
                        listOf(
                            MediaItem.SubtitleConfiguration.Builder(it).setMimeType(type)
                                .setSelectionFlags(C.SELECTION_FLAG_DEFAULT).build(),
                        ),
                    )
                }
            }
            .build()

        val scheme = channel.url.substringBefore("://").lowercase()
        if (scheme == "udp" || scheme == "rtp") multicast.acquire() else if (multicast.isHeld) multicast.release()
        val source = DefaultMediaSourceFactory(context).setDataSourceFactory(sources).createMediaSource(item)
        player.setMediaSource(source, if (startAt > 0) startAt else C.TIME_UNSET)
        player.prepare()
        player.playWhenReady = true
    }

    fun togglePause() {
        val player = exo ?: return
        if (player.playbackState == Player.STATE_IDLE) {
            resume()
        } else if (player.playWhenReady) {
            player.pause()
        } else {
            if (state.value.live) player.seekToDefaultPosition()
            player.play()
        }
    }

    fun seekTo(positionMs: Long) {
        val player = exo ?: return
        if (player.duration != C.TIME_UNSET) player.seekTo(positionMs.coerceIn(0, player.duration))
    }

    fun seekBy(deltaMs: Long) = seekTo((exo?.currentPosition ?: 0) + deltaMs)

    /** Position and length in milliseconds; length is 0 while unknown. */
    fun progress(): Pair<Long, Long> = exo?.let { it.currentPosition to it.duration.coerceAtLeast(0) } ?: (0L to 0L)

    fun stop() {
        remember()
        ticker.removeCallbacks(tick)
        ticker.removeCallbacks(watch)
        handler.removeCallbacksAndMessages(null)
        exo?.stop()
        if (multicast.isHeld) multicast.release()
        state.update { PlayerState(volume = it.volume) }
    }

    /** Leaving the screen: give the decoders back but remember the channel. */
    fun suspend() {
        remember()
        handler.removeCallbacksAndMessages(null)
        exo?.stop()
        if (multicast.isHeld) multicast.release()
    }

    fun resume() {
        val player = exo ?: return
        if (state.value.channel != null && player.playbackState == Player.STATE_IDLE) {
            policy.reset()
            load()
        }
    }

    fun showInfo(on: Boolean) {
        infoShown.value = on
    }

    /** What is playing and how it is going, as label and value; no addresses. Looked at once a second while shown. */
    fun info(): List<Pair<String, String>> {
        val player = exo ?: return emptyList()
        val video = player.videoFormat
        val audio = player.audioFormat
        fun rate(bits: Int) = if (bits > 0) "${bits / 1000} kbit/s" else null
        fun join(vararg parts: String?) = parts.filterNotNull().joinToString(", ").ifEmpty { null }
        // "video/avc" reads as "avc"; the kind is already the label.
        fun short(type: String?) = type?.substringAfter('/')

        val counters = player.videoDecoderCounters
        counters?.ensureUpdated()
        val now = SystemClock.elapsedRealtime()
        val rendered = counters?.renderedOutputBufferCount ?: 0
        val (before, then) = lastFrames
        lastFrames = rendered to now
        // A new decoder starts counting again, so a fall is not a rate.
        val measured = if (then > 0 && now > then && rendered >= before) "%.1f fps".format((rendered - before) * 1000f / (now - then)) else null
        val stated = video?.frameRate?.takeIf { it > 0 }?.let { "%.2f fps".format(it) }

        return listOf(
            tr("Format") to short((video ?: audio)?.containerMimeType),
            tr("Video") to join(short(video?.sampleMimeType), video?.codecs, rate(video?.bitrate ?: 0)),
            tr("Resolution") to video?.takeIf { it.width > 0 }?.let { "${it.width}×${it.height}" },
            tr("Frame rate") to if (stated != null && measured != null) tr("%s (now %s)", stated, measured) else stated ?: measured,
            tr("Audio") to join(
                short(audio?.sampleMimeType), audio?.sampleRate?.takeIf { it > 0 }?.let { "$it Hz" },
                audio?.channelCount?.takeIf { it > 0 }?.let { "$it ch" }, rate(audio?.bitrate ?: 0),
            ),
            tr("Decoding") to videoDecoder?.takeIf { video != null },
            tr("Dropped frames") to counters?.droppedBufferCount?.toString(),
            tr("Audio interruptions") to audioUnderruns.toString(),
            tr("Buffered") to "%.1f s".format(player.totalBufferedDuration / 1000f),
        ).mapNotNull { (label, value) -> value?.let { label to it } }
    }

    fun setVolume(value: Float) {
        val volume = value.coerceIn(0f, 1f)
        exo?.volume = volume
        state.update { it.copy(volume = volume) }
    }

    fun setSpeed(speed: Float) {
        exo?.setPlaybackSpeed(speed)
        state.update { it.copy(speed = speed) }
    }

    /** [index] within the group, or null to switch that kind of track off (subtitles) or back to automatic. */
    fun selectTrack(group: Tracks.Group, index: Int?) {
        val player = exo ?: return
        val builder = player.trackSelectionParameters.buildUpon()
            .clearOverridesOfType(group.type)
            .setTrackTypeDisabled(group.type, index == null && group.type == C.TRACK_TYPE_TEXT)
        if (index != null) builder.addOverride(TrackSelectionOverride(group.mediaTrackGroup, index))
        player.trackSelectionParameters = builder.build()
    }

    fun addSubtitle(uri: Uri) {
        remember()
        subtitle = uri
        exo?.let {
            it.trackSelectionParameters = it.trackSelectionParameters.buildUpon().setTrackTypeDisabled(C.TRACK_TYPE_TEXT, false).build()
        }
        load()
    }

    fun release() {
        remember()
        drop()
    }

    private fun drop() {
        ticker.removeCallbacks(tick)
        ticker.removeCallbacks(watch)
        handler.removeCallbacksAndMessages(null)
        exo?.release()
        exo = null
        playerState.value = null
        builtWith = null
    }
}

/** Media3 logs full stream addresses; route everything through the redacting log instead. */
@UnstableApi
fun redirectMediaLogs(write: (String) -> Unit) {
    Log.setLogger(object : Log.Logger {
        override fun d(tag: String, message: String, throwable: Throwable?) {}
        override fun i(tag: String, message: String, throwable: Throwable?) {}
        override fun w(tag: String, message: String, throwable: Throwable?) = write("$tag: $message ${throwable?.message.orEmpty()}")
        override fun e(tag: String, message: String, throwable: Throwable?) = write("$tag: $message ${throwable?.message.orEmpty()}")
    })
}
