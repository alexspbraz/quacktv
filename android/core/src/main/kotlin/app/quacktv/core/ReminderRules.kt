package app.quacktv.core

/** When a programme reminder fires. All times are UTC seconds. */
object ReminderRules {
    const val LEAD = 60L
    /** A late alarm still counts this long after the start. */
    const val GRACE = 600L
    /** The narrowest window Android 12 and later give an inexact alarm. */
    const val WINDOW = 600L

    fun isPast(start: Long, now: Long) = now > start + GRACE

    /**
     * Which of the pending starts, earliest first, to announce now. [early]: an alarm with a window woke us, which
     * may be up to [WINDOW] ahead of time; that counts for the next programme only.
     */
    fun due(starts: List<Long>, now: Long, early: Boolean): Set<Long> {
        val first = starts.firstOrNull { !isPast(it, now) } ?: return emptySet()
        return starts.filter { !isPast(it, now) && now >= it - LEAD - (if (early && it == first) WINDOW else 0) }.toSet()
    }

    /** Where a window must open so that it closes as the reminder falls due; null when it is too close for one. */
    fun windowStart(start: Long, now: Long): Long? = (start - LEAD - WINDOW).takeIf { it > now }

    fun startsNow(start: Long, now: Long) = start - now <= 2 * LEAD
}
