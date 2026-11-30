package app.quacktv.core

import org.json.JSONArray
import org.json.JSONException

/** Is there a newer release? Only version numbers are taken from GitHub's answer. */
object UpdateCheck {
    /** The only address ever opened. */
    const val PAGE = "https://github.com/alexspbraz/quacktv/releases"
    const val LIST = "https://api.github.com/repos/alexspbraz/quacktv/releases?per_page=30"
    private const val DAY = 24 * 60 * 60 * 1000L

    private fun numbers(text: String): List<Int>? {
        val parts = text.split('.').map { it.toIntOrNull() ?: return null }
        return parts.takeIf { it.size == 3 }
    }

    private val order = Comparator<List<Int>> { a, b ->
        a.indices.firstNotNullOfOrNull { i -> (a[i] - b[i]).takeIf { it != 0 } } ?: 0
    }

    /** The newest published version of [line] (such as "android-v") above [current], or null. */
    fun newer(json: String, line: String, current: String): String? {
        val mine = numbers(current) ?: return null
        return try {
            val releases = JSONArray(json)
            (0 until releases.length()).mapNotNull { releases.optJSONObject(it) }
                .filterNot { it.optBoolean("draft") || it.optBoolean("prerelease") }
                .map { it.optString("tag_name") }
                .filter { it.startsWith(line) }
                .mapNotNull { numbers(it.removePrefix(line)) }
                .filter { order.compare(it, mine) > 0 }
                .maxWithOrNull(order)
                ?.joinToString(".")
        } catch (_: JSONException) {
            null
        }
    }

    /** At most once a day, and only when switched on. */
    fun due(enabled: Boolean, lastMs: Long, nowMs: Long) = enabled && (lastMs == 0L || nowMs - lastMs >= DAY || lastMs > nowMs)
}
