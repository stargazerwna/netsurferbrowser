package com.netsurferbrowser.app

import android.os.Handler
import android.os.Looper
import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URL
import kotlin.concurrent.thread

/** What the update file on the web site says about the newest NetSurfer for Android. */
data class UpdateInfo(val code: Int, val name: String) {
    companion object {
        /** Null when the text is not an update file. The file can't name an address, so it can't lead anyone to another site. */
        fun parse(text: String): UpdateInfo? = runCatching {
            val o = JSONObject(text)
            val code = o.get("versionCode") as Int
            val name = (o.get("versionName") as String).filter { it.isLetterOrDigit() || it in ".- " }.trim().take(40)
            UpdateInfo(code, name).takeIf { code > 0 && name.isNotEmpty() }
        }.getOrNull()

        /** Also true when the clock of the phone went back, so that a wrong date can't stop the checks for years. */
        fun due(now: Long, next: Long) = now >= next || next - now > 8 * DAY
        const val DAY = 24 * 60 * 60 * 1000L
    }
}

/** A link on the start page that NetSurfer's web site can change without a new version. */
data class StartLink(val en: String, val el: String, val url: String) {
    fun title(language: String) = if (language == "el") el else en

    companion object {
        const val FILE = "https://netsurferbrowser.com/browser/start-links.json"
        const val LIMIT = 16_384
        val builtIn = listOf(StartLink("NetSurfer Mail", "NetSurfer Mail", "https://netsurferbrowser.com/mail/"), StartLink("Support NetSurfer", "Στηρίξτε τον NetSurfer", "https://netsurferbrowser.com/donate/"))
        private val address = Regex("https://netsurferbrowser\\.com([/?#][^\\s\\\\\"<>]*)?", RegexOption.IGNORE_CASE)

        /** Null when the file as a whole is no good. The links can only lead to NetSurfer's own site. */
        fun parse(text: String): List<StartLink>? = runCatching {
            if (text.length > LIMIT) return null
            val all = JSONObject(text).getJSONArray("links")
            (0 until all.length()).mapNotNull { i ->
                val o = all.opt(i) as? JSONObject ?: return@mapNotNull null
                val en = title(o.opt("en")) ?: return@mapNotNull null
                val el = if (o.has("el")) title(o.opt("el")) ?: return@mapNotNull null else en
                StartLink(en, el, (o.opt("url") as? String)?.takeIf(address::matches) ?: return@mapNotNull null)
            }.distinctBy { it.url }.take(8).ifEmpty { null }
        }.getOrNull()

        private val hidden = setOf(Character.CONTROL, Character.FORMAT, Character.LINE_SEPARATOR, Character.PARAGRAPH_SEPARATOR, Character.SURROGATE, Character.UNASSIGNED, Character.PRIVATE_USE)
        private fun title(x: Any?) = (x as? String)?.takeIf { s -> s.isNotBlank() && s.length <= 40 && s.codePoints().noneMatch { Character.getType(it).toByte() in hidden } }
    }
}

/** Looks on the web site for a newer version, at most once a day. It only tells: the user downloads and installs. */
class Updates(private val a: MainActivity) {
    private val store get() = a.store
    private val main = Handler(Looper.getMainLooper())
    private var busy = false

    fun automatic() {
        if (store.checkUpdates && !busy && UpdateInfo.due(System.currentTimeMillis(), store.nextUpdateCheck) && a.online()) check(false)
    }

    /** Speaks only when there is something new, unless the user asked. */
    fun check(asked: Boolean) {
        if (busy) return
        busy = true
        store.nextUpdateCheck = System.currentTimeMillis() + UpdateInfo.DAY
        thread(name = "updates") {
            val info = runCatching { read(FILE, 4096)?.let(UpdateInfo::parse) }.getOrNull()
            // The links of the start page come along, unless the daily check is off.
            if (store.checkUpdates) runCatching { read(StartLink.FILE, 4 * StartLink.LIMIT + 1)?.let(store::saveLinks) }
            main.post { busy = false; tell(info, asked) }
        }
    }

    private fun tell(info: UpdateInfo?, asked: Boolean) {
        if (a.isFinishing || a.isDestroyed) return
        if (info == null) { if (asked) say(R.string.update_failed); return }
        if (info.code <= BuildConfig.VERSION_CODE) { if (asked) say(R.string.update_none); return }
        // Not over a video or while the user types. The next start asks again.
        if (!asked && !a.idle) { store.nextUpdateCheck = 0; return }
        a.dialog().setTitle(R.string.update_title).setMessage(a.getString(R.string.update_text, info.name, BuildConfig.VERSION_NAME))
            .setPositiveButton(R.string.update_open) { _, _ -> a.openPage(PAGE) }
            .setNegativeButton(R.string.update_later) { _, _ -> store.nextUpdateCheck = System.currentTimeMillis() + 7 * UpdateInfo.DAY }
            .show()
    }

    private fun say(text: Int) { a.dialog().setMessage(text).setPositiveButton(R.string.ok, null).show() }

    private fun read(address: String, limit: Int): String? {
        val c = URL(address).openConnection() as HttpURLConnection
        try {
            c.connectTimeout = 10_000
            c.readTimeout = 10_000
            c.instanceFollowRedirects = false
            c.useCaches = false
            // Android's own text would name the model of the phone.
            c.setRequestProperty("User-Agent", "NSBR/$SHORT_VERSION")
            if (c.responseCode != 200) return null
            val bytes = ByteArray(limit)
            var size = 0
            c.inputStream.use { s -> while (size < bytes.size) { val n = s.read(bytes, size, bytes.size - size); if (n < 0) break; size += n } }
            return String(bytes, 0, size)
        } finally { c.disconnect() }
    }

    companion object {
        const val FILE = "https://netsurferbrowser.com/4/android.json"
        const val PAGE = "https://netsurferbrowser.com/4/#android"
    }
}
