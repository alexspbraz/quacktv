package app.quacktv.core

import org.junit.Assert.assertEquals
import org.junit.Test

class FreezeWatchTest {
    /** One look a second; each pair is the video and audio counts. Returns the seconds that said "frozen". */
    private fun run(vararg looks: Pair<Int, Int>) = FreezeWatch().let { watch ->
        looks.indices.filter { watch.frozen(it * 1000L, looks[it].first, looks[it].second) }
    }

    private fun playing(seconds: Int) = Array(seconds) { it * 25 to it * 40 }
    private fun stuck(seconds: Int, video: Int, audioFrom: Int) = Array(seconds) { video to audioFrom + (it + 1) * 40 }

    @Test fun aPictureThatStopsWhileSoundGoesOnIsSaidOnce() =
        assertEquals(listOf(17), run(*playing(10), *stuck(15, 225, 360)))

    @Test fun aShortHiccupIsLeftAlone() =
        assertEquals(emptyList<Int>(), run(*playing(10), *stuck(7, 225, 360), 250 to 700, 275 to 740))

    @Test fun everythingStoppingIsNotAFrozenPicture() =
        assertEquals(emptyList<Int>(), run(*playing(10), *Array(20) { 225 to 360 }))

    @Test fun aChannelThatNeverMovedIsLeftAlone() =
        assertEquals(emptyList<Int>(), run(*stuck(30, 1, 0)))

    @Test fun aSlideShowIsLeftAlone() =
        assertEquals(emptyList<Int>(), run(*Array(60) { it / 12 to it * 40 }))

    @Test fun aNewDecoderCountingFromNothingIsNotAFreeze() =
        assertEquals(emptyList<Int>(), run(*playing(10), *stuck(12, 0, 360)))

    @Test fun afterAResetItHasToSeeMovementAgain() {
        val watch = FreezeWatch()
        playing(10).forEachIndexed { i, (v, a) -> watch.frozen(i * 1000L, v, a) }
        watch.reset()
        assertEquals(false, (0 until 20).any { watch.frozen(20_000L + it * 1000, 225, 400 + it * 40) })
    }
}
