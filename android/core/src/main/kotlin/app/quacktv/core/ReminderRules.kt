package app.quacktv.core

/** When a programme reminder fires. All times are UTC seconds. */
object ReminderRules {
    const val LEAD = 60L
    /** A late alarm still counts this long after the start. */
    const val GRACE = 600L
    /** An alarm this close ahead of time counts. */
    private const val EARLY = 60L

    fun isPast(start: Long, now: Long) = now > start + GRACE

    /** Which of the pending starts to announce now. [early]: an alarm woke us, which may be a little ahead of time. */
    fun due(starts: List<Long>, now: Long, early: Boolean): Set<Long> =
        starts.filter { !isPast(it, now) && now >= it - LEAD - (if (early) EARLY else 0) }.toSet()

    /**
     * When to ask for the next alarm. Without the exact-alarm permission Android delivers between the time asked
     * and three quarters of the wait later, so ask for 4/7 of the wait: even the latest delivery is then in time.
     * An early one asks again, closer.
     */
    fun alarmAt(start: Long, now: Long): Long {
        val left = start - LEAD - now
        return if (left <= EARLY) start - LEAD else now + left * 4 / 7
    }

    fun startsNow(start: Long, now: Long) = start - now <= 2 * LEAD
}
