package com.netsurferbrowser.app

import android.app.Application
import android.content.Context
import android.util.AtomicFile
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.Executors
import kotlin.concurrent.thread

class App : Application() {
    lateinit var store: Store private set
    override fun onCreate() { super.onCreate(); if (!SealActivity.isOwnProcess()) { store = Store(this); thread { store.filters } } }
}

data class Visit(val url: String, val title: String, val time: Long, val count: Int)
data class SavedTab(val url: String, val title: String)
/** What the user may choose for one site: pages without encryption, and no blocking of advertisements. */
enum class SiteChoice { PLAIN, UNPROTECTED }

/** Everything that NetSurfer keeps on the phone. The lists never change in place, so any thread may read them. */
class Store(private val context: Context) {
    private val prefs = context.getSharedPreferences("settings", Context.MODE_PRIVATE)
    private val disk = Executors.newSingleThreadExecutor()

    private fun flag(key: String, default: Boolean) = object {
        operator fun getValue(s: Any?, p: Any?) = prefs.getBoolean(key, default)
        operator fun setValue(s: Any?, p: Any?, v: Boolean) = prefs.edit().putBoolean(key, v).apply()
    }

    var theme: String
        get() = prefs.getString("theme", null) ?: Theme.AUTOMATIC
        set(v) = prefs.edit().putString("theme", v).apply()
    var engine: SearchEngine
        get() = SearchEngine.byName(prefs.getString("engine", null))
        set(v) = prefs.edit().putString("engine", v.name).apply()
    var textZoom: Int
        get() = prefs.getInt("textZoom", 100)
        set(v) = prefs.edit().putInt("textZoom", v).apply()
    var barAtBottom by flag("barAtBottom", false)
    var blockTrackers by flag("blockTrackers", true)
    var blockCookies by flag("blockCookies", true)
    var httpsFirst by flag("httpsFirst", true)
    var cleanLinks by flag("cleanLinks", true)
    var privacyControl by flag("privacyControl", true)
    var darkPages by flag("darkPages", false)
    var restoreTabs by flag("restoreTabs", true)
    var checkUpdates by flag("checkUpdates", true)
    var nextUpdateCheck: Long
        get() = prefs.getLong("nextUpdateCheck", 0)
        set(v) = prefs.edit().putLong("nextUpdateCheck", v).apply()

    /** EasyList and EasyPrivacy. Made in the background when NetSurfer starts. */
    val filters: Filters? by lazy { runCatching { Filters(context.assets.open("lists.txt").use { it.readBytes() }) }.getOrNull() }

    // What the user chose for single sites. What is chosen in private tabs is only remembered until the last one closes.
    private val sites = context.getSharedPreferences("sites", Context.MODE_PRIVATE)
    private val privateSites = ConcurrentHashMap<String, Boolean>()
    private fun key(what: SiteChoice, host: String) = what.name + " " + host.lowercase().removePrefix("www.")
    fun isException(what: SiteChoice, host: String, private: Boolean) = key(what, host).let { (if (private) privateSites[it] else null) ?: sites.contains(it) }
    fun setException(what: SiteChoice, host: String, private: Boolean, on: Boolean) {
        val k = key(what, host)
        if (private) privateSites[k] = on else sites.edit().apply { if (on) putBoolean(k, true) else remove(k) }.apply()
    }
    fun forgetPrivateSites() = privateSites.clear()
    fun forgetSites() = sites.edit().clear().apply()

    /** NetSurfer's own links on the start page. The saved copy of the file on the web site is read with the same care as a new one. */
    @Volatile var links: List<StartLink> = load("start-links.json")?.let(StartLink::parse) ?: StartLink.builtIn
        private set
    fun saveLinks(text: String) { links = StartLink.parse(text) ?: return; write("start-links.json") { text } }

    @Volatile var bookmarks: List<Bookmark> = load("bookmarks.csr")?.let { runCatching { Bookmarks.readCsr(it) }.getOrNull() } ?: listOf(
        Bookmark(title = "NetSurfer", url = "https://netsurferbrowser.com/"),
        Bookmark(title = "Bookmarks", url = ONLINE_BOOKMARKS),
        Bookmark(title = "Wikipedia", url = "https://www.wikipedia.org/"),
        Bookmark(title = "Translate", url = "https://translate.google.com/"),
    )
        private set

    fun saveBookmarks(items: List<Bookmark>) { bookmarks = items; write("bookmarks.csr") { Bookmarks.writeCsr(items) } }

    /** Newest first, one entry for each address. */
    @Volatile var history: List<Visit> = load("history.json")?.let { text -> runCatching {
        JSONArray(text).objects().map { Visit(it.getString("u"), it.optString("t"), it.getLong("d"), it.optInt("n", 1)) }
    }.getOrNull() } ?: emptyList()
        private set
    private var historyChanged = false

    fun visit(url: String, title: String) {
        if (!Address.isWeb(url) || Address.isInternal(url)) return
        val key = url.substringBefore('#')
        val old = history.firstOrNull { it.url == key }
        setHistory((listOf(Visit(key, title.ifEmpty { old?.title ?: "" }, System.currentTimeMillis(), (old?.count ?: 0) + 1)) + history.filter { it !== old }).take(5000))
    }
    fun title(url: String, title: String) {
        val key = url.substringBefore('#')
        if (title.isNotEmpty()) setHistory(history.map { if (it.url == key) it.copy(title = title) else it })
    }
    fun forget(url: String) = setHistory(history.filter { it.url != url })
    fun clearHistory() { setHistory(emptyList()); flush() }
    private fun setHistory(items: List<Visit>) { history = items; historyChanged = true }

    /** Writes the history if it changed. Called when NetSurfer leaves the screen, because writing at each page would be slow. */
    fun flush() {
        if (!historyChanged) return
        historyChanged = false
        val items = history
        write("history.json") { JSONArray(items.map { JSONObject().put("u", it.url).put("t", it.title).put("d", it.time).put("n", it.count) }).toString() }
    }

    fun loadSession(): Pair<List<SavedTab>, Int> = runCatching {
        val o = JSONObject(load("session.json") ?: return emptyList<SavedTab>() to 0)
        o.getJSONArray("tabs").objects().map { SavedTab(it.getString("u"), it.optString("t")) } to o.optInt("current")
    }.getOrDefault(emptyList<SavedTab>() to 0)

    fun saveSession(tabs: List<SavedTab>, current: Int) = write("session.json") {
        JSONObject().put("current", current).put("tabs", JSONArray(tabs.map { JSONObject().put("u", it.url).put("t", it.title) })).toString()
    }

    private fun JSONArray.objects() = (0 until length()).map { getJSONObject(it) }
    private fun load(name: String) = runCatching { String(AtomicFile(File(context.filesDir, name)).readFully()) }.getOrNull()
    private fun write(name: String, text: () -> String) = disk.execute {
        val file = AtomicFile(File(context.filesDir, name))
        runCatching {
            val out = file.startWrite()
            try { out.write(text().toByteArray()); file.finishWrite(out) } catch (e: Exception) { file.failWrite(out) }
        }
    }

    companion object { const val ONLINE_BOOKMARKS = "https://bookmarks.netsurferbrowser.com/" }
}
