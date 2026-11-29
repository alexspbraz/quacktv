package app.quacktv.core

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class DrmTest {
    @Test fun settingsAreChecked() {
        fun good(system: String, license: String, headers: String = "") = DrmSettings(system, license, headers).problem() == null
        assertEquals(true, good("widevine", "https://host/license", "Authorization: Bearer x"))
        assertEquals(true, good("playready", "https://host/license"))
        assertEquals(false, good("clearkey", "https://host/license"))
        assertEquals(false, good("widevine", "http://host/license"))
        assertEquals(false, good("widevine", "https:///license"))
        assertEquals(false, good("widevine", "https://host/license", "no colon here"))
        assertEquals(false, good("widevine", "https://host/license", "Bad Name: x"))
    }

    @Test fun headersAndStorageRoundTrip() {
        val drm = DrmSettings("widevine", "https://host/license", "Authorization: Bearer a:b\n\nX-Token:  t ")
        assertEquals(mapOf("Authorization" to "Bearer a:b", "X-Token" to "t"), drm.headerValues())
        assertEquals(drm, DrmSettings.fromJson(drm.toJson()))
        assertNull(DrmSettings.fromJson("{\"system\":\"clearkey\",\"license\":\"https://h/l\"}"))
        assertNull(DrmSettings.fromJson("not json"))
    }
}
