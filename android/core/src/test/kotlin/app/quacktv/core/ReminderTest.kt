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

    @Test fun anAlarmMayArriveALittleEarly() {
        val starts = listOf(start, start + 300)
        assertEquals(setOf(start), ReminderRules.due(starts, start - 120, early = true))
        assertEquals(emptySet<Long>(), ReminderRules.due(starts, start - 121, early = true))
        assertEquals(emptySet<Long>(), ReminderRules.due(emptyList(), start, early = true))
    }

    @Test fun eachAlarmIsAimedSoThatEvenALateOneIsInTime() {
        // Android may deliver up to three quarters of the wait late.
        var now = start - 24 * 3600
        var wakes = 0
        while (ReminderRules.due(listOf(start), now, early = true).isEmpty()) {
            val at = ReminderRules.alarmAt(start, now)
            assertTrue(at > now)
            assertTrue(at + (at - now) * 3 / 4 <= start - 60)
            now = at // the earliest delivery, which is the most wakes
            assertTrue(++wakes < 20)
        }
        assertTrue(ReminderRules.startsNow(start, now))
        // The last minute is aimed at directly.
        assertEquals(start - 60, ReminderRules.alarmAt(start, start - 100))
    }

    @Test fun saysNowOnlyWhenItIsNearlyNow() {
        assertTrue(ReminderRules.startsNow(start, start - 120))
        assertTrue(ReminderRules.startsNow(start, start + 30))
        assertFalse(ReminderRules.startsNow(start, start - 121))
    }
}
