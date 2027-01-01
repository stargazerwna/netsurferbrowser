package com.netsurferbrowser.app

import android.annotation.SuppressLint
import android.app.AlertDialog
import android.content.Intent
import android.content.pm.ActivityInfo
import android.graphics.Bitmap
import android.net.Uri
import android.net.http.SslError
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.os.Message
import android.text.InputType
import android.view.ContextThemeWrapper
import android.view.View
import android.webkit.*
import android.widget.EditText
import android.widget.LinearLayout
import androidx.webkit.*
import java.io.ByteArrayInputStream

/** The first two parts of the version number, as every NetSurfer says it. */
val SHORT_VERSION = BuildConfig.VERSION_NAME.split('.', '-').take(2).joinToString(".")

/** Makes the web views, and answers what the engine asks. */
@SuppressLint("SetJavaScriptEnabled", "RequiresFeature") // privateSupported asks for the feature
class Web(private val a: MainActivity) {
    private val store get() = a.store
    private val full = Regex("Chrome/([\\d.]+)").find(WebSettings.getDefaultUserAgent(a))?.groupValues?.get(1) ?: "140.0.0.0"
    private val major = full.substringBefore('.')
    private val main = Handler(Looper.getMainLooper())

    init { prepare(ServiceWorkerController.getInstance(), if (privateSupported) ProfileStore.getInstance().getOrCreateProfile(Profile.DEFAULT_PROFILE_NAME) else null) }

    /** Like Chrome's own, without the model of the phone, and with the NSBR mark of every NetSurfer. */
    private fun userAgent(desktop: Boolean) =
        "Mozilla/5.0 (${if (desktop) "X11; Linux x86_64" else "Linux; Android 10; K"}) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/$major.0.0.0 ${if (desktop) "" else "Mobile "}Safari/537.36 NSBR/$SHORT_VERSION"

    val privateSupported get() = WebViewFeature.isFeatureSupported(WebViewFeature.MULTI_PROFILE)
    private var privateProfile: String? = null

    /** Removes what private tabs left if NetSurfer was ended before it could. Must run before the first web view. */
    fun removeOldPrivateProfiles() {
        if (!privateSupported) return
        val s = ProfileStore.getInstance()
        for (name in s.allProfileNames) if (name.startsWith("private")) runCatching { s.deleteProfile(name) }
    }

    fun privateCookies(): CookieManager? = privateProfile?.let { ProfileStore.getInstance().getProfile(it)?.cookieManager }

    /** After the last private tab. A profile in use can't be deleted, so it is emptied now and deleted at the next start. */
    fun forgetPrivate() {
        val name = privateProfile ?: return
        privateProfile = null
        store.forgetPrivateSites()
        ProfileStore.getInstance().getProfile(name)?.run {
            cookieManager.removeAllCookies(null)
            webStorage.deleteAllData()
            geolocationPermissions.clearAll()
        }
    }

    fun create(tab: Tab): WebView {
        val dark = a.theme.isDark
        val web = WebView(ContextThemeWrapper(a, if (dark) R.style.WebDark else R.style.WebLight))
        if (tab.private) {
            // Never open a private tab in the normal profile.
            check(privateSupported)
            val name = privateProfile ?: "private${System.currentTimeMillis()}".also { privateProfile = it; ProfileStore.getInstance().getOrCreateProfile(it).run { prepare(serviceWorkerController, this) } }
            WebViewCompat.setProfile(web, name)
        }
        web.settings.run {
            javaScriptEnabled = true
            domStorageEnabled = true
            builtInZoomControls = true
            displayZoomControls = false
            useWideViewPort = true
            loadWithOverviewMode = true
            allowFileAccess = false
            allowContentAccess = false
            mixedContentMode = WebSettings.MIXED_CONTENT_NEVER_ALLOW
            // Without a tap a page can't open windows, so there are no popups.
            setSupportMultipleWindows(true)
            javaScriptCanOpenWindowsAutomatically = false
        }
        apply(web, tab)
        web.webViewClient = Client(tab)
        web.webChromeClient = Chrome(tab)
        web.setFindListener { active, count, _ -> if (tab === a.tab) a.showFindResult(active, count) }
        web.setDownloadListener { url, ua, disposition, mime, size -> a.files.askDownload(tab, url, ua, disposition, mime, size) }
        web.setOnLongClickListener { a.pageMenu(tab, web) }
        return web
    }

    /** The settings that the user can change while the page is open. */
    fun apply(web: WebView, tab: Tab) {
        web.settings.userAgentString = userAgent(tab.desktop)
        web.settings.textZoom = store.textZoom
        if (WebViewFeature.isFeatureSupported(WebViewFeature.ALGORITHMIC_DARKENING)) WebSettingsCompat.setAlgorithmicDarkeningAllowed(web.settings, store.darkPages)
        if (WebViewFeature.isFeatureSupported(WebViewFeature.USER_AGENT_METADATA)) {
            fun brand(name: String, major: String, full: String) = UserAgentMetadata.BrandVersion.Builder().setBrand(name).setMajorVersion(major).setFullVersion(full).build()
            WebSettingsCompat.setUserAgentMetadata(web.settings, UserAgentMetadata.Builder()
                .setBrandVersionList(listOf(brand("Chromium", major, full), brand("NetSurfer Browser", SHORT_VERSION.substringBefore('.'), "$SHORT_VERSION.0.0"), brand("Not)A;Brand", "99", "99.0.0.0")))
                .setFullVersion(full).setPlatform(if (tab.desktop) "Linux" else "Android").setPlatformVersion(if (tab.desktop) "" else Build.VERSION.RELEASE)
                .setArchitecture("").setModel("").setMobile(!tab.desktop).build())
        }
        if (WebViewFeature.isFeatureSupported(WebViewFeature.DOCUMENT_START_SCRIPT)) {
            if (!store.privacyControl) { tab.signal?.remove(); tab.signal = null } else if (tab.signal == null) tab.signal = WebViewCompat.addDocumentStartJavaScript(web, SIGNAL, setOf("*"))
        }
        spare(web, tab, tab.url)
    }

    /** Cookies of other sites, which only a few pages may have. */
    private fun spare(web: WebView, tab: Tab, url: String) = cookies(tab).setAcceptThirdPartyCookies(web, !store.blockCookies || Address.needsCookies(url))

    /** Newer engines send the header of Global Privacy Control with every request. Others only with the addresses that NetSurfer opens itself. */
    private val sendsHeader get() = WebViewFeature.isFeatureSupported(WebViewFeature.CUSTOM_REQUEST_HEADERS)
    private fun control(p: Profile) { if (sendsHeader) { p.clearCustomHeader(GPC); if (store.privacyControl) p.addCustomHeader(CustomHeader(GPC, "1", setOf("*"))) } }
    fun applyControl() { if (privateSupported) for (name in listOfNotNull(Profile.DEFAULT_PROFILE_NAME, privateProfile)) ProfileStore.getInstance().getProfile(name)?.let(::control) }

    private fun prepare(workers: ServiceWorkerController, profile: Profile?) {
        profile?.let(::control)
        workers.setServiceWorkerClient(object : ServiceWorkerClient() {
            override fun shouldInterceptRequest(r: WebResourceRequest): WebResourceResponse? {
                val page = header(r, "Referer") ?: return null
                return if (guards(page, profile != null && profile.name != Profile.DEFAULT_PROFILE_NAME) && stops(r, page)) emptyAnswer else null
            }
        })
    }

    /** Null for links in some engines, whatever the documentation says. */
    private fun headers(r: WebResourceRequest): Map<String, String> = (r.requestHeaders as Map<String, String>?) ?: emptyMap()
    private fun header(r: WebResourceRequest, name: String) = headers(r).entries.firstOrNull { it.key.equals(name, true) }?.value

    // ---- On the way to a page ----

    fun open(web: WebView, tab: Tab, url: String, from: String? = null) {
        spare(web, tab, url)
        val more = HashMap<String, String>()
        if (Address.isWeb(url) && !Address.isInternal(url)) {
            if (store.privacyControl && !sendsHeader) more[GPC] = "1"
            if (from != null) more["Referer"] = from
        }
        web.loadUrl(url, more)
    }

    /** The user wants to go to [url]. The answer is the address to open: without tracking codes, and with encryption. [fallback] is the http address if nobody typed https. */
    fun begin(tab: Tab, url: String, fallback: String? = null): String {
        tab.failure = null
        tab.still = false
        tab.plain = null
        tab.changed.clear()
        val to = direct(url, tab.private)
        val secure = attempt(tab, if (fallback != null) "http" + to.substring(5) else to)
        tab.fallback = if (secure == null) fallback else null
        return secure ?: to
    }

    /** The real address of a link: past the addresses that only count it, and without tracking codes. */
    fun direct(url: String, private: Boolean): String {
        if (!store.cleanLinks || !Address.isWeb(url)) return url
        val to = Links.skip(url)
        return if (store.isException(SiteChoice.UNPROTECTED, Address.host(to), private)) to else Links.clean(to)
    }

    /** The same address with encryption, if it has to be tried first. */
    private fun secured(url: String, private: Boolean): String? {
        if (!store.httpsFirst || !url.startsWith("http://", true)) return null
        val host = Address.host(url)
        if (host.isEmpty() || Address.isNear(host) || store.isException(SiteChoice.PLAIN, host, private)) return null
        return "https://" + url.substring(7).replace(Regex("^([^/?#]*):80(?=[/?#]|$)"), "$1")
    }

    private fun attempt(tab: Tab, url: String): String? {
        val to = secured(url, tab.private) ?: return null
        tab.plain = url
        tab.answered = false
        tab.changed += bare(url)
        return to
    }

    /** Some sites don't even refuse. Called when the engine really asks, because its start can take long. */
    private fun watch(tab: Tab, to: String) {
        val plain = tab.plain ?: return
        if (!tab.answered) main.postDelayed({ if (tab.plain === plain && !tab.answered && tab.failure == null) tab.web?.let { it.stopLoading(); (it.webViewClient as? Client)?.ask(plain, to, true) } }, 10_000)
    }
    private fun bare(url: String) = url.substringBefore('#')

    // ---- Advertisements and trackers ----

    /** Are ads and trackers blocked in this page? */
    fun guards(page: String, private: Boolean) = store.blockTrackers && Address.isWeb(page) && !Address.isInternal(page) && !store.isException(SiteChoice.UNPROTECTED, Address.host(page), private)

    private fun stops(r: WebResourceRequest, from: String): Boolean {
        val url = r.url.toString()
        if (!Address.isWeb(url)) return false
        return when (store.filters?.check(url, from, Filters.kinds(url, r.method ?: "GET", headers(r)))) { Filters.Answer.BLOCK -> true; Filters.Answer.ALLOW -> false; else -> Trackers.blocks(url, from) }
    }

    private fun hiding(tab: Tab): Filters.Hiding? {
        val page = tab.loading
        tab.hiding?.let { if (it.first == page) return it.second }
        return store.filters?.Hiding(page)?.also { tab.hiding = page to it }
    }

    private val work = java.util.concurrent.Executors.newSingleThreadExecutor()
    private fun inBackground(view: WebView, tab: Tab, find: () -> String?) = work.execute { val script = find(); if (script != null) main.post { if (tab.web === view) view.evaluateJavascript(script, null) } }

    /** Hides the places that blocked advertisements leave empty, and those that a site shows itself. */
    private fun hide(view: WebView, tab: Tab) {
        val page = tab.loading
        if (!guards(page, tab.private)) return
        inBackground(view, tab) { hiding(tab)?.always?.let { style("ns-always", it) } }
        for (wait in listOf(0L, 1500L, 5000L)) main.postDelayed({
            if (tab.web === view && tab.loading == page) view.evaluateJavascript(NAMES) { answer ->
                inBackground(view, tab) { runCatching { org.json.JSONArray(answer) }.getOrNull()?.let { a -> hiding(tab)?.names((0 until a.length()).map(a::getString))?.ifEmpty { null }?.let { style("ns-names", it) } } }
            }
        }, wait)
    }

    private fun style(mark: String, rules: List<String>) = "((m,c)=>{const s=document.adoptedStyleSheets,o=s.find(x=>x.cssRules[0]?.selectorText===m)||new CSSStyleSheet();o.replaceSync(m+'{}'+c);if(!s.includes(o))document.adoptedStyleSheets=[...s,o]})" +
        "('$mark',${org.json.JSONObject.quote(rules.joinToString("") { "$it{display:none!important}" })})"

    private fun cookies(tab: Tab) = (if (tab.private) privateCookies() else null) ?: CookieManager.getInstance()

    /** A picture of one transparent point. */
    private val nothing = java.util.Base64.getDecoder().decode("R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7")
    private val emptyAnswer get() = WebResourceResponse("text/plain", "utf-8", 403, "Blocked", emptyMap(), ByteArrayInputStream(ByteArray(0)))

    private inner class Client(val tab: Tab) : WebViewClient() {
        override fun shouldInterceptRequest(view: WebView, r: WebResourceRequest): WebResourceResponse? {
            val url = r.url.toString()
            if (r.url.host == Address.INTERNAL_HOST) return a.pages.respond(r.url, tab.private)
            if (r.isForMainFrame) {
                tab.loading = url
                tab.blockedBefore = tab.blocked.getAndSet(0)
                // Forms and the way back come only here. An answer can't send the engine elsewhere, but a page can.
                if (r.method == "GET" && secured(url, tab.private) != null) {
                    main.post { attempt(tab, url) }
                    return WebResourceResponse("text/html", "utf-8", ByteArrayInputStream("<!doctype html><script>location.replace('https'+location.href.slice(4).replace(/^(:\\/\\/[^/?#]*):80(?=[/?#]|$)/,'$1'))</script>".toByteArray()))
                }
                if (r.url.scheme == "https") main.post { watch(tab, url) }
                return null
            }
            val page = tab.loading
            header(r, "Referer")?.let { answered(tab, it) }
            if (!guards(page, tab.private) || "document" in (hiding(tab)?.pardoned ?: emptySet())) return null
            val from = header(r, "Referer")?.takeIf(Address::isWeb) ?: page
            if (!stops(r, from)) return null
            tab.blocked.incrementAndGet()
            if (tab.counting.compareAndSet(false, true)) main.postDelayed({ tab.counting.set(false); a.changed(tab) }, 400)
            // Without a picture the engine would show the sign of a broken one.
            return if (Filters.kinds(url, r.method ?: "GET", headers(r)) == setOf(Filters.Kind.IMAGE)) WebResourceResponse("image/gif", null, ByteArrayInputStream(nothing)) else emptyAnswer
        }

        override fun shouldOverrideUrlLoading(view: WebView, r: WebResourceRequest): Boolean {
            val url = r.url.toString()
            if (r.isForMainFrame && r.url.host == Address.INTERNAL_HOST && r.url.path == "/go") {
                a.go(r.url.getQueryParameter("q") ?: "", tab)
                return true
            }
            if (r.isForMainFrame && Address.isWeb(url)) {
                if (r.hasGesture() && !r.isRedirect) tab.changed.clear()
                if (r.isRedirect) tab.answered = true
                val from = header(r, "Referer")
                val to = if (r.isRedirect && store.cleanLinks) Links.skip(url) else direct(url, tab.private)
                // Once for each step, because a site may put its codes back.
                val next = if (to != url && tab.changed.add(to)) to else url
                secured(next, tab.private)?.let {
                    // The site sends its visitors back to http.
                    if (bare(next) in tab.changed && tab.plain != null) { tab.plain = next; ask(next, it, true) } else { attempt(tab, next); open(view, tab, it, from) }
                    return true
                }
                if (next !== url) { open(view, tab, next, from); return true }
                spare(view, tab, url)
                // Redirects come here, but not to shouldInterceptRequest.
                tab.loading = url
            }
            if (Address.isWeb(url) || url == "about:blank" || url == "about:srcdoc" || url.startsWith("blob:")) return false
            if (r.isForMainFrame || r.hasGesture()) openApp(tab, url)
            return true
        }

        override fun onPageStarted(view: WebView, url: String, icon: Bitmap?) {
            if (secured(url, tab.private) != null || tab.failure == Failure.PLAIN && url == tab.failedUrl) return
            // The engine also reports the start of its own page for a failed address.
            if (tab.failure != null && url != tab.failedUrl) tab.failure = null
            tab.loading = url
            tab.url = url
            spare(view, tab, url)
            if (tab.failure == null) hide(view, tab)
            a.changed(tab)
        }

        /** The engine reports a start also when nothing answers. Only what comes with the page itself is a sign, and not from the page before. */
        private fun answered(tab: Tab, url: String) { if (!tab.answered && Address.host(url) == Address.host(tab.plain)) tab.answered = true }
        override fun onPageCommitVisible(view: WebView, url: String) { if (tab.failure == null) answered(tab, url) }
        override fun onReceivedHttpError(view: WebView, r: WebResourceRequest, e: WebResourceResponse) { if (r.isForMainFrame) answered(tab, r.url.toString()) }

        override fun doUpdateVisitedHistory(view: WebView, url: String, isReload: Boolean) {
            if (secured(url, tab.private) != null || tab.failure == Failure.PLAIN) return
            tab.url = url
            a.changed(tab)
        }

        override fun onPageFinished(view: WebView, url: String) {
            if (tab.failure == null && Address.isWeb(url) && url == view.url && secured(url, tab.private) == null) {
                tab.fallback = null
                answered(tab, url)
                hide(view, tab)
                if (!tab.private) store.visit(url, view.title ?: "")
            }
            a.changed(tab)
        }

        override fun onReceivedError(view: WebView, r: WebResourceRequest, e: WebResourceError) {
            if (!r.isForMainFrame) return
            val url = r.url.toString()
            val http = tab.fallback
            tab.fallback = null
            if (http != null && e.errorCode in listOf(ERROR_CONNECT, ERROR_TIMEOUT, ERROR_FAILED_SSL_HANDSHAKE, ERROR_IO)) { view.post { if (tab.web === view) view.loadUrl(http) }; return }
            val plain = tab.plain
            if (plain != null && !tab.answered && a.online() && e.errorCode != ERROR_HOST_LOOKUP) return ask(plain, url, false)
            fail(url, when {
                !a.online() -> Failure.OFFLINE
                e.errorCode == ERROR_HOST_LOOKUP -> Failure.HOST
                e.errorCode == ERROR_TIMEOUT -> Failure.TIMEOUT
                e.errorCode == ERROR_CONNECT || e.errorCode == ERROR_IO -> Failure.CONNECT
                e.errorCode == ERROR_FAILED_SSL_HANDSHAKE -> Failure.CERTIFICATE
                else -> Failure.OTHER
            })
        }

        /** There is no way past a bad certificate. Pictures and scripts with one are left out too. */
        override fun onReceivedSslError(view: WebView, handler: SslErrorHandler, e: SslError) {
            handler.cancel()
            fun key(u: String) = u.substringBefore('#').trimEnd('/')
            if (key(e.url) == key(tab.loading)) {
                tab.fallback = null
                val plain = tab.plain
                if (plain != null && !tab.answered) return ask(plain, e.url, false)
                fail(e.url, Failure.CERTIFICATE)
            }
        }

        /** There is no encryption, so the user decides. [still]: the page before is still there. */
        fun ask(plain: String, tried: String, still: Boolean) {
            fail(tried, Failure.PLAIN)
            tab.still = still
            tab.url = plain
            a.changed(tab)
        }

        private fun fail(url: String, why: Failure) {
            tab.failure = why
            tab.failedUrl = url
            tab.url = url
            tab.title = Address.short(url)
            a.changed(tab)
        }

        override fun onRenderProcessGone(view: WebView, d: RenderProcessGoneDetail): Boolean {
            a.drop(tab, view)
            if (tab === a.tab) fail(tab.url, Failure.CRASH)
            return true
        }

        override fun onReceivedHttpAuthRequest(view: WebView, handler: HttpAuthHandler, host: String, realm: String) {
            if (tab !== a.tab) return handler.cancel()
            val user = EditText(a).apply { hint = a.getString(R.string.user); setSingleLine() }
            val word = EditText(a).apply { hint = a.getString(R.string.password); inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_PASSWORD }
            val box = LinearLayout(a).apply { orientation = LinearLayout.VERTICAL; setPadding(a.dp(24), a.dp(8), a.dp(24), 0); addView(user); addView(word) }
            a.dialog().setTitle(a.getString(R.string.login, host)).setView(box)
                .setPositiveButton(R.string.ok) { _, _ -> handler.proceed(user.text.toString(), word.text.toString()) }
                .setNegativeButton(R.string.cancel) { _, _ -> handler.cancel() }
                .setOnCancelListener { handler.cancel() }.show()
        }
    }

    private inner class Chrome(val tab: Tab) : WebChromeClient() {
        override fun onProgressChanged(view: WebView, p: Int) { tab.progress = p; a.changed(tab) }

        override fun onReceivedTitle(view: WebView, title: String?) {
            if (tab.failure != null) return
            tab.title = title ?: ""
            if (!tab.private) view.url?.let { store.title(it, tab.title) }
            a.changed(tab)
        }

        override fun onCreateWindow(view: WebView, isDialog: Boolean, isUserGesture: Boolean, result: Message): Boolean {
            if (!isUserGesture || tab !== a.tab) return false
            val new = Tab(tab.private, "about:blank").apply { opener = tab; desktop = tab.desktop }
            new.web = create(new)
            (result.obj as WebView.WebViewTransport).webView = new.web
            result.sendToTarget()
            a.addTab(new)
            return true
        }

        override fun onCloseWindow(window: WebView) { if (tab.opener != null) a.close(tab) }

        private var custom: CustomViewCallback? = null
        override fun onShowCustomView(view: View, callback: CustomViewCallback) {
            if (tab !== a.tab || custom != null) return callback.onCustomViewHidden()
            custom = callback
            a.showVideo(view) { callback.onCustomViewHidden() }
        }
        override fun onHideCustomView() { custom = null; a.hideVideo() }

        override fun onShowFileChooser(view: WebView, callback: ValueCallback<Array<Uri>>, params: FileChooserParams): Boolean = a.files.choose(callback, params)

        override fun onPermissionRequest(request: PermissionRequest) {
            val camera = PermissionRequest.RESOURCE_VIDEO_CAPTURE in request.resources
            val microphone = PermissionRequest.RESOURCE_AUDIO_CAPTURE in request.resources
            val protected = PermissionRequest.RESOURCE_PROTECTED_MEDIA_ID in request.resources
            if (tab !== a.tab || !(camera || microphone || protected)) return request.deny()
            val text = if (camera && microphone) R.string.ask_both else if (camera) R.string.ask_camera else if (microphone) R.string.ask_microphone else R.string.ask_protected
            a.ask(a.getString(text, request.origin.host ?: request.origin.toString())) { yes ->
                if (!yes) return@ask request.deny()
                val needed = listOfNotNull(android.Manifest.permission.CAMERA.takeIf { camera }, android.Manifest.permission.RECORD_AUDIO.takeIf { microphone })
                val granted = listOfNotNull(PermissionRequest.RESOURCE_VIDEO_CAPTURE.takeIf { camera }, PermissionRequest.RESOURCE_AUDIO_CAPTURE.takeIf { microphone },
                    PermissionRequest.RESOURCE_PROTECTED_MEDIA_ID.takeIf { protected && !camera && !microphone })
                a.permission(needed) { ok -> if (ok) request.grant(granted.toTypedArray()) else request.deny() }
            }
        }

        override fun onGeolocationPermissionsShowPrompt(origin: String, callback: GeolocationPermissions.Callback) {
            if (tab !== a.tab) return callback.invoke(origin, false, false)
            a.ask(a.getString(R.string.ask_location, Uri.parse(origin).host ?: origin)) { yes ->
                if (!yes) return@ask callback.invoke(origin, false, false)
                a.permission(listOf(android.Manifest.permission.ACCESS_COARSE_LOCATION, android.Manifest.permission.ACCESS_FINE_LOCATION), any = true) { callback.invoke(origin, it, false) }
            }
        }
    }

    /** Hands an address that is not for a browser, such as mailto:, to another app, after asking. */
    fun openApp(tab: Tab, url: String) {
        if (tab !== a.tab) return
        val scheme = Uri.parse(url).scheme?.lowercase() ?: return
        if (scheme in setOf("javascript", "data", "file", "content", "about", "blob", "filesystem", "view-source", "chrome")) return
        val intent = try {
            if (scheme == "intent") Intent.parseUri(url, Intent.URI_INTENT_SCHEME) else Intent(Intent.ACTION_VIEW, Uri.parse(url))
        } catch (_: java.net.URISyntaxException) { return }
        if (intent.data?.scheme?.lowercase() in setOf("file", "content", "javascript")) return
        val instead = intent.getStringExtra("browser_fallback_url")?.takeIf(Address::isWeb)
        // A page may name an app, but not a hidden part of it, and gives no rights to files.
        val clean = Intent(intent.action ?: Intent.ACTION_VIEW, intent.data).addCategory(Intent.CATEGORY_BROWSABLE).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK).setPackage(intent.`package`)
        a.ask(a.getString(R.string.ask_app) + "\n\n" + (intent.`package` ?: "$scheme:"), R.string.open, R.string.cancel) { yes ->
            if (yes) try { a.startActivity(clean) } catch (_: Exception) { if (instead != null) a.load(tab, instead) else a.toast(R.string.no_app) }
            else if (instead != null) a.load(tab, instead)
        }
    }

    private companion object {
        const val GPC = "Sec-GPC"
        const val SIGNAL = "Object.defineProperty(Navigator.prototype,'globalPrivacyControl',{get:()=>true,configurable:true,enumerable:true})"
        /** The classes and ids that a page uses. Most rules of the lists are only about a name. */
        const val NAMES = "(()=>{const n=new Set();for(const e of document.querySelectorAll('[class],[id]')){for(const c of e.classList)n.add('.'+c);if(e.id)n.add('#'+e.id);if(n.size>20000)break}return [...n]})()"
    }
}
