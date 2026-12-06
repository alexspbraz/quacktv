package app.quacktv.core

/**
 * Notices a picture that has stopped while the sound goes on, from how many pictures and sound buffers the
 * decoders have put out. Looked at about once a second.
 */
class FreezeWatch {
    private var video = -1
    private var audio = 0
    private var at = 0L
    private var moving = 0
    private var stillSince = -1L

    /** For another channel, or after any time in which a still picture was to be expected. */
    fun reset() {
        video = -1
        moving = 0
        stillSince = -1L
    }

    /** True once, when the picture has stood still for [LIMIT_MS] with the sound running. */
    fun frozen(nowMs: Long, videoCount: Int, audioCount: Int): Boolean {
        when {
            // First look, or a new decoder counting from the start.
            video < 0 || videoCount < video -> reset()
            videoCount > video -> {
                moving++
                stillSince = -1L
            }
            // Only a picture that was moving can freeze: a still or slide-show channel never gets this far.
            moving < ARMED_AFTER -> moving = 0
            audioCount <= audio -> stillSince = -1L
            stillSince < 0 -> stillSince = at
        }
        video = videoCount
        audio = audioCount
        at = nowMs
        if (stillSince < 0 || nowMs - stillSince < LIMIT_MS) return false
        reset()
        return true
    }

    private companion object {
        const val LIMIT_MS = 8000L
        const val ARMED_AFTER = 5
    }
}
