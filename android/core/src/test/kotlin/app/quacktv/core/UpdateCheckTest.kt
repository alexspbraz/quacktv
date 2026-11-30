package app.quacktv.core

import org.junit.Assert.assertEquals
import org.junit.Test

class UpdateCheckTest {
    private fun release(tag: String, draft: Boolean = false, pre: Boolean = false) =
        """{"tag_name":"$tag","draft":$draft,"prerelease":$pre}"""

    @Test fun findsTheNewestPublishedVersionOfItsOwnLineByNumber() {
        val json = listOf(
            release("desktop-v9.0.0"), release("android-v1.0.9"), release("android-v1.0.10"),
            release("android-v2.0.0", draft = true), release("android-v3.0.0", pre = true), release("android-vnext"), "7",
        ).joinToString(",", "[", "]")
        assertEquals("1.0.10", UpdateCheck.newer(json, "android-v", "1.0.1"))
        assertEquals(null, UpdateCheck.newer(json, "android-v", "1.0.10"))
        assertEquals(null, UpdateCheck.newer("""{"message":"rate limited"}""", "android-v", "1.0.0"))
        assertEquals(null, UpdateCheck.newer("<html>", "android-v", "1.0.0"))
    }

    @Test fun isOffUntilSwitchedOnAndThenOnceADay() {
        val now = 10 * 86_400_000L
        assertEquals(false, UpdateCheck.due(false, 0, now))
        assertEquals(true, UpdateCheck.due(true, 0, now))
        assertEquals(false, UpdateCheck.due(true, now - 7_200_000, now))
        assertEquals(true, UpdateCheck.due(true, now - 86_400_000, now))
    }
}
