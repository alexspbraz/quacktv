package app.quacktv.core

/** Where the media starts in a UDP datagram: 0 for raw MPEG-TS, past the header for RTP. */
fun rtpPayloadOffset(packet: ByteArray, length: Int): Int {
    if (length < 12 || (packet[0].toInt() and 0xC0) != 0x80) return 0
    var offset = 12 + 4 * (packet[0].toInt() and 0x0F)
    if ((packet[0].toInt() and 0x10) != 0) {
        if (length < offset + 4) return 0
        offset += 4 + 4 * (((packet[offset + 2].toInt() and 0xFF) shl 8) or (packet[offset + 3].toInt() and 0xFF))
    }
    return if (offset < length) offset else 0
}

/** What a remote button does while a channel is on screen. Back is handled by the system's back dispatcher. */
sealed interface RemoteAction {
    data object ShowBanner : RemoteAction
    data object ChannelList : RemoteAction
    data object QuickSettings : RemoteAction
    data object NextChannel : RemoteAction
    data object PreviousChannel : RemoteAction
    data object PlayPause : RemoteAction
    data object Stop : RemoteAction
    data class Digit(val value: Int) : RemoteAction
}

/** Android key codes; kept here so the table can be tested on the JVM. */
fun remoteAction(keyCode: Int): RemoteAction? = when (keyCode) {
    23, 66, 160 -> RemoteAction.ShowBanner // DPAD_CENTER, ENTER, NUMPAD_ENTER
    165 -> RemoteAction.ShowBanner // INFO
    21, 82, 172 -> RemoteAction.ChannelList // DPAD_LEFT, MENU, GUIDE
    22 -> RemoteAction.QuickSettings // DPAD_RIGHT
    19, 166 -> RemoteAction.NextChannel // DPAD_UP, CHANNEL_UP
    20, 167 -> RemoteAction.PreviousChannel // DPAD_DOWN, CHANNEL_DOWN
    87 -> RemoteAction.NextChannel // MEDIA_NEXT
    88 -> RemoteAction.PreviousChannel // MEDIA_PREVIOUS
    85, 126, 127 -> RemoteAction.PlayPause // MEDIA_PLAY_PAUSE, PLAY, PAUSE
    86 -> RemoteAction.Stop
    in 7..16 -> RemoteAction.Digit(keyCode - 7)
    in 144..153 -> RemoteAction.Digit(keyCode - 144)
    else -> null
}

data class Slot(val start: Long, val stop: Long)

/**
 * The guide cursor is a moment in time; the highlighted programme is whichever covers it in the row.
 * Up and down therefore keep the time, as people expect from a TV guide.
 */
object GuideCursor {
    private const val STEP = 1800L

    fun right(row: List<Slot>, time: Long): Long {
        val current = row.firstOrNull { time >= it.start && time < it.stop }
        val next = current?.stop ?: row.firstOrNull { it.start > time }?.start
        return next ?: (time + STEP)
    }

    fun left(row: List<Slot>, time: Long): Long {
        val current = row.firstOrNull { time >= it.start && time < it.stop }
        val edge = current?.start ?: time
        val previous = row.lastOrNull { it.stop <= edge }
        // Back into the previous programme, or half an hour when there is a gap in the guide.
        return if (previous != null && previous.stop == edge) previous.start else edge - STEP
    }
}
