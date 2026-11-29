package app.quacktv.core

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class ControlsTest {
    private fun packet(vararg head: Int) = ByteArray(200).also { b -> head.forEachIndexed { i, v -> b[i] = v.toByte() } }

    @Test fun findsTheMediaInADatagram() {
        assertEquals(0, rtpPayloadOffset(packet(0x47), 188)) // raw transport stream
        assertEquals(12, rtpPayloadOffset(packet(0x80, 33), 200))
        assertEquals(20, rtpPayloadOffset(packet(0x82, 33), 200)) // two contributing sources
        val extended = packet(0x90, 33).also { it[15] = 2 } // extension of two words
        assertEquals(24, rtpPayloadOffset(extended, 200))
        assertEquals(0, rtpPayloadOffset(packet(0x80), 5))
    }

    @Test fun mapsRemoteButtons() {
        assertEquals(RemoteAction.ShowBanner, remoteAction(23))
        assertEquals(RemoteAction.NextChannel, remoteAction(166))
        assertEquals(RemoteAction.Digit(0), remoteAction(7))
        assertEquals(RemoteAction.Digit(9), remoteAction(153))
        assertNull(remoteAction(4)) // BACK
        assertNull(remoteAction(24)) // volume stays with the system
    }

    @Test fun guideCursorStepsThroughProgrammes() {
        val row = listOf(Slot(0, 100), Slot(100, 300), Slot(5000, 6000))
        assertEquals(100L, GuideCursor.right(row, 50))
        assertEquals(300L, GuideCursor.right(row, 150))
        assertEquals(5000L, GuideCursor.right(row, 400)) // from a gap to the next programme
        assertEquals(0L, GuideCursor.left(row, 150))
        assertEquals(3200L, GuideCursor.left(row, 5500)) // a gap before: half an hour back
        assertEquals(1800L, GuideCursor.right(emptyList(), 0))
    }
}
