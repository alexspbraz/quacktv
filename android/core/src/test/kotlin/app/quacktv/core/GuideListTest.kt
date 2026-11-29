package app.quacktv.core

import org.json.JSONArray
import org.junit.Assert.assertEquals
import org.junit.Test
import java.io.File

class GuideListTest {
    // Shared with the desktop apps: both must split the same way.
    @Test fun splitsTheSharedExamples() {
        val cases = JSONArray(File("../../shared/testdata/guide-lists.json").readText())
        for (i in 0 until cases.length()) {
            val case = cases.getJSONObject(i)
            val expected = case.getJSONArray("addresses").let { a -> List(a.length()) { a.getString(it) } }
            assertEquals(case.getString("input"), expected, splitGuides(case.getString("input")))
        }
    }
}
