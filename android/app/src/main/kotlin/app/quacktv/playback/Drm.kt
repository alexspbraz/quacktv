package app.quacktv.playback

import android.media.MediaDrm
import androidx.media3.common.C
import app.quacktv.core.DrmSettings
import app.quacktv.tr
import java.util.UUID

/** The device's own protection modules (Android MediaDrm). Asked, never assumed: not every device has each one. */
object DeviceDrm {
    fun uuid(drm: DrmSettings): UUID = if (drm.system == "playready") C.PLAYREADY_UUID else C.WIDEVINE_UUID

    fun supports(drm: DrmSettings): Boolean = has(uuid(drm))

    private fun has(system: UUID) = runCatching { MediaDrm.isCryptoSchemeSupported(system) }.getOrDefault(false)

    /** "Widevine: L1 (hardware)", "PlayReady: not available" and so on, for the settings screens. */
    fun describe(): List<String> = listOf("Widevine" to C.WIDEVINE_UUID, "PlayReady" to C.PLAYREADY_UUID).map { (name, system) ->
        if (!has(system)) return@map "$name: ${tr("not available")}"
        val level = if (system != C.WIDEVINE_UUID) null else runCatching {
            val module = MediaDrm(system)
            try { module.getPropertyString("securityLevel") } finally { @Suppress("DEPRECATION") module.release() }
        }.getOrNull()
        "$name: " + when (level) {
            null, "" -> tr("available")
            "L1" -> "L1 (" + tr("hardware") + ")"
            else -> "$level (" + tr("software") + ")"
        }
    }
}
