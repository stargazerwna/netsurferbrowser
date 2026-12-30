package com.netsurferbrowser.app

import android.graphics.Bitmap
import android.os.Bundle
import android.webkit.WebView

enum class Failure { HOST, OFFLINE, TIMEOUT, CONNECT, OTHER, CERTIFICATE, CRASH }

class Tab(val private: Boolean, @Volatile var url: String, var title: String = "") {
    /** Null while the tab sleeps: it then wakes from [state], or by loading [url]. */
    var web: WebView? = null
    var state: Bundle? = null
    var picture: Bitmap? = null
    var failure: Failure? = null
    var failedUrl = ""
    /** The http address to try when the https one, which nobody typed, does not answer. */
    var fallback: String? = null
    var progress = 100
    @Volatile var desktop = false
    var lastUsed = 0L
    /** Blocked requests of the page, counted on background threads. */
    val blocked = java.util.concurrent.atomic.AtomicInteger()
    /** The page whose parts are being requested. Set before the page shows. */
    @Volatile var loading: String = url
    /** The tab that opened this one, to go back to. */
    var opener: Tab? = null
}
