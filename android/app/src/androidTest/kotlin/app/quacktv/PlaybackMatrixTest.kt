package app.quacktv

import android.graphics.ImageFormat
import android.media.ImageReader
import android.os.Handler
import android.os.HandlerThread
import android.os.SystemClock
import android.util.Log
import androidx.annotation.OptIn
import androidx.media3.common.util.UnstableApi
import androidx.media3.exoplayer.DecoderReuseEvaluation
import androidx.media3.exoplayer.analytics.AnalyticsListener
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import app.quacktv.data.Channel
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.URL
import kotlin.concurrent.thread

/**
 * Plays each test file with the app's own player on this device and logs what decoded it.
 * Needs tools/test-streams.ps1 running; pass -e host <ip:port> on a real device. Results: logcat tag MATRIX.
 */
@RunWith(AndroidJUnit4::class)
@OptIn(UnstableApi::class)
class PlaybackMatrixTest {
    private val instrumentation = InstrumentationRegistry.getInstrumentation()
    private val app = instrumentation.targetContext.applicationContext as QuackApp
    private val host = InstrumentationRegistry.getArguments().getString("host") ?: "127.0.0.1:8780"

    private lateinit var screen: android.app.Activity

    // Android 15 refuses audio focus to a process with nothing on screen, which would leave the player paused.
    @org.junit.Before fun openTheApp() {
        screen = instrumentation.startActivitySync(
            android.content.Intent(app, MainActivity::class.java).addFlags(android.content.Intent.FLAG_ACTIVITY_NEW_TASK),
        )
        instrumentation.runOnMainSync { screen.window.addFlags(android.view.WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON) }
    }

    @org.junit.After fun closeTheApp() = instrumentation.runOnMainSync { screen.finish() }

    private class Result(val ok: Boolean, val line: String)

    private fun play(name: String, url: String, channel: Channel? = null): Result {
        val thread = HandlerThread("frames").apply { start() }
        val reader = ImageReader.newInstance(1280, 720, ImageFormat.PRIVATE, 4)
        reader.setOnImageAvailableListener({ it.acquireLatestImage()?.close() }, Handler(thread.looper))
        var video = "-"
        var audio = "-"
        var firstFrame = -1L
        var started = 0L
        val listener = object : AnalyticsListener {
            override fun onVideoDecoderInitialized(time: AnalyticsListener.EventTime, decoderName: String, a: Long, b: Long) {
                video = decoderName
            }
            override fun onAudioDecoderInitialized(time: AnalyticsListener.EventTime, decoderName: String, a: Long, b: Long) {
                audio = decoderName
            }
            override fun onRenderedFirstFrame(time: AnalyticsListener.EventTime, output: Any, renderTimeMs: Long) {
                if (firstFrame < 0) firstFrame = SystemClock.elapsedRealtime() - started
            }
        }
        val engine = app.engine
        instrumentation.runOnMainSync {
            engine.release() // a fresh player, so decoder names are reported for every file
            started = SystemClock.elapsedRealtime()
            engine.play(channel ?: Channel(1, 1, "k", name, name, "", url, null, null, null, 1, 0.0, null, null, null))
            engine.player.value!!.apply {
                addAnalyticsListener(listener)
                setVideoSurface(reader.surface)
            }
        }
        var position = 0L
        var message: String? = null
        while (SystemClock.elapsedRealtime() - started < 25_000) {
            Thread.sleep(200)
            instrumentation.runOnMainSync {
                position = engine.player.value?.currentPosition ?: 0
                message = engine.states.value.message
            }
            if (firstFrame >= 0 && position > 2500) break
            if (message != null && SystemClock.elapsedRealtime() - started > 6000) break
        }
        instrumentation.runOnMainSync { engine.release() }
        reader.close()
        thread.quitSafely()
        val ok = firstFrame >= 0 && position > 1000
        val line = "%-18s %-4s first frame %5d ms  video=%s  audio=%s  %s".format(name, if (ok) "OK" else "FAIL", firstFrame, video, audio, message ?: "")
        Log.i("MATRIX", line + "  [" + url.substringAfter("://").substringBefore('/') + "]")
        return Result(ok, line)
    }

    /** Records how the first channels of the installed playlist behave (-e real 5). Never fails: streams come and go. */
    @Test
    fun channelsFromThePlaylist() = kotlinx.coroutines.runBlocking {
        val count = InstrumentationRegistry.getArguments().getString("real")?.toIntOrNull()
        org.junit.Assume.assumeTrue(count != null)
        val dao = app.repository.dao
        val playlist = dao.playlists().first()
        dao.matchRows(playlist.id, 0, count!!).forEach { row ->
            val channel = dao.channel(row.id)!!
            play(channel.name, channel.url, channel)
        }
    }

    @Test
    fun filesAndHls() {
        val required = listOf(
            "hls/live.m3u8", "h264.mp4", "h264.ts", "hevc-ac3.mkv", "h264-eac3.mkv", "h264-dts.mkv", "av1-opus.webm",
            "vp9-vorbis.webm", "h264.flv",
        )
        // Recorded but allowed to fail: device dependent or known gaps.
        val informative = listOf("mpeg2-mp2.ts", "mpeg2.vob", "mpeg4-mp3.avi", "wmv.wmv")
        val failed = required.map { play(it, "http://$host/$it") }.filter { !it.ok }
        informative.forEach { play(it, "http://$host/$it") }
        assertTrue(failed.joinToString("\n") { it.line }, failed.isEmpty())
    }

    /** Raw and RTP-wrapped transport streams, sent to this device over its own loopback. */
    @Test
    fun udpAndRtp() {
        val ts = URL("http://$host/h264.ts").readBytes()
        val failed = listOf("udp" to false, "rtp" to true).mapIndexedNotNull { i, (scheme, wrap) ->
            val port = 15000 + i * 2
            val running = java.util.concurrent.atomic.AtomicBoolean(true)
            val sender = thread {
                DatagramSocket().use { socket ->
                    val to = InetAddress.getByName("127.0.0.1")
                    Thread.sleep(500)
                    var at = 0
                    var sequence = 0
                    while (running.get()) {
                        val chunk = ts.copyOfRange(at, minOf(at + 7 * 188, ts.size))
                        val header = ByteArray(12).also {
                            it[0] = 0x80.toByte()
                            it[1] = 33
                            it[2] = (sequence shr 8).toByte()
                            it[3] = sequence.toByte()
                        }
                        val data = if (wrap) header + chunk else chunk
                        socket.send(DatagramPacket(data, data.size, to, port))
                        sequence++
                        at = if (at + chunk.size >= ts.size) 0 else at + chunk.size
                        if (sequence % 4 == 0) Thread.sleep(8) // roughly the file's bitrate
                    }
                }
            }
            val result = play("$scheme loopback", "$scheme://127.0.0.1:$port")
            running.set(false)
            sender.join()
            result.takeIf { !it.ok }
        }
        assertTrue(failed.joinToString("\n") { it.line }, failed.isEmpty())
    }
}
