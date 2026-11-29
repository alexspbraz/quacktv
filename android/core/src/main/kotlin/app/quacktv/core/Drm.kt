// Licensed playback settings. The same rules as the desktop apps (Drm.cs).
package app.quacktv.core

import org.json.JSONException
import org.json.JSONObject

/**
 * Licensed playback for one playlist, as the user typed it: which system, the provider's license server and the
 * headers it wants. Nothing here ever comes from a playlist's own tags, and no content keys are accepted.
 * [system] is "widevine" or "playready"; [headers] are "Name: value" lines, sent with license requests only.
 */
data class DrmSettings(val system: String, val license: String, val headers: String = "") {
    val systemName get() = if (system == "playready") "PlayReady" else "Widevine"

    /** What is wrong with the settings (English, to be translated), or null. */
    fun problem(): String? {
        if (system != "widevine" && system != "playready") return "Choose Widevine or PlayReady."
        val host = license.substringAfter("://", "").substringBefore('/')
        if (!license.startsWith("https://", true) || host.isEmpty() || license.any { it.isWhitespace() || it.isISOControl() }) {
            return "The license server must be an https address."
        }
        for (line in lines()) {
            val colon = line.indexOf(':')
            val name = if (colon > 0) line.substring(0, colon) else ""
            if (name.isEmpty() || name.any { !(it in 'a'..'z' || it in 'A'..'Z' || it in '0'..'9' || it == '-' || it == '_') } ||
                line.any { it.isISOControl() }
            ) {
                return "Write each header on its own line as Name: value."
            }
        }
        return null
    }

    fun headerValues(): Map<String, String> = lines().filter { it.indexOf(':') > 0 }
        .associate { it.substringBefore(':').trim() to it.substringAfter(':').trim() }

    private fun lines() = headers.split('\n').map { it.trim() }.filter { it.isNotEmpty() }

    fun toJson(): String = JSONObject().put("system", system).put("license", license).put("headers", headers).toString()

    companion object {
        fun fromJson(json: String): DrmSettings? = try {
            val o = JSONObject(json)
            DrmSettings(o.getString("system"), o.getString("license"), o.optString("headers")).takeIf { it.problem() == null }
        } catch (_: JSONException) {
            null
        }
    }
}
