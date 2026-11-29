package app.quacktv

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import app.quacktv.core.portuguese
import java.util.Locale

/** The app's language. Screens that call [tr] redraw by themselves when it changes. */
object Language {
    const val SYSTEM = 0
    const val ENGLISH = 1
    const val PORTUGUESE = 2

    val names = listOf("System default", "English", "Português (Portugal)")
    private val device: Locale = Locale.getDefault()
    private var chosen by mutableStateOf(SYSTEM)

    /** Used for dates and times as well. */
    val locale: Locale
        get() = when (chosen) {
            ENGLISH -> if (device.language == "en") device else Locale.UK
            PORTUGUESE -> Locale.forLanguageTag("pt-PT")
            else -> device
        }

    val isPortuguese get() = locale.language == "pt"

    fun set(value: Int) {
        chosen = value
    }
}

/** The text in the chosen language; text without a translation is shown as written. */
fun tr(english: String, vararg values: Any?): String {
    val text = if (Language.isPortuguese) portuguese[english] ?: english else english
    return if (values.isEmpty()) text else text.format(*values)
}
