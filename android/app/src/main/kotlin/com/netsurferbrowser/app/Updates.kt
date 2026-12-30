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
            val info = runCatching { read() }.getOrNull()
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

    private fun read(): UpdateInfo? {
        val c = URL(FILE).openConnection() as HttpURLConnection
        try {
            c.connectTimeout = 10_000
            c.readTimeout = 10_000
            c.instanceFollowRedirects = false
            c.useCaches = false
            // Android's own text would name the model of the phone.
            c.setRequestProperty("User-Agent", "NSBR/" + BuildConfig.VERSION_NAME.substringBefore('-'))
            if (c.responseCode != 200) return null
            val bytes = ByteArray(4096)
            var size = 0
            c.inputStream.use { s -> while (size < bytes.size) { val n = s.read(bytes, size, bytes.size - size); if (n < 0) break; size += n } }
            return UpdateInfo.parse(String(bytes, 0, size))
        } finally { c.disconnect() }
    }

    companion object {
        const val FILE = "https://netsurferbrowser.com/4/android.json"
        const val PAGE = "https://netsurferbrowser.com/4/#android"
    }
}
