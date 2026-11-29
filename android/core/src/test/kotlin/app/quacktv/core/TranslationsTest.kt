package app.quacktv.core

import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

/**
 * Checks every language file. pt-PT is the reference: it must cover everything. Other languages may be partial
 * (missing text shows in English) but must not contain unknown keys or break the %s placeholders.
 */
class TranslationsTest {
    private fun read(file: File): Map<String, String> {
        val json = JSONObject(file.readText())
        return json.keys().asSequence().associateWith(json::getString)
    }

    private val folder = File("../app/src/main/assets/lang")
    private val reference = read(File(folder, "pt-PT.json")) - "_name"
    private val languages = folder.listFiles().orEmpty().filter { it.extension == "json" }

    // A sentence split over lines with "+" is one literal.
    private val splitLiteral = Regex("""(?<!\\)"\s*\+\s*"""")
    private val sources = File("../app/src/main/kotlin").walk().filter { it.extension == "kt" }
        .map { it.name to it.readText().replace(splitLiteral, "").replace(Regex("""\btr\(\s+"""), "tr(") }.toList()
    private val literal = """"((?:[^"\\]|\\.)*)""""

    private fun unescape(text: String) = text.replace("\\n", "\n").replace("\\\"", "\"")

    @Test fun everyTranslatedCallIsInTheReference() {
        val used = sources.flatMap { (_, text) -> Regex("""\btr\($literal""").findAll(text).map { unescape(it.groupValues[1]) } }
        assertTrue("found only ${used.size}", used.size > 150)
        assertEquals("add these to pt-PT.json", emptyList<String>(), used.filter { it !in reference }.distinct())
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
        assertEquals("wrap these in tr()", emptyList<String>(), left)
    }

    @Test fun everyLanguageFileIsSound() {
        val problems = languages.flatMap { file ->
            val table = read(file)
            val wrong = mutableListOf<String>()
            if (table["_name"].isNullOrBlank()) wrong += "has no \"_name\""
            for ((english, translated) in table - "_name") {
                if (english !in reference) wrong += "unknown text: $english"
                if (translated.isNotEmpty() && english.split("%s").size != translated.split("%s").size) wrong += "%s differs: $english"
                // A lone % would crash when a value is filled in.
                if ("%s" in english && Regex("%(?![s%])").containsMatchIn(translated)) wrong += "stray %: $english"
            }
            wrong.map { "${file.name}: $it" }
        }
        assertEquals(emptyList<String>(), problems)
    }

    @Test fun theReferenceIsComplete() = assertEquals(emptyList<String>(), reference.filterValues { it.isBlank() }.keys.toList())

    @Test fun theTemplateListsTheSameTextAsTheReference() {
        val template = read(File("../docs/translation-template.json")) - "_name"
        assertEquals("run: python tools/translation-template.py", reference.keys, template.keys)
    }
}
