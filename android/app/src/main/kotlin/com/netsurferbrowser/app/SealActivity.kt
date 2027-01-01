package com.netsurferbrowser.app

import android.annotation.SuppressLint
import android.app.Activity
import android.app.AlertDialog
import android.content.ActivityNotFoundException
import android.content.ClipData
import android.content.ClipDescription
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.content.res.Configuration
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.os.PersistableBundle
import android.os.SystemClock
import android.util.Base64
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.view.WindowInsets
import android.view.WindowInsetsController
import android.view.WindowManager
import android.view.inputmethod.EditorInfo
import android.webkit.CookieManager
import android.webkit.RenderProcessGoneDetail
import android.webkit.ValueCallback
import android.webkit.WebChromeClient
import android.webkit.WebResourceRequest
import android.webkit.WebResourceResponse
import android.webkit.WebSettings
import android.webkit.WebView
import android.webkit.WebViewClient
import android.widget.ImageButton
import android.widget.LinearLayout
import android.widget.TextView
import android.widget.Toast
import androidx.webkit.JavaScriptReplyProxy
import androidx.webkit.WebViewCompat
import androidx.webkit.WebViewFeature
import org.json.JSONObject
import org.json.JSONTokener
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.net.HttpURLConnection
import java.net.URL
import java.net.UnknownHostException
import java.util.concurrent.Executors

/**
 * A place for CipherSeal. CipherSeal itself is not in this repository: the build takes its finished files from the folder in
 * NETSURFER_SEAL, and without them nothing of this shows.
 *
 * It runs in a process of its own (":seal" in the manifest) with a web data folder of its own, so the pages of the browser share
 * neither memory nor storage with it. Its page has no way to the network and may ask only the few things in [answer].
 */
class SealActivity : Activity() {
    private lateinit var root: LinearLayout
    private var web: WebView? = null
    private var page: JavaScriptReplyProxy? = null
    private var given = ""
    private var choosing: ValueCallback<Array<Uri>>? = null
    private var saving: Pair<ByteArray, (Boolean) -> Unit>? = null
    private val work = Executors.newSingleThreadExecutor()
    private val main = Handler(Looper.getMainLooper())
    private val leaveForGood = Runnable { finishAndRemoveTask() }
    private var leftAt = 0L
    private var dark = false

    @SuppressLint("SetJavaScriptEnabled", "RequiresFeature")
    override fun onCreate(saved: Bundle?) {
        super.onCreate(saved)
        // No screenshots, and no picture in the list of recent apps.
        window.addFlags(WindowManager.LayoutParams.FLAG_SECURE)
        // Before Android 9 two processes can't have web data of their own.
        if (!BuildConfig.SEAL || Build.VERSION.SDK_INT < 28) return refuse(R.string.seal_android)
        // The browser writes the settings in its own process, so an older copy in memory is not good enough.
        @Suppress("DEPRECATION") val theme = getSharedPreferences("settings", Context.MODE_MULTI_PROCESS).getString("theme", null) ?: Theme.AUTOMATIC
        val look = Theme.find(theme, resources.configuration.uiMode and Configuration.UI_MODE_NIGHT_MASK == Configuration.UI_MODE_NIGHT_YES)
        dark = look.isDark
        build()
        val engine = WebViewCompat.getCurrentWebViewPackage(this)?.versionName?.substringBefore('.')?.toIntOrNull() ?: 0
        if (engine < OLDEST_ENGINE || !WebViewFeature.isFeatureSupported(WebViewFeature.WEB_MESSAGE_LISTENER)) return refuse(R.string.seal_engine)
        given = textOf(intent)
        if (Build.VERSION.SDK_INT >= 33) onBackInvokedDispatcher.registerOnBackInvokedCallback(0) { back() }

        CookieManager.getInstance().setAcceptCookie(false)
        val w = SecretWebView(this)
        web = w
        w.settings.run {
            javaScriptEnabled = true
            domStorageEnabled = true
            allowFileAccess = false
            allowContentAccess = false
            mixedContentMode = WebSettings.MIXED_CONTENT_NEVER_ALLOW
            setGeolocationEnabled(false)
            setSupportZoom(false)
            safeBrowsingEnabled = false // it would ask about a page that is inside the app
        }
        w.setBackgroundColor(solid(if (dark) 0x1C2433 else 0xFFFFFF))
        w.overScrollMode = View.OVER_SCROLL_NEVER
        // Password managers are not offered the master password, and no other app may draw over the buttons.
        w.importantForAutofill = View.IMPORTANT_FOR_AUTOFILL_NO_EXCLUDE_DESCENDANTS
        w.filterTouchesWhenObscured = true
        w.webViewClient = object : WebViewClient() {
            override fun shouldInterceptRequest(view: WebView, r: WebResourceRequest) = file(r.url)
            override fun shouldOverrideUrlLoading(view: WebView, r: WebResourceRequest) = true
            override fun onRenderProcessGone(view: WebView, detail: RenderProcessGoneDetail): Boolean { finishAndRemoveTask(); return true }
        }
        w.webChromeClient = object : WebChromeClient() {
            override fun onShowFileChooser(view: WebView, callback: ValueCallback<Array<Uri>>, params: FileChooserParams): Boolean {
                choosing?.onReceiveValue(null)
                choosing = callback
                if (!start(Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE).setType("*/*"), PICK)) { choosing = null; callback.onReceiveValue(null) }
                return true
            }
        }
        WebViewCompat.addWebMessageListener(w, "nssealPort", setOf(ORIGIN)) { _, message, _, mainFrame, reply ->
            if (mainFrame) message.data?.let { answer(JSONObject(it), reply) }
        }
        root.addView(w, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
        w.loadUrl("$ORIGIN/index.html")
    }

    private fun refuse(text: Int) {
        AlertDialog.Builder(this).setMessage(text).setPositiveButton(R.string.ok) { _, _ -> finish() }.setOnCancelListener { finish() }.show()
    }

    /** The keyboard is asked not to learn from what is typed here. */
    private class SecretWebView(c: Context) : WebView(c) {
        override fun onCreateInputConnection(out: EditorInfo) = super.onCreateInputConnection(out).also { out.imeOptions = out.imeOptions or EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING }
    }

    private fun build() {
        fun dp(n: Int) = (n * resources.displayMetrics.density + 0.5f).toInt()
        val back = solid(if (dark) 0x10151F else 0xDFE6F2)
        val ink = solid(if (dark) 0xE6EBF5 else 0x16213A)
        root = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setBackgroundColor(back)
            addView(LinearLayout(this@SealActivity).apply {
                gravity = Gravity.CENTER_VERTICAL
                addView(ImageButton(this@SealActivity).apply {
                    setImageResource(R.drawable.ic_back); setColorFilter(ink); background = null; contentDescription = getString(R.string.back)
                    setOnClickListener { leave() }
                }, dp(50), dp(52))
                addView(TextView(this@SealActivity).apply { text = getString(R.string.seal); textSize = 19f; typeface = android.graphics.Typeface.DEFAULT_BOLD; setTextColor(ink) })
            }, MATCH_PARENT, WRAP_CONTENT)
        }
        if (Build.VERSION.SDK_INT >= 30) {
            window.setDecorFitsSystemWindows(false)
            root.setOnApplyWindowInsetsListener { v, insets ->
                val i = insets.getInsets(WindowInsets.Type.systemBars() or WindowInsets.Type.displayCutout() or WindowInsets.Type.ime())
                v.setPadding(i.left, i.top, i.right, i.bottom)
                WindowInsets.CONSUMED
            }
        } else root.fitsSystemWindows = true
        setContentView(root)
        bars(back)
    }

    override fun onAttachedToWindow() { super.onAttachedToWindow(); if (::root.isInitialized) bars(null) }

    @Suppress("DEPRECATION")
    private fun bars(color: Int?) {
        if (color != null) { window.statusBarColor = color; window.navigationBarColor = color }
        if (Build.VERSION.SDK_INT >= 30) {
            window.isNavigationBarContrastEnforced = false
            val both = WindowInsetsController.APPEARANCE_LIGHT_STATUS_BARS or WindowInsetsController.APPEARANCE_LIGHT_NAVIGATION_BARS
            window.insetsController?.setSystemBarsAppearance(if (dark) 0 else both, both)
        } else window.decorView.systemUiVisibility = if (dark) 0 else View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR or View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR
    }

    // ---- Coming and going ----

    private fun textOf(i: Intent?): String =
        if (i == null || i.flags and Intent.FLAG_ACTIVITY_LAUNCHED_FROM_HISTORY != 0) "" else (i.getCharSequenceExtra(Intent.EXTRA_PROCESS_TEXT) ?: "").toString()

    override fun onNewIntent(i: Intent) {
        super.onNewIntent(i)
        val text = textOf(i).ifEmpty { return }
        // Before the page has asked for its start, it gets the text with that.
        if (page == null) given = text else tell("text", text)
    }

    private fun tell(event: String, data: String = "") = page?.postMessage(JSONObject().put("event", event).put("data", data).toString())

    private fun back() { if (page == null) leave() else tell("back") }
    /** Back to the web page. CipherSeal stays open behind it, for ten minutes at most. */
    private fun leave() { moveTaskToBack(true) }

    @SuppressLint("GestureBackNavigation")
    @Deprecated("Used before Android 13")
    override fun onBackPressed() = back()

    override fun onStart() {
        super.onStart()
        main.removeCallbacks(leaveForGood)
        // A sleeping phone also stops its timers.
        if (leftAt != 0L && SystemClock.elapsedRealtime() - leftAt >= AWAY && choosing == null && saving == null) { page = null; web?.reload() }
        leftAt = 0
        web?.onResume()
    }

    override fun onStop() {
        super.onStop()
        web?.onPause()
        leftAt = SystemClock.elapsedRealtime()
        if (!isChangingConfigurations) main.postDelayed(leaveForGood, AWAY)
    }

    override fun onDestroy() {
        main.removeCallbacks(leaveForGood)
        web?.let { root.removeView(it); it.destroy() }
        work.shutdown()
        super.onDestroy()
        // Nothing of the keys stays in memory. This process does nothing else.
        if (isFinishing) android.os.Process.killProcess(android.os.Process.myPid())
    }

    // ---- What the page may ask ----

    private fun answer(q: JSONObject, reply: JavaScriptReplyProxy) {
        page = reply
        val id = q.getInt("id")
        val args = q.optJSONObject("args") ?: JSONObject()
        fun send(a: JSONObject) { val text = a.put("id", id).toString(); runOnUiThread { if (!isDestroyed) reply.postMessage(text) } }
        fun ok(value: Any) = send(JSONObject().put("ok", true).put("result", value))
        fun failed() = send(JSONObject().put("ok", false).put("code", "internal"))
        when (q.getString("method")) {
            "start" -> { ok(JSONObject().put("phone", true).put("dark", dark).put("language", resources.configuration.locales[0].language).put("text", given)); given = "" }
            "leave" -> { leave(); ok(true) }
            "copy" -> { copy(args.getString("text")); ok(true) }
            "notices" -> ok(assets.open("seal/NOTICES.txt").use { String(it.readBytes()) })
            "saveFile" -> save(args, ::ok)
            "wkd" -> work.execute { runCatching { KeyDirectory.ask(args.getString("url")) }.fold({ (status, data) -> ok(JSONObject().put("status", status).put("data", Base64.encodeToString(data, Base64.NO_WRAP))) }, { failed() }) }
            else -> failed()
        }
    }

    private fun copy(text: String) {
        val clip = ClipData.newPlainText("", text)
        // Android then doesn't show the text when it says that something was copied.
        clip.description.extras = PersistableBundle().apply { putBoolean(if (Build.VERSION.SDK_INT >= 33) ClipDescription.EXTRA_IS_SENSITIVE else "android.content.extra.IS_SENSITIVE", true) }
        getSystemService(ClipboardManager::class.java).setPrimaryClip(clip)
    }

    /** The user chooses where a file goes. It may be a private key, protected by its passphrase. */
    private fun save(args: JSONObject, done: (Boolean) -> Unit) {
        saving?.second?.invoke(false)
        saving = Base64.decode(args.getString("data"), Base64.DEFAULT) to done
        if (!start(Intent(Intent.ACTION_CREATE_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE).setType("application/octet-stream").putExtra(Intent.EXTRA_TITLE, args.getString("name").take(120)), SAVE)) { saving = null; done(false) }
    }

    private fun start(i: Intent, code: Int): Boolean =
        try { startActivityForResult(i, code); true } catch (_: ActivityNotFoundException) { Toast.makeText(this, R.string.no_app, Toast.LENGTH_LONG).show(); false }

    @Deprecated("The replacement needs a larger library")
    override fun onActivityResult(code: Int, result: Int, data: Intent?) {
        // Another app may answer with a file: address inside NetSurfer's own folder.
        val uri = data?.data?.takeIf { result == RESULT_OK && it.scheme == "content" && it.authority?.startsWith(packageName) != true }
        when (code) {
            PICK -> { choosing?.onReceiveValue(uri?.let { arrayOf(it) }); choosing = null }
            SAVE -> {
                val (bytes, done) = saving ?: return
                saving = null
                if (uri == null) done(false) else work.execute { done(runCatching { contentResolver.openOutputStream(uri, "wt")!!.use { it.write(bytes) } }.isSuccess) }
            }
        }
    }

    /** The files of CipherSeal. Everything else is refused, so that nothing of the page goes to the network. */
    private fun file(url: Uri): WebResourceResponse {
        val name = url.path.orEmpty().removePrefix("/")
        val type = TYPES[name.substringAfterLast('.')]
        val data = if ("${url.scheme}://${url.host}" == ORIGIN && type != null && ".." !in name) runCatching { assets.open("seal/$name") }.getOrNull() else null
        return if (data == null) WebResourceResponse("text/plain", "utf-8", 404, "Not Found", emptyMap(), ByteArrayInputStream(ByteArray(0)))
        else WebResourceResponse(type, "utf-8", 200, "OK", mapOf("Content-Security-Policy" to CSP, "Cache-Control" to "no-store", "X-Content-Type-Options" to "nosniff"), data)
    }

    companion object {
        /** Not a real address. Only this process answers it, and only its pages get the message channel. */
        private const val ORIGIN = "https://cipherseal.internal"
        private const val CSP = "default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; base-uri 'none'; form-action 'none'; frame-ancestors 'none'"
        private val TYPES = mapOf("html" to "text/html", "js" to "text/javascript", "css" to "text/css", "webp" to "image/webp", "png" to "image/png", "svg" to "image/svg+xml")
        /** CipherSeal needs at least this Chromium. It is from 2022, and updates itself through Google Play. */
        private const val OLDEST_ENGINE = 105
        private const val AWAY = 10 * 60 * 1000L
        private const val PICK = 1
        private const val SAVE = 2
        private const val PROCESS = ":seal"

        /** Whether this NetSurfer has CipherSeal and the phone can run it. */
        val available get() = BuildConfig.SEAL && Build.VERSION.SDK_INT >= 28

        /** Must run before anything else in each process. True in the process of CipherSeal. */
        fun isOwnProcess(): Boolean {
            if (Build.VERSION.SDK_INT < 28 || !android.app.Application.getProcessName().endsWith(PROCESS)) return false
            WebView.setDataDirectorySuffix("seal")
            return true
        }

        /** Android carries about a megabyte between processes, for all apps together. */
        const val LONGEST = 200_000

        /** What is selected in a page, or else its first OpenPGP block. A page can lie here, so it is only ever text for a text box. */
        const val PAGE_TEXT = "(()=>{const a=document.activeElement,s=a&&/^(TEXTAREA|INPUT)$/.test(a.tagName)&&a.type!=='password'&&a.selectionStart!==a.selectionEnd?a.value.slice(a.selectionStart,a.selectionEnd):String(getSelection());" +
            "return s.trim()?s:(/-----BEGIN PGP (SIGNED MESSAGE|MESSAGE|PUBLIC KEY BLOCK)-----[^]*?-----END PGP (MESSAGE|SIGNATURE|PUBLIC KEY BLOCK)-----/.exec(document.body?.innerText??'')??[''])[0]})()"

        /** The text in the answer of evaluateJavascript. */
        fun textFrom(answer: String?): String = runCatching { JSONTokener(answer ?: "").nextValue() as? String }.getOrNull().orEmpty()

        fun open(from: Activity, text: String) = from.startActivity(Intent(from, SealActivity::class.java).putExtra(Intent.EXTRA_PROCESS_TEXT, text))
    }
}

/** Looks for the public key of an email address at the address's own domain. */
object KeyDirectory {
    private const val LIMIT = 1024 * 1024

    /** Only the addresses of a Web Key Directory. */
    fun allowed(url: URL) = url.protocol == "https" && (url.port == -1 || url.port == 443) && url.userInfo == null && url.path.startsWith("/.well-known/openpgpkey/")

    fun ask(address: String): Pair<Int, ByteArray> {
        val url = URL(address)
        require(allowed(url))
        val c = url.openConnection() as HttpURLConnection
        try {
            c.connectTimeout = 8000
            c.readTimeout = 8000
            c.instanceFollowRedirects = false
            c.useCaches = false
            c.setRequestProperty("User-Agent", "NSBR/$SHORT_VERSION")
            val status = try { c.responseCode } catch (e: UnknownHostException) {
                // Most domains have no openpgpkey subdomain. That counts as "not here", so the domain itself is asked next.
                if (url.host.startsWith("openpgpkey.")) return 404 to ByteArray(0) else throw e
            }
            if (status != 200) return status to ByteArray(0)
            val out = ByteArrayOutputStream()
            val part = ByteArray(16384)
            c.inputStream.use { s -> while (true) { val n = s.read(part); if (n < 0) break; out.write(part, 0, n); check(out.size() <= LIMIT) } }
            return status to out.toByteArray()
        } finally { c.disconnect() }
    }
}
