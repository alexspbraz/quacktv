package app.quacktv

import android.app.Application
import android.content.Context
import androidx.media3.common.util.UnstableApi
import androidx.room.Room
import androidx.work.Constraints
import androidx.work.CoroutineWorker
import androidx.work.ExistingPeriodicWorkPolicy
import androidx.work.NetworkType
import androidx.work.PeriodicWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.WorkerParameters
import app.quacktv.core.Redactor
import app.quacktv.core.resumeAt
import app.quacktv.data.AppDb
import app.quacktv.data.MIGRATION_1_2
import app.quacktv.data.MIGRATION_2_3
import app.quacktv.data.MIGRATION_3_4
import app.quacktv.data.MIGRATION_4_5
import app.quacktv.data.Prefs
import app.quacktv.data.Repository
import app.quacktv.data.ResumePoint
import app.quacktv.playback.PlayerEngine
import app.quacktv.playback.redirectMediaLogs
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import okhttp3.OkHttpClient
import coil3.ImageLoader
import coil3.PlatformContext
import coil3.SingletonImageLoader
import coil3.disk.DiskCache
import okio.Path.Companion.toOkioPath
import java.io.File
import java.time.LocalDateTime
import java.time.format.DateTimeFormatter
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit

/** A small local log, redacted before it is written. Nothing leaves the device unless the user exports it. */
class FileLog(directory: File) {
    private val file = File(directory, "quacktv.log")
    private val old = File(directory, "quacktv.old.log")
    private val writer = Executors.newSingleThreadExecutor()
    private val time = DateTimeFormatter.ofPattern("MM-dd HH:mm:ss")

    fun write(message: String) {
        val line = "${LocalDateTime.now().format(time)} ${Redactor.redact(message).replace('\n', ' ').take(500)}\n"
        writer.execute {
            runCatching {
                if (file.length() > 256 * 1024) {
                    old.delete()
                    file.renameTo(old)
                }
                file.appendText(line)
            }
        }
    }

    fun read(): String = listOf(old, file).filter { it.exists() }.joinToString("") { it.readText() }
}

/** The composition root: a handful of long-lived objects, wired by hand. */
@UnstableApi
class QuackApp : Application(), SingletonImageLoader.Factory {
    // Channel logos are small; Coil's default may take up to 250 MB of a small TV box.
    override fun newImageLoader(context: PlatformContext) = ImageLoader.Builder(context)
        .diskCache { DiskCache.Builder().directory(cacheDir.resolve("image_cache").toOkioPath()).maxSizeBytes(50L * 1024 * 1024).build() }
        .build()

    val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    val log by lazy { FileLog(filesDir) }
    val http by lazy {
        OkHttpClient.Builder().connectTimeout(15, TimeUnit.SECONDS).readTimeout(20, TimeUnit.SECONDS).build()
    }
    val database by lazy { Room.databaseBuilder(this, AppDb::class.java, "quacktv.db").addMigrations(MIGRATION_1_2, MIGRATION_2_3, MIGRATION_3_4, MIGRATION_4_5).build() }
    val repository by lazy { Repository(this, database, http) }
    val prefs by lazy { Prefs(this) }
    val reminders by lazy { Reminders(this, repository.dao, scope) }
    val engine by lazy {
        PlayerEngine(this, http, log::write).also { engine ->
            engine.onProgress = { channel, position, duration ->
                // A single address belongs to no playlist, so there is nowhere to keep its position.
                if (channel.playlistId != 0L) scope.launch {
                    // The playlist may have been removed meanwhile.
                    runCatching {
                        val at = resumeAt(position, duration)
                        if (at == null) repository.dao.clearResume(channel.playlistId, channel.key)
                        else repository.dao.insert(ResumePoint(channel.playlistId, channel.key, at))
                    }
                }
            }
        }
    }

    override fun onCreate() {
        super.onCreate()
        // A download cut off by the system killing the app would otherwise stay forever. Nothing is downloading yet.
        cacheDir.listFiles { file -> file.name.startsWith("fetch") && file.name.endsWith(".tmp") }?.forEach { it.delete() }
        Language.load(this)
        redirectMediaLogs(log::write)
        scope.launch {
            prefs.flow.collect {
                Language.set(it.language)
                engine.configure(it)
            }
        }
        reminders.start()
        // One periodic job; what is actually due depends on each playlist's own intervals.
        WorkManager.getInstance(this).enqueueUniquePeriodicWork(
            "refresh", ExistingPeriodicWorkPolicy.KEEP,
            PeriodicWorkRequestBuilder<RefreshWorker>(6, TimeUnit.HOURS)
                .setConstraints(Constraints.Builder().setRequiredNetworkType(NetworkType.CONNECTED).setRequiresBatteryNotLow(true).build())
                .build(),
        )
    }
}

class RefreshWorker(context: Context, parameters: WorkerParameters) : CoroutineWorker(context, parameters) {
    @androidx.annotation.OptIn(UnstableApi::class)
    override suspend fun doWork(): Result {
        val app = applicationContext as QuackApp
        app.prefs.flow.first()
        app.repository.refreshDue(app.log::write)
        return Result.success()
    }
}
