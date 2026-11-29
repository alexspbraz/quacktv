package app.quacktv.core

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

class PortugueseTest {
    // A sentence split over lines with "+" is one literal.
    private val splitLiteral = Regex("""(?<!\\)"\s*\+\s*"""")
    private val sources = File("../app/src/main/kotlin").walk().filter { it.extension == "kt" }
        .map { it.name to it.readText().replace(splitLiteral, "").replace(Regex("""\btr\(\s+"""), "tr(") }.toList()
    private val literal = """"((?:[^"\\]|\\.)*)""""

    private fun unescape(text: String) = text.replace("\\n", "\n").replace("\\\"", "\"")

    @Test fun everyTranslatedCallHasAPortugueseText() {
        val used = sources.flatMap { (_, text) -> Regex("""\btr\($literal""").findAll(text).map { unescape(it.groupValues[1]) } }
        assertTrue("found only ${used.size}", used.size > 150)
        assertEquals(emptyList<String>(), used.filter { it !in portuguese }.distinct())
    }

    @Test fun noScreenTextIsLeftOutOfTranslation() {
        // A literal with a word in it, handed straight to something that shows it.
        val shown = Regex("""\b(?:Text|TvText|Line|SettingItem|Heading|Sheet|Shelf|toggle)\($literal""")
        val values = Regex("""\$\{[^}]*\}|\$\w+""")
        val left = sources.flatMap { (name, text) ->
            shown.findAll(text).map { it.groupValues[1] }
                .filter { Regex("[A-Za-z]{3,}").containsMatchIn(it.replace(values, "")) && it != "QuackTV" }
                .map { "$name: $it" }
        }
        assertEquals(emptyList<String>(), left)
    }

    @Test fun translationsKeepTheirPlaceholders() {
        val broken = portuguese.filter { (english, translated) -> english.split("%s").size != translated.split("%s").size }
        assertEquals(emptyMap<String, String>(), broken)
    }
}
