package com.netsurferbrowser.app

import android.graphics.Bitmap
import android.os.Bundle
import android.webkit.WebView

enum class Failure { HOST, OFFLINE, TIMEOUT, CONNECT, OTHER, CERTIFICATE, PLAIN, CRASH }

class Tab(val private: Boolean, @Volatile var url: String, var title: String = "") {
    /** Null while the tab sleeps: it then wakes from [state], or by loading [url]. */
    var web: WebView? = null
    var state: Bundle? = null
    var picture: Bitmap? = null
    var failure: Failure? = null
    var failedUrl = ""
    /** The http address to try when the https one, which nobody typed, does not answer. */
    var fallback: String? = null
    /** The address without encryption that was asked for, while https is tried instead. If that fails, the user is asked. */
    @Volatile var plain: String? = null
    /** Something has come back from that try. */
    @Volatile var answered = true
    /** The user is asked while the page before is still there. */
    var still = false
    /** What the user's last step already changed, so that a site that changes it back can't make a circle. */
    val changed: MutableSet<String> = java.util.concurrent.ConcurrentHashMap.newKeySet()
    /** Tells the scripts of the pages about Global Privacy Control. */
    var signal: androidx.webkit.ScriptHandler? = null
    var progress = 100
    @Volatile var desktop = false
    var lastUsed = 0L
    /** Blocked requests of the page, counted on background threads. */
    val blocked = java.util.concurrent.atomic.AtomicInteger()
    /** The count of the page before, to come back to. */
    @Volatile var blockedBefore = 0
    val counting = java.util.concurrent.atomic.AtomicBoolean()
    /** What the lists of advertisements say about [loading]. */
    @Volatile var hiding: Pair<String, Filters.Hiding>? = null
    /** The page whose parts are being requested. Set before the page shows. */
    @Volatile var loading: String = url
    /** The tab that opened this one, to go back to. */
    var opener: Tab? = null
}
