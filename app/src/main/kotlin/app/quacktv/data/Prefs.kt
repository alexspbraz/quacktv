package app.quacktv.data

import app.quacktv.tr
import android.content.Context
import app.quacktv.core.UrlPolicy
import androidx.datastore.preferences.core.MutablePreferences
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.booleanPreferencesKey
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.intPreferencesKey
import androidx.datastore.preferences.core.longPreferencesKey
import androidx.datastore.preferences.core.stringPreferencesKey
import androidx.datastore.preferences.preferencesDataStore
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.map
import org.json.JSONArray
import org.json.JSONObject

data class Settings(
    val playlistId: Long = 0,
    val lastChannelId: Long = 0,
    val bufferSeconds: Int = 10,
    val preferFfmpeg: Boolean = false,
    val passthrough: Boolean = true,
    val autoReconnect: Boolean = true,
    val subtitleLanguage: String = "",
    val subtitlePercent: Int = 100,
    /** 0 fit, 1 fill (stretch), 2 zoom (crop). */
    val aspect: Int = 0,
    val lightTheme: Boolean = false,
    val showLogos: Boolean = true,
    val sortByName: Boolean = false,
    val startOnLastChannel: Boolean = false,
    val backgroundAudio: Boolean = false,
    /** 0 automatic, 1 TV, 2 mobile. */
    val interfaceMode: Int = 0,
    /** Correction for guides with wrong times, in hours. */
    val guideOffsetHours: Int = 0,
    val overscan: Boolean = true,
    /** A language tag such as "pt-PT"; empty follows the device. See [app.quacktv.Language]. */
    val language: String = "",
)

private val Context.store by preferencesDataStore("settings")

private class Field<T>(val key: Preferences.Key<T>, val get: (Settings) -> T, val set: (Settings, T) -> Settings) {
    fun read(p: Preferences, s: Settings) = p[key]?.let { set(s, it) } ?: s
    fun write(p: MutablePreferences, s: Settings) { p[key] = get(s) }
}

private val fields: List<Field<*>> = listOf(
    Field(longPreferencesKey("playlist"), { it.playlistId }, { s, v -> s.copy(playlistId = v) }),
    Field(longPreferencesKey("lastChannel"), { it.lastChannelId }, { s, v -> s.copy(lastChannelId = v) }),
    Field(intPreferencesKey("buffer"), { it.bufferSeconds }, { s, v -> s.copy(bufferSeconds = v) }),
    Field(booleanPreferencesKey("preferFfmpeg"), { it.preferFfmpeg }, { s, v -> s.copy(preferFfmpeg = v) }),
    Field(booleanPreferencesKey("passthrough"), { it.passthrough }, { s, v -> s.copy(passthrough = v) }),
    Field(booleanPreferencesKey("reconnect"), { it.autoReconnect }, { s, v -> s.copy(autoReconnect = v) }),
    Field(stringPreferencesKey("subtitleLanguage"), { it.subtitleLanguage }, { s, v -> s.copy(subtitleLanguage = v) }),
    Field(intPreferencesKey("subtitleSize"), { it.subtitlePercent }, { s, v -> s.copy(subtitlePercent = v) }),
    Field(intPreferencesKey("aspect"), { it.aspect }, { s, v -> s.copy(aspect = v) }),
    Field(booleanPreferencesKey("light"), { it.lightTheme }, { s, v -> s.copy(lightTheme = v) }),
    Field(booleanPreferencesKey("logos"), { it.showLogos }, { s, v -> s.copy(showLogos = v) }),
    Field(booleanPreferencesKey("sortByName"), { it.sortByName }, { s, v -> s.copy(sortByName = v) }),
    Field(booleanPreferencesKey("startOnLast"), { it.startOnLastChannel }, { s, v -> s.copy(startOnLastChannel = v) }),
    Field(booleanPreferencesKey("background"), { it.backgroundAudio }, { s, v -> s.copy(backgroundAudio = v) }),
    Field(intPreferencesKey("interface"), { it.interfaceMode }, { s, v -> s.copy(interfaceMode = v) }),
    Field(intPreferencesKey("guideOffset"), { it.guideOffsetHours }, { s, v -> s.copy(guideOffsetHours = v) }),
    Field(booleanPreferencesKey("overscan"), { it.overscan }, { s, v -> s.copy(overscan = v) }),
    Field(stringPreferencesKey("languageTag"), { it.language }, { s, v -> s.copy(language = v) }),
)

class Prefs(private val context: Context) {
    val flow: Flow<Settings> = context.store.data.map(::decode)

    private fun decode(p: Preferences) = fields.fold(Settings()) { s, f -> f.read(p, s) }

    suspend fun update(change: (Settings) -> Settings) {
        context.store.edit { p ->
            val next = change(decode(p))
            fields.forEach { it.write(p, next) }
        }
    }
}

/** Export and import of the user's setup as JSON. Channels and guides are downloaded again, so they are not included. */
object Backup {
    suspend fun export(repo: Repository, prefs: Settings, includeAddresses: Boolean): String {
        val playlists = JSONArray()
        for (p in repo.dao.playlists()) {
            val o = JSONObject().put("name", p.name).put("refreshHours", p.refreshHours).put("epgHours", p.epgHours)
            if (includeAddresses) o.put("source", Vault.open(p.source)).put("epg", Vault.open(p.epgOverride))
            o.put("favourites", JSONArray(repo.dao.favourites(p.id).map { it.key }))
            o.put("hidden", JSONArray(repo.dao.hidden(p.id).map { it.key }))
            o.put("hiddenGroups", JSONArray(repo.dao.hiddenGroups(p.id).map { it.grp }))
            o.put("mappings", JSONObject().apply { repo.dao.manualMaps(p.id).forEach { put(it.key, it.xmltvId) } })
            playlists.put(o)
        }
        val settings = JSONObject()
            .put("buffer", prefs.bufferSeconds).put("preferFfmpeg", prefs.preferFfmpeg).put("passthrough", prefs.passthrough)
            .put("reconnect", prefs.autoReconnect).put("subtitleLanguage", prefs.subtitleLanguage)
            .put("subtitleSize", prefs.subtitlePercent).put("aspect", prefs.aspect).put("light", prefs.lightTheme)
            .put("logos", prefs.showLogos).put("sortByName", prefs.sortByName).put("startOnLast", prefs.startOnLastChannel)
            .put("background", prefs.backgroundAudio).put("guideOffset", prefs.guideOffsetHours).put("overscan", prefs.overscan).put("language", prefs.language)
        return JSONObject().put("version", 1).put("playlists", playlists).put("settings", settings).toString(2)
    }

    /** Adds the playlists of a backup. Entries exported without an address are skipped. */
    suspend fun import(repo: Repository, prefs: Prefs, text: String): Int {
        val root = JSONObject(text)
        require(root.optInt("version") == 1) { tr("This is not a QuackTV backup.") }
        var added = 0
        val list = root.getJSONArray("playlists")
        for (i in 0 until list.length()) {
            val o = list.getJSONObject(i)
            val source = o.optString("source")
            // A backup file is untrusted: the same rule as for a typed address, and never a plain file path.
            if (!UrlPolicy.isRemote(source) && !source.startsWith("content://")) continue
            val id = repo.addPlaylist(o.getString("name"), source, o.optInt("refreshHours", 24), o.optString("epg"))
            repo.dao.playlist(id)?.let { repo.dao.update(it.copy(epgHours = o.optInt("epgHours", 12))) }
            fun strings(name: String) = o.optJSONArray(name)?.let { a -> List(a.length()) { a.getString(it) } } ?: emptyList()
            strings("favourites").forEachIndexed { n, key -> repo.dao.insert(Favourite(id, key, n.toLong())) }
            strings("hidden").forEach { repo.dao.insert(Hidden(id, it)) }
            strings("hiddenGroups").forEach { repo.dao.insert(HiddenGroup(id, it)) }
            o.optJSONObject("mappings")?.let { m -> for (key in m.keys()) repo.dao.insert(EpgMap(id, key, m.getString(key), true)) }
            added++
        }
        root.optJSONObject("settings")?.let { j ->
            prefs.update { s ->
                s.copy(
                    bufferSeconds = j.optInt("buffer", s.bufferSeconds), preferFfmpeg = j.optBoolean("preferFfmpeg", s.preferFfmpeg),
                    passthrough = j.optBoolean("passthrough", s.passthrough), autoReconnect = j.optBoolean("reconnect", s.autoReconnect),
                    subtitleLanguage = j.optString("subtitleLanguage", s.subtitleLanguage),
                    subtitlePercent = j.optInt("subtitleSize", s.subtitlePercent), aspect = j.optInt("aspect", s.aspect),
                    lightTheme = j.optBoolean("light", s.lightTheme), showLogos = j.optBoolean("logos", s.showLogos),
                    sortByName = j.optBoolean("sortByName", s.sortByName),
                    startOnLastChannel = j.optBoolean("startOnLast", s.startOnLastChannel),
                    backgroundAudio = j.optBoolean("background", s.backgroundAudio),
                    guideOffsetHours = j.optInt("guideOffset", s.guideOffsetHours), overscan = j.optBoolean("overscan", s.overscan),
                    language = j.optString("language", s.language),
                )
            }
        }
        return added
    }
}
