package app.quacktv.core

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class ReminderTest {
    private val start = 1_800_000_000L

    @Test fun firesAMinuteBeforeTheStart() {
        assertEquals(emptySet<Long>(), ReminderRules.due(listOf(start), start - 61, early = false))
        assertEquals(setOf(start), ReminderRules.due(listOf(start), start - 60, early = false))
        // A late alarm still counts for a while after the start, not for ever.
        assertEquals(setOf(start), ReminderRules.due(listOf(start), start + 600, early = false))
        assertEquals(emptySet<Long>(), ReminderRules.due(listOf(start), start + 601, early = false))
        assertFalse(ReminderRules.isPast(start, start + 600))
        assertTrue(ReminderRules.isPast(start, start + 601))
    }

    @Test fun anAlarmWithAWindowMayArriveEarly() {
        // Only the next one: a later programme must wait for its own time.
        val starts = listOf(start, start, start + 300)
        assertEquals(setOf(start), ReminderRules.due(starts, start - 660, early = true))
        assertEquals(emptySet<Long>(), ReminderRules.due(starts, start - 661, early = true))
        assertEquals(setOf(start, start + 300), ReminderRules.due(starts, start + 240, early = true))
        assertEquals(emptySet<Long>(), ReminderRules.due(emptyList(), start, early = true))
    }

    @Test fun theWindowEndsWhenTheReminderIsDue() {
        assertEquals(start - 660, ReminderRules.windowStart(start, start - 3600))
        // Too close for a window of ten minutes to end in time.
        assertNull(ReminderRules.windowStart(start, start - 660))
    }

    @Test fun saysNowOnlyWhenItIsNearlyNow() {
        assertTrue(ReminderRules.startsNow(start, start - 120))
        assertTrue(ReminderRules.startsNow(start, start + 30))
        assertFalse(ReminderRules.startsNow(start, start - 121))
    }
}
