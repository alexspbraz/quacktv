// Programme reminders: an exact timer while the app is open, alarms and a notification when it is not.
package app.quacktv

import android.app.AlarmManager
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Build
import androidx.annotation.OptIn
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import androidx.media3.common.util.UnstableApi
import app.quacktv.core.ReminderRules
import app.quacktv.data.LibraryDao
import app.quacktv.data.PendingReminder
import app.quacktv.data.Reminder
import app.quacktv.ui.timeText
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch

const val WATCH_REMINDER = "app.quacktv.WATCH_REMINDER"
private const val DISMISS = "app.quacktv.DISMISS_REMINDER"
private const val ALARM = "app.quacktv.REMINDER_ALARM"
private const val CHANNEL = "reminders"

/** One notification, and one set of intents, per reminder. */
val PendingReminder.notificationId get() = "$playlistId/$key/$start".hashCode()

fun reminderText(r: PendingReminder, now: Long = System.currentTimeMillis() / 1000): String =
    if (ReminderRules.startsNow(r.start, now)) tr("%s starts now on %s", r.title, r.channel.orEmpty())
    else tr("%s starts at %s on %s", r.title, timeText(r.start), r.channel.orEmpty())

class Reminders(private val context: Context, private val dao: LibraryDao, private val scope: CoroutineScope) {
    /** Set by the activity. */
    val foreground = MutableStateFlow(false)

    /** Reminders that fired while the app was open and are still on screen. */
    val banners = MutableStateFlow<List<PendingReminder>>(emptyList())

    private val alarms get() = context.getSystemService(AlarmManager::class.java)

    fun start() = scope.launch {
        arm()
        // While the app is open its own timer is exact, and televisions show no notifications.
        combine(dao.reminders(), foreground) { list, open -> if (open) list.firstOrNull() else null }.collectLatest { next ->
            if (next == null) return@collectLatest
            val at = (next.start - ReminderRules.LEAD) * 1000
            // In short steps: delay() does not count time asleep, and the clock may be set meanwhile.
            while (System.currentTimeMillis() < at) delay((at - System.currentTimeMillis()).coerceIn(1, 15_000))
            // Its own job: firing changes the list, which would cancel this one half way.
            scope.launch { fire(early = false) }
        }
    }

    suspend fun add(playlistId: Long, key: String, start: Long, title: String) {
        dao.insert(Reminder(playlistId, key, start, title))
        arm()
    }

    suspend fun remove(playlistId: Long, key: String, start: Long) {
        dao.deleteReminder(playlistId, key, start)
        arm()
    }

    /** Announces what is due and sets the next alarm. Deleting first makes sure each is announced once. */
    suspend fun fire(early: Boolean, now: Long = System.currentTimeMillis() / 1000) {
        val pending = dao.reminderList()
        val due = ReminderRules.due(pending.map { it.start }, now, early)
        for (r in pending.filter { it.start in due }) {
            if (dao.deleteReminder(r.playlistId, r.key, r.start) == 0) continue
            notify(r, now)
            if (foreground.value) banners.update { it + r }
        }
        arm(now)
    }

    /** One alarm for the earliest reminder: a new one replaces it. */
    suspend fun arm(now: Long = System.currentTimeMillis() / 1000) {
        dao.deletePastReminders(now - ReminderRules.GRACE)
        // Neither needs the exact-alarm permission. The window is punctual on an awake device; the other one
        // also fires while it dozes, though it may be later.
        val window = alarm("window")
        val idle = alarm("idle")
        alarms.cancel(window)
        alarms.cancel(idle)
        val next = dao.reminderList().firstOrNull() ?: return
        ReminderRules.windowStart(next.start, now)?.let {
            alarms.setWindow(AlarmManager.RTC_WAKEUP, it * 1000, ReminderRules.WINDOW * 1000, window)
        }
        alarms.setAndAllowWhileIdle(AlarmManager.RTC_WAKEUP, (next.start - ReminderRules.LEAD) * 1000, idle)
    }

    private fun alarm(which: String): PendingIntent = PendingIntent.getBroadcast(
        context, 0, Intent(context, ReminderReceiver::class.java).setAction(ALARM).setData(Uri.parse("quacktv://alarm/$which")),
        PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
    )

    fun dismiss(id: Int) {
        NotificationManagerCompat.from(context).cancel(id)
        banners.update { list -> list.filter { it.notificationId != id } }
    }

    private fun notify(r: PendingReminder, now: Long) {
        val manager = NotificationManagerCompat.from(context)
        if (!manager.areNotificationsEnabled()) return
        if (Build.VERSION.SDK_INT >= 26) {
            context.getSystemService(NotificationManager::class.java)
                .createNotificationChannel(NotificationChannel(CHANNEL, tr("Reminders"), NotificationManager.IMPORTANCE_HIGH))
        }
        val id = r.notificationId
        val watch = PendingIntent.getActivity(
            context, id,
            Intent(context, MainActivity::class.java).setAction(WATCH_REMINDER).setData(Uri.parse("quacktv://watch/$id"))
                .putExtra("playlist", r.playlistId).putExtra("key", r.key).putExtra("id", id)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_SINGLE_TOP),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
        )
        val dismiss = PendingIntent.getBroadcast(
            context, id,
            Intent(context, ReminderReceiver::class.java).setAction(DISMISS).setData(Uri.parse("quacktv://dismiss/$id")).putExtra("id", id),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
        )
        val notification: Notification = NotificationCompat.Builder(context, CHANNEL)
            .setSmallIcon(R.drawable.ic_monochrome)
            .setContentTitle("QuackTV")
            .setContentText(reminderText(r, now))
            .setStyle(NotificationCompat.BigTextStyle().bigText(reminderText(r, now)))
            .setPriority(NotificationCompat.PRIORITY_HIGH)
            .setCategory(NotificationCompat.CATEGORY_REMINDER)
            .setContentIntent(watch)
            .addAction(0, tr("Watch"), watch)
            .addAction(0, tr("Dismiss"), dismiss)
            .setAutoCancel(true)
            .setTimeoutAfter(((r.start + ReminderRules.GRACE - now) * 1000).coerceAtLeast(60_000))
            .build()
        // The permission can be taken away between the check and here.
        try {
            manager.notify(id, notification)
        } catch (_: SecurityException) {
        }
    }
}

/** Alarms, the Dismiss button, and the two events after which alarms are gone: a restart and an update. */
@OptIn(UnstableApi::class)
class ReminderReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val app = context.applicationContext as QuackApp
        if (intent.action == DISMISS) return app.reminders.dismiss(intent.getIntExtra("id", 0))
        val pending = goAsync()
        app.scope.launch {
            try {
                // A process started for this alarm has not read the chosen language yet.
                Language.set(app.prefs.flow.first().language)
                when (intent.action) {
                    // While the app is open its own timer announces, to the second.
                    ALARM -> if (!app.reminders.foreground.value) app.reminders.fire(early = true)
                    Intent.ACTION_BOOT_COMPLETED, Intent.ACTION_MY_PACKAGE_REPLACED -> app.reminders.fire(early = false)
                }
            } finally {
                pending.finish()
            }
        }
    }
}
