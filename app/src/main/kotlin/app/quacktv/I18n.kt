package app.quacktv

import android.content.Context
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import org.json.JSONObject
import java.util.Locale

/**
 * The app's language. English is the text in the code; every other language is one file, assets/lang/<tag>.json,
 * found at start, so adding a language needs no code (see TRANSLATING.md). Screens that call [tr] redraw by
 * themselves when the choice changes.
 */
object Language {
    private class Table(val name: String, val texts: Map<String, String>)

    private val device: Locale = Locale.getDefault()
    private var tables: Map<String, Table> = emptyMap()
    private var chosen by mutableStateOf("")

    fun load(context: Context) {
        tables = context.assets.list("lang").orEmpty().filter { it.endsWith(".json") }.mapNotNull { file ->
            // A broken file loses that one language, never the app.
            runCatching {
                val json = JSONObject(context.assets.open("lang/$file").bufferedReader().use { it.readText() })
                val texts = json.keys().asSequence().filter { !it.startsWith("_") }.associateWith(json::getString)
                file.removeSuffix(".json") to Table(json.getString("_name"), texts.filterValues { it.isNotEmpty() })
            }.getOrNull()
        }.toMap()
    }

    /** Tag and own name of every language on offer. */
    val choices: List<Pair<String, String>>
        get() = listOf("en" to "English") + tables.map { it.key to it.value.name }.sortedBy { it.second }

    fun name(tag: String): String? = choices.firstOrNull { it.first == tag }?.second

    fun set(tag: String) {
        chosen = tag
    }

    /** The file in use: the chosen one, else the one for the device (same country first, then same language). */
    private val current: String
        get() {
            if (chosen.isNotEmpty() && (chosen == "en" || chosen in tables)) return chosen
            val exact = device.toLanguageTag()
            return tables.keys.firstOrNull { it == exact }
                ?: tables.keys.sorted().firstOrNull { it.substringBefore('-') == device.language } ?: "en"
        }

    internal val texts: Map<String, String> get() = tables[current]?.texts.orEmpty()

    /** Used for dates and times as well. */
    val locale: Locale
        get() = when {
            current != "en" -> Locale.forLanguageTag(current)
            device.language == "en" -> device
            else -> Locale.UK
        }
}

/** The text in the chosen language; text without a translation is shown as written. */
fun tr(english: String, vararg values: Any?): String {
    val text = Language.texts[english] ?: english
    return if (values.isEmpty()) text else text.format(*values)
}
