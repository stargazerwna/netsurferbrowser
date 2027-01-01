package com.netsurferbrowser.app

import android.annotation.SuppressLint
import android.app.Activity
import android.app.AlertDialog
import android.app.SearchManager
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Intent
import android.content.pm.PackageManager
import android.content.res.Configuration
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.os.Build
import android.os.Bundle
import android.text.Editable
import android.text.InputType
import android.text.TextWatcher
import android.view.Gravity
import android.view.KeyEvent
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.view.WindowInsets
import android.view.WindowInsetsController
import android.view.WindowManager
import android.view.inputmethod.EditorInfo
import android.view.inputmethod.InputMethodManager
import android.webkit.WebView
import android.widget.*

/** The browser window. */
class MainActivity : Activity() {
    val store get() = (application as App).store
    lateinit var web: Web private set
    lateinit var pages: StartPage private set
    val files = Files(this)
    private lateinit var panels: Panels
    val updates = Updates(this)

    val tabs = mutableListOf<Tab>()
    private val closed = ArrayDeque<SavedTab>()
    lateinit var tab: Tab private set
    var theme: Theme = Theme.all[0]
        private set
    val canReopen get() = closed.isNotEmpty()

    private lateinit var root: FrameLayout
    private lateinit var column: LinearLayout
    private lateinit var caption: TextView
    private lateinit var addressRow: LinearLayout
    private lateinit var siteButton: ImageButton
    private lateinit var address: EditText
    private lateinit var shield: FrameLayout
    private lateinit var shieldButton: ImageButton
    private lateinit var shieldCount: TextView
    private lateinit var starButton: ImageButton
    private lateinit var reloadButton: ImageButton
    private lateinit var progress: ProgressBar
    private lateinit var content: FrameLayout
    private lateinit var pageHolder: FrameLayout
    private lateinit var suggestions: ListView
    private lateinit var failureView: LinearLayout
    private lateinit var findRow: LinearLayout
    private lateinit var findBox: EditText
    private lateinit var findCount: TextView
    private lateinit var buttonRow: LinearLayout
    private lateinit var backButton: ImageButton
    private lateinit var forwardButton: ImageButton
    private lateinit var tabsButton: TextView
    private var video: View? = null
    private var videoClosed: (() -> Unit)? = null
    var theater = false
        private set

    // ---- Life ----

    override fun onCreate(saved: Bundle?) {
        super.onCreate(saved)
        web = Web(this)
        web.removeOldPrivateProfiles()
        pages = StartPage(applicationContext, store).also { it.texts = this }
        panels = Panels(this)
        theme = Theme.find(store.theme, systemDark())
        build()
        if (Build.VERSION.SDK_INT >= 33) onBackInvokedDispatcher.registerOnBackInvokedCallback(0) { back() }

        val (old, current) = if (store.restoreTabs) store.loadSession() else emptyList<SavedTab>() to 0
        old.filter { Address.isWeb(it.url) }.forEach { tabs += Tab(false, it.url, it.title) }
        if (tabs.isEmpty()) tabs += Tab(false, Address.START)
        show(tabs[current.coerceIn(tabs.indices)])
        // After a change of language the same intent comes again.
        if (saved == null) handle(intent)
    }

    override fun onNewIntent(i: Intent) { super.onNewIntent(i); handle(i) }

    private fun handle(i: Intent) {
        if (i.flags and Intent.FLAG_ACTIVITY_LAUNCHED_FROM_HISTORY != 0) return
        val text = when (i.action) {
            Intent.ACTION_VIEW -> i.dataString?.takeIf(Address::isWeb)
            Intent.ACTION_WEB_SEARCH -> i.getStringExtra(SearchManager.QUERY)?.let { if (Address.isWeb(it)) it else "?$it" }
            Intent.ACTION_SEND -> i.getStringExtra(Intent.EXTRA_TEXT)?.let { Regex("https?://\\S+").find(it)?.value ?: "?$it" }
            "$packageName.NEW_TAB" -> { panels.close(); newTab(false); return }
            "$packageName.NEW_PRIVATE" -> { panels.close(); newTab(true); return }
            else -> null
        } ?: return
        panels.close()
        val t = Address.resolve(text)
        val url = t.url?.takeIf(Address::isWeb) ?: store.engine.query(t.search ?: text)
        if (!tab.private && Address.isInternal(tab.url)) load(tab, url) else addTab(Tab(false, url))
    }

    /** Before this, Android 14 forgets the colour of its own icons. */
    override fun onAttachedToWindow() { super.onAttachedToWindow(); bars(look); root.post { bars(look) } }

    override fun onResume() { super.onResume(); resumed = true; updates.automatic() }
    private var resumed = false
    /** Nothing is going on that a question would disturb. */
    val idle get() = resumed && video == null && !theater && !address.hasFocus()

    override fun onPause() {
        super.onPause()
        resumed = false
        store.flush()
        saveSession()
        android.webkit.CookieManager.getInstance().flush()
    }

    override fun onDestroy() {
        for (t in tabs) t.web?.destroy()
        if (tabs.any { it.private }) web.forgetPrivate()
        super.onDestroy()
    }

    override fun onTrimMemory(level: Int) {
        super.onTrimMemory(level)
        if (level != TRIM_MEMORY_UI_HIDDEN) tabs.filter { it !== tab }.forEach(::sleep)
    }

    override fun onConfigurationChanged(c: Configuration) {
        super.onConfigurationChanged(c)
        if (store.theme == Theme.AUTOMATIC) applyTheme()
    }

    fun saveSession() {
        val normal = tabs.filter { !it.private && Address.isWeb(it.url) && !Address.isInternal(it.url) }
        store.saveSession(normal.map { SavedTab(it.url, it.title) }, normal.indexOf(tab).coerceAtLeast(0))
    }

    // ---- Tabs ----

    fun show(t: Tab) {
        val old = if (::tab.isInitialized) tab else null
        if (old != null && old !== t) { stopFind(); hideVideo(); picture(old); old.web?.onPause() }
        tab = t
        t.lastUsed = System.nanoTime()
        val w = t.web ?: web.create(t).also { w ->
            t.web = w
            val state = t.state
            t.state = null
            if (state == null || w.restoreState(state) == null) { t.url = web.begin(t, t.url); t.loading = t.url; web.open(w, t, t.url) }
        }
        if (w.parent !== pageHolder) { pageHolder.removeAllViews(); pageHolder.addView(w, MATCH_PARENT, MATCH_PARENT) }
        w.onResume()
        // A few live pages are enough for a phone. The others keep their place and their list of pages.
        tabs.filter { it.web != null }.sortedByDescending { it.lastUsed }.drop(MAX_LIVE).forEach(::sleep)
        endEdit()
        if (old == null || old.private != t.private) paint()
        // Private tabs stay out of screenshots and of the list of recent apps.
        if (t.private) window.addFlags(WindowManager.LayoutParams.FLAG_SECURE) else window.clearFlags(WindowManager.LayoutParams.FLAG_SECURE)
        update()
    }

    private fun sleep(t: Tab) {
        val w = t.web ?: return
        if (t === tab) return
        t.state = Bundle().takeIf { w.saveState(it) != null }
        drop(t, w)
    }

    /** Takes the view from a tab, for good. */
    fun drop(t: Tab, w: WebView) {
        if (w.parent === pageHolder) pageHolder.removeView(w)
        if (t.web === w) t.web = null
        w.destroy()
    }

    fun addTab(t: Tab, background: Boolean = false) {
        if (t.private && !web.privateSupported) return toast(R.string.private_unavailable)
        val at = tabs.indexOf(t.opener ?: tab)
        tabs.add(if (at >= 0) at + 1 else tabs.size, t)
        if (background) update() else show(t)
        saveSession()
    }

    /** One of NetSurfer's own pages on the web. */
    fun openPage(url: String) { panels.close(); addTab(Tab(false, url)) }

    fun newTab(private: Boolean) = addTab(Tab(private, Address.START))

    fun close(t: Tab) {
        val at = tabs.indexOf(t)
        if (at < 0) return
        tabs.removeAt(at)
        if (!t.private && !Address.isInternal(t.url) && Address.isWeb(t.url)) { closed.addFirst(SavedTab(t.url, t.title)); while (closed.size > 20) closed.removeLast() }
        val next = t.opener?.takeIf { it in tabs } ?: tabs.getOrNull(at)?.takeIf { it.private == t.private } ?: tabs.getOrNull(at - 1) ?: tabs.firstOrNull() ?: Tab(false, Address.START).also { tabs += it }
        val wasCurrent = t === tab
        if (wasCurrent) show(next)
        tabs.forEach { if (it.opener === t) it.opener = null }
        t.web?.let { if (t.private) it.clearCache(true); drop(t, it) }
        if (t.private && tabs.none { it.private }) web.forgetPrivate()
        update()
        saveSession()
    }

    fun closeAll(private: Boolean) = tabs.filter { it.private == private }.sortedBy { it === tab }.forEach(::close) // the current one last, so that no other page wakes up

    fun reopen() { closed.removeFirstOrNull()?.let { addTab(Tab(false, it.url, it.title)) } }

    fun forgetClosed() = closed.clear()

    fun picture(t: Tab) {
        val w = t.web ?: return
        if (w.width == 0 || w.height == 0 || t.failure != null) { t.picture = null; return }
        val scale = 0.4f
        val b = Bitmap.createBitmap((w.width * scale).toInt().coerceAtLeast(1), (minOf(w.height, w.width * 5 / 4) * scale).toInt().coerceAtLeast(1), Bitmap.Config.RGB_565)
        val c = Canvas(b)
        c.drawColor(Color.WHITE)
        c.scale(scale, scale)
        c.translate(-w.scrollX.toFloat(), -w.scrollY.toFloat())
        t.picture = if (runCatching { w.draw(c) }.isSuccess) b else null
    }

    // ---- Going places ----

    /** What the user typed or chose. */
    fun go(text: String, t: Tab = tab) {
        val target = Address.resolve(text)
        val url = target.url ?: store.engine.query(target.search ?: "")
        if (!Address.isWeb(url)) return web.openApp(t, url)
        load(t, url, if (target.canFallBack) url.replaceFirst("https://", "http://") else null)
    }

    fun load(t: Tab, url: String, fallback: String? = null) {
        // show() begins by itself, so a sleeping page only gets its address here.
        if (t === tab && t.web == null) { t.failure = null; t.url = fallback ?: url; t.state = null; show(t) } else {
            t.url = web.begin(t, url, fallback)
            t.loading = t.url
            t.web?.let { web.open(it, t, t.url) }
        }
        changed(t)
        if (t === tab) t.web?.requestFocus()
    }

    fun reload() {
        val t = tab
        val failed = t.failure != null
        if (failed || t.web == null) load(t, if (t.failure == Failure.PLAIN) t.plain ?: t.url else if (failed && t.failedUrl.isNotEmpty() && t.failure != Failure.CRASH) t.failedUrl else t.url) else t.web?.reload()
    }

    fun back() {
        when {
            video != null -> hideVideo()
            panels.back() -> {}
            address.hasFocus() -> endEdit()
            findRow.visibility == View.VISIBLE -> stopFind()
            theater -> theater(false)
            // The question came before the page changed, so the page before only has to show again.
            tab.failure == Failure.PLAIN && tab.still && Address.isWeb(tab.web?.url) -> {
                tab.failure = null; tab.plain = null; tab.url = tab.web!!.url!!; tab.loading = tab.url; tab.title = tab.web!!.title ?: ""
                tab.progress = 100; tab.blocked.set(tab.blockedBefore); update()
            }
            tab.web?.canGoBack() == true -> { tab.failure = null; tab.web?.goBack(); update() }
            tab.opener != null -> close(tab)
            else -> moveTaskToBack(true)
        }
    }

    @SuppressLint("GestureBackNavigation") // later versions use the callback of onCreate
    @Deprecated("Used before Android 13")
    override fun onBackPressed() = back()

    fun forward() { tab.failure = null; tab.web?.goForward(); update() }

    override fun onKeyDown(code: Int, e: KeyEvent): Boolean {
        if (e.isCtrlPressed) when (code) {
            KeyEvent.KEYCODE_T -> { newTab(false); return true }
            KeyEvent.KEYCODE_N -> if (e.isShiftPressed) { newTab(true); return true }
            KeyEvent.KEYCODE_W -> { close(tab); return true }
            KeyEvent.KEYCODE_L -> { address.requestFocus(); return true }
            KeyEvent.KEYCODE_R -> { reload(); return true }
            KeyEvent.KEYCODE_F -> { startFind(); return true }
        }
        return super.onKeyDown(code, e)
    }

    fun online(): Boolean = getSystemService(ConnectivityManager::class.java).run { getNetworkCapabilities(activeNetwork)?.hasCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET) == true }

    // ---- The window ----

    private val look get() = if (::tab.isInitialized && tab.private) Theme.private else theme

    @SuppressLint("ClickableViewAccessibility")
    private fun build() {
        if (Build.VERSION.SDK_INT >= 30) window.setDecorFitsSystemWindows(false)
        root = FrameLayout(this)
        // It takes the focus when a page goes away. Otherwise Android would give it to the Location box and open the keyboard.
        column = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; isFocusableInTouchMode = true; descendantFocusability = android.view.ViewGroup.FOCUS_BEFORE_DESCENDANTS; defaultFocusHighlightEnabled = false }
        caption = TextView(this).apply { setSingleLine(); setPadding(dp(8), dp(3), dp(8), dp(3)); setTextColor(Color.WHITE); textSize = 13f; typeface = Typeface.DEFAULT_BOLD
            background = GradientDrawable(GradientDrawable.Orientation.LEFT_RIGHT, intArrayOf(0xFF0A246A.toInt(), 0xFFA6CAF0.toInt())) }

        siteButton = button(R.drawable.ic_info, R.string.webinfo) { panels.webInfo() }
        shieldButton = button(R.drawable.ic_shield, R.string.protection) { panels.guard() }
        shieldCount = TextView(this).apply { textSize = 10f; typeface = Typeface.DEFAULT_BOLD; gravity = Gravity.CENTER; setPadding(dp(3), 0, dp(3), 0); importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO }
        shield = FrameLayout(this).apply { addView(shieldButton, MATCH_PARENT, MATCH_PARENT); addView(shieldCount, FrameLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT, Gravity.BOTTOM or Gravity.END).apply { setMargins(0, 0, dp(3), dp(4)) }) }
        starButton = button(R.drawable.ic_star, R.string.bookmark_add) { panels.star() }
        reloadButton = button(R.drawable.ic_reload, R.string.reload) { if (address.hasFocus()) address.setText("") else if (tab.progress < 100 && tab.failure == null) tab.web?.stopLoading() else reload() }
        address = EditText(this).apply {
            setSingleLine(); background = null; textSize = 16f; setPadding(0, 0, 0, 0)
            hint = getString(R.string.address_hint); contentDescription = hint
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_URI
            setSelectAllOnFocus(true)
            setOnFocusChangeListener { _, on -> if (on) beginEdit() else endEdit() }
            setOnEditorActionListener { _, id, e ->
                if (id == EditorInfo.IME_ACTION_GO || e?.action == KeyEvent.ACTION_DOWN && e.keyCode == KeyEvent.KEYCODE_ENTER) { val s = text.toString(); endEdit(); if (s.isNotBlank()) go(s); true } else false
            }
            addTextChangedListener(object : TextWatcher {
                override fun afterTextChanged(s: Editable) { if (hasFocus()) suggest(s.toString()) }
                override fun beforeTextChanged(s: CharSequence, a: Int, b: Int, c: Int) {}
                override fun onTextChanged(s: CharSequence, a: Int, b: Int, c: Int) {}
            })
        }
        addressRow = LinearLayout(this).apply {
            gravity = Gravity.CENTER_VERTICAL
            addView(siteButton, dp(44), dp(44)); addView(address, LinearLayout.LayoutParams(0, dp(44), 1f)); addView(shield, dp(42), dp(44)); addView(starButton, dp(42), dp(44)); addView(reloadButton, dp(42), dp(44))
        }
        progress = ProgressBar(this, null, android.R.attr.progressBarStyleHorizontal).apply { max = 100 }

        pageHolder = FrameLayout(this)
        suggestions = ListView(this).apply { visibility = View.GONE; divider = null }
        failureView = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; gravity = Gravity.CENTER; visibility = View.GONE; isClickable = true; setPadding(dp(28), dp(16), dp(28), dp(16)) }
        content = FrameLayout(this).apply {
            addView(pageHolder, MATCH_PARENT, MATCH_PARENT); addView(failureView, MATCH_PARENT, MATCH_PARENT); addView(suggestions, MATCH_PARENT, MATCH_PARENT)
            addView(progress, FrameLayout.LayoutParams(MATCH_PARENT, dp(3), Gravity.TOP))
        }

        findBox = EditText(this).apply {
            setSingleLine(); background = null; hint = getString(R.string.find); textSize = 16f; imeOptions = EditorInfo.IME_ACTION_SEARCH; inputType = InputType.TYPE_CLASS_TEXT
            addTextChangedListener(object : TextWatcher {
                override fun afterTextChanged(s: Editable) { findCount.text = ""; tab.web?.findAllAsync(s.toString()) }
                override fun beforeTextChanged(s: CharSequence, a: Int, b: Int, c: Int) {}
                override fun onTextChanged(s: CharSequence, a: Int, b: Int, c: Int) {}
            })
            setOnEditorActionListener { _, _, _ -> tab.web?.findNext(true); true }
        }
        findCount = TextView(this)
        findRow = LinearLayout(this).apply {
            visibility = View.GONE; gravity = Gravity.CENTER_VERTICAL; setPadding(dp(14), 0, 0, 0)
            addView(findBox, LinearLayout.LayoutParams(0, dp(48), 1f)); addView(findCount)
            addView(button(R.drawable.ic_up, R.string.previous) { tab.web?.findNext(false) }, dp(46), dp(48))
            addView(button(R.drawable.ic_down, R.string.next) { tab.web?.findNext(true) }, dp(46), dp(48))
            addView(button(R.drawable.ic_stop, R.string.close) { stopFind() }, dp(46), dp(48))
        }

        backButton = button(R.drawable.ic_back, R.string.back) { back() }
        forwardButton = button(R.drawable.ic_forward, R.string.forward) { forward() }
        tabsButton = TextView(this).apply { gravity = Gravity.CENTER; textSize = 13f; typeface = Typeface.DEFAULT_BOLD }
        val tabsHolder = FrameLayout(this).apply {
            addView(tabsButton, FrameLayout.LayoutParams(dp(26), dp(26), Gravity.CENTER))
            setOnClickListener { picture(tab); panels.tabs() }
            setOnLongClickListener { newTab(tab.private); true }
            contentDescription = getString(R.string.tabs)
            foreground = ripple()
        }
        buttonRow = LinearLayout(this).apply {
            val menu = button(R.drawable.ic_menu, R.string.menu) { panels.menu() }
            for (v in listOf(backButton, forwardButton, button(R.drawable.ic_home, R.string.home) { load(tab, Address.START) }, tabsHolder, menu)) addView(v, LinearLayout.LayoutParams(0, dp(50), 1f))
        }
        root.addView(column, MATCH_PARENT, MATCH_PARENT)
        root.setOnApplyWindowInsetsListener { v, insets ->
            if (Build.VERSION.SDK_INT >= 30) {
                val i = if (video != null) android.graphics.Insets.NONE else insets.getInsets(WindowInsets.Type.systemBars() or WindowInsets.Type.displayCutout() or WindowInsets.Type.ime())
                v.setPadding(i.left, i.top, i.right, i.bottom)
                val keyboard = insets.isVisible(WindowInsets.Type.ime())
                buttonRow.visibility = if (theater || keyboard) View.GONE else View.VISIBLE
                WindowInsets.CONSUMED
            } else insets
        }
        setContentView(root)
        arrange()
        paint()
    }

    /** Puts the rows in order, for the address bar above or below. */
    fun arrange() {
        column.removeAllViews()
        val page = LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f)
        val row = LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { setMargins(dp(8), dp(6), dp(8), dp(6)) }
        column.addView(caption, MATCH_PARENT, WRAP_CONTENT)
        if (!store.barAtBottom) column.addView(addressRow, row)
        column.addView(content, page)
        column.addView(findRow, MATCH_PARENT, WRAP_CONTENT)
        if (store.barAtBottom) column.addView(addressRow, row)
        column.addView(buttonRow, MATCH_PARENT, WRAP_CONTENT)
    }

    private fun systemDark() = resources.configuration.uiMode and Configuration.UI_MODE_NIGHT_MASK == Configuration.UI_MODE_NIGHT_YES

    /** [chosen]: the user picked the theme, so pages may load again to become light or dark. */
    fun applyTheme(chosen: Boolean = false) {
        val wasDark = theme.isDark
        theme = Theme.find(store.theme, systemDark())
        paint()
        if (chosen && wasDark != theme.isDark) {
            for (t in tabs) t.web?.let { w -> t.state = Bundle().takeIf { w.saveState(it) != null }; drop(t, w) }
            show(tab)
        } else for (t in tabs) if (Address.isInternal(t.url)) t.web?.reload()
    }

    private fun paint() {
        val t = look
        pages.theme = theme
        root.background = background(t)
        val ink = solid(t.barText)
        caption.visibility = if (t.retro && !theater) View.VISIBLE else View.GONE
        addressRow.background = GradientDrawable().apply { setColor(solid(if (t.retro) 0xffffff else t.surface)); cornerRadius = dp(if (t.retro) 0 else t.radius * 2).toFloat(); if (t.retro) setStroke(dp(1), solid(0x3333cc)) }
        address.setTextColor(solid(if (t.retro) 0 else t.surfaceText))
        address.setHintTextColor(solid(t.dim))
        shieldCount.setTextColor(solid(t.accentText))
        shieldCount.background = GradientDrawable().apply { setColor(solid(t.accent)); cornerRadius = dp(7).toFloat() }
        for (b in listOf(siteButton, shieldButton, starButton, reloadButton)) b.setColorFilter(solid(t.dim))
        for (i in 0 until buttonRow.childCount) (buttonRow.getChildAt(i) as? ImageButton)?.setColorFilter(ink)
        tabsButton.setTextColor(ink)
        tabsButton.background = GradientDrawable().apply { setStroke(dp(2), ink); cornerRadius = dp(minOf(t.radius, 7)).toFloat() }
        progress.progressTintList = android.content.res.ColorStateList.valueOf(solid(t.accentOnSurface))
        findRow.setBackgroundColor(solid(t.surface))
        for (v in listOf(findBox, findCount)) v.setTextColor(solid(t.surfaceText))
        findBox.setHintTextColor(solid(t.dim))
        for (i in 0 until findRow.childCount) (findRow.getChildAt(i) as? ImageButton)?.setColorFilter(solid(t.surfaceText))
        suggestions.setBackgroundColor(solid(t.surface))
        pageHolder.setBackgroundColor(solid(t.page))
        failureView.setBackgroundColor(solid(t.page))
        bars(t)
        if (::tab.isInitialized) update()
    }

    @Suppress("DEPRECATION")
    private fun bars(t: Theme) {
        val light = Rgb.luminance(t.back) > 0.35
        if (Build.VERSION.SDK_INT >= 30) {
            window.statusBarColor = Color.TRANSPARENT
            window.navigationBarColor = Color.TRANSPARENT
            window.isNavigationBarContrastEnforced = false
            val both = WindowInsetsController.APPEARANCE_LIGHT_STATUS_BARS or WindowInsetsController.APPEARANCE_LIGHT_NAVIGATION_BARS
            window.insetsController?.setSystemBarsAppearance(if (light) both else 0, both)
            if (video == null && !theater) window.decorView.systemUiVisibility = if (light) View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR or View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR else 0
        } else {
            window.statusBarColor = solid(t.back)
            window.navigationBarColor = solid(t.back)
            root.systemUiVisibility = if (light) View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR or View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR else 0
        }
    }

    /** Something about a tab changed. */
    fun changed(t: Tab) { if (t === tab) update() }

    private fun update() {
        val t = tab
        val start = Address.isInternal(t.url) || t.url == "about:blank"
        caption.text = t.title.ifEmpty { getString(R.string.product) }
        if (!address.hasFocus()) {
            val text = if (t.url == "about:blank") "" else Address.short(t.url)
            if (address.text.toString() != text) address.setText(text)
        }
        val busy = t.progress < 100 && t.failure == null
        siteButton.setImageResource(if (t.private && start) R.drawable.ic_private else if (start) R.drawable.ic_search else if (t.failure == Failure.CERTIFICATE || !t.url.startsWith("https:")) R.drawable.ic_warning else R.drawable.ic_lock)
        siteButton.contentDescription = getString(if (start) R.string.webinfo else if (t.url.startsWith("https:")) R.string.secure else R.string.not_secure)
        val guarded = web.guards(t.url, t.private)
        val stopped = if (guarded) t.blocked.get() else 0
        shield.visibility = if (start || address.hasFocus() || t.failure != null || !store.blockTrackers) View.GONE else View.VISIBLE
        shieldButton.setImageResource(if (guarded) R.drawable.ic_shield else R.drawable.ic_shield_off)
        shieldButton.contentDescription = if (guarded) getString(R.string.blocked, stopped) else getString(R.string.unprotected)
        shieldCount.text = if (stopped > 99) "99+" else "$stopped"
        shieldCount.visibility = if (stopped > 0) View.VISIBLE else View.GONE
        val marked = store.bookmarks.any { it.url == t.url }
        starButton.setImageResource(if (marked) R.drawable.ic_star_on else R.drawable.ic_star)
        starButton.contentDescription = getString(if (marked) R.string.bookmark_edit else R.string.bookmark_add)
        starButton.visibility = if (start || address.hasFocus()) View.GONE else View.VISIBLE
        reloadButton.setImageResource(if (busy || address.hasFocus()) R.drawable.ic_stop else R.drawable.ic_reload)
        reloadButton.contentDescription = getString(if (address.hasFocus()) R.string.delete else if (busy) R.string.stop else R.string.reload)
        reloadButton.visibility = if (start && !busy && !address.hasFocus()) View.GONE else View.VISIBLE
        progress.visibility = if (busy && !start) View.VISIBLE else View.GONE
        progress.progress = t.progress
        backButton.alpha = if (t.web?.canGoBack() == true || t.opener != null) 1f else 0.4f
        forwardButton.isEnabled = t.web?.canGoForward() == true
        forwardButton.alpha = if (forwardButton.isEnabled) 1f else 0.4f
        tabsButton.text = tabs.count { it.private == t.private }.let { if (it > 99) ":)" else "$it" }
        failure(t)
    }

    private var failureShown: Pair<Failure, String>? = null
    private fun failure(t: Tab) {
        val why = t.failure
        failureView.visibility = if (why == null) View.GONE else View.VISIBLE
        pageHolder.visibility = if (why == null) View.VISIBLE else View.INVISIBLE
        if (why == null) { failureShown = null; return }
        if (failureShown == why to t.url) return
        failureShown = why to t.url
        val site = Address.host(t.url).ifEmpty { t.url }
        failureView.removeAllViews()
        fun line(text: String, size: Float, bold: Boolean = false) = failureView.addView(TextView(this).apply {
            this.text = text; textSize = size; gravity = Gravity.CENTER; if (bold) typeface = Typeface.DEFAULT_BOLD
            setTextColor(solid(Rgb.readable(look.text, look.page))); setPadding(0, dp(10), 0, 0)
        })
        failureView.addView(ImageView(this).apply { setImageResource(R.drawable.netsurfer) }, dp(110), dp(110))
        line(getString(if (why == Failure.PLAIN) R.string.plain_title else if (why == Failure.CERTIFICATE) R.string.err_cert_title else R.string.err_title), 20f, true)
        line(when (why) {
            Failure.HOST -> getString(R.string.err_host, site)
            Failure.OFFLINE -> getString(R.string.err_offline)
            Failure.TIMEOUT -> getString(R.string.err_timeout, site)
            Failure.CONNECT -> getString(R.string.err_connect, site)
            Failure.CERTIFICATE -> getString(R.string.err_cert, site)
            Failure.PLAIN -> getString(R.string.plain_text)
            Failure.CRASH -> getString(R.string.err_crash)
            Failure.OTHER -> getString(R.string.err_other, site)
        }, 15f)
        failureView.addView(accentButton(R.string.retry, look) { reload() }, LinearLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT).apply { topMargin = dp(22) })
        if (why == Failure.PLAIN) failureView.addView(accentButton(R.string.plain_go, look) {
            val plain = t.plain ?: t.url
            store.setException(SiteChoice.PLAIN, Address.host(plain), t.private, true)
            load(t, plain)
        }, LinearLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT).apply { topMargin = dp(12) })
    }

    // ---- The Location box ----

    private fun beginEdit() {
        address.imeOptions = EditorInfo.IME_ACTION_GO or if (tab.private) EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING else 0
        address.setText(Address.display(tab.url).takeIf { it != "about:blank" } ?: "")
        address.post { address.selectAll() }
        suggestions.visibility = View.VISIBLE
        suggest("")
        update()
        getSystemService(InputMethodManager::class.java).showSoftInput(address, 0)
    }

    private var ending = false
    private fun endEdit() {
        if (ending) return
        ending = true
        getSystemService(InputMethodManager::class.java).hideSoftInputFromWindow(address.windowToken, 0)
        suggestions.visibility = View.GONE
        address.clearFocus()
        if (tab.web?.requestFocus() != true) column.requestFocus()
        ending = false
        if (!address.hasFocus()) update()
    }

    /** Only from the phone's own bookmarks and history. Nothing is sent anywhere while typing. */
    private fun suggest(text: String) {
        val words = text.trim().lowercase().split(' ').filter { it.isNotEmpty() }
        val untouched = text == Address.display(tab.url)
        val found = if (untouched || words.isEmpty()) emptyList() else
            (store.bookmarks.asSequence().filter { !it.isFolder && !it.isSeparator }.map { Triple(it.title, it.url, R.drawable.ic_star) } + store.history.asSequence().map { Triple(it.title, it.url, R.drawable.ic_page) })
                .filter { (title, url, _) -> words.all { it in title.lowercase() || it in url.lowercase() } }.distinctBy { it.second.trimEnd('/') }.take(8).toList()
        val rows = found.map { (title, url, icon) -> Row(icon, title.ifEmpty { url }, url.substringAfter("://")) { endEdit(); load(tab, url) } }
        val search = if (untouched || words.isEmpty()) emptyList() else listOf(Row(R.drawable.ic_search, text.trim(), store.engine.name) { endEdit(); load(tab, store.engine.query(text.trim())) })
        suggestions.adapter = panels.adapter(search + rows, look)
        suggestions.setOnItemClickListener { p, _, i, _ -> (p.getItemAtPosition(i) as Row).run() }
    }

    // ---- Find, theater, video ----

    fun startFind() { findRow.visibility = View.VISIBLE; findBox.setText(""); findBox.requestFocus(); getSystemService(InputMethodManager::class.java).showSoftInput(findBox, 0) }
    fun showFindResult(active: Int, count: Int) { findCount.text = if (count == 0) "0" else "${active + 1}/$count" }
    private fun stopFind() {
        if (findRow.visibility != View.VISIBLE) return
        getSystemService(InputMethodManager::class.java).hideSoftInputFromWindow(findBox.windowToken, 0)
        findRow.visibility = View.GONE
        tab.web?.clearMatches()
        tab.web?.requestFocus()
    }

    fun theater(on: Boolean) {
        theater = on
        addressRow.visibility = if (on) View.GONE else View.VISIBLE
        buttonRow.visibility = if (on) View.GONE else View.VISIBLE
        systemBars(!on)
        paint()
        if (on) toast(R.string.theater_hint)
    }

    fun showVideo(v: View, onClosed: () -> Unit) {
        video = v
        videoClosed = onClosed
        v.setBackgroundColor(Color.BLACK)
        column.visibility = View.GONE
        root.addView(v, MATCH_PARENT, MATCH_PARENT)
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        systemBars(false)
        root.requestApplyInsets()
    }

    fun hideVideo() {
        val v = video ?: return
        video = null
        root.removeView(v)
        column.visibility = View.VISIBLE
        window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        systemBars(!theater)
        root.requestApplyInsets()
        videoClosed?.also { videoClosed = null }?.invoke()
    }

    @Suppress("DEPRECATION")
    private fun systemBars(show: Boolean) {
        if (Build.VERSION.SDK_INT >= 30) window.insetsController?.run {
            systemBarsBehavior = WindowInsetsController.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
            if (show) show(WindowInsets.Type.systemBars()) else hide(WindowInsets.Type.systemBars())
        } else if (show) bars(look)
        else root.systemUiVisibility = View.SYSTEM_UI_FLAG_FULLSCREEN or View.SYSTEM_UI_FLAG_HIDE_NAVIGATION or View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY
    }

    // ---- The menu of a link or picture ----

    fun pageMenu(t: Tab, w: WebView): Boolean {
        val hit = w.hitTestResult
        val extra = hit.extra
        val image = extra?.takeIf { hit.type == WebView.HitTestResult.IMAGE_TYPE || hit.type == WebView.HitTestResult.SRC_IMAGE_ANCHOR_TYPE }
        when (hit.type) {
            WebView.HitTestResult.SRC_ANCHOR_TYPE -> panels.link(t, extra, null)
            WebView.HitTestResult.SRC_IMAGE_ANCHOR_TYPE -> {
                // The link around a picture is only told later.
                val m = android.os.Handler(mainLooper) { panels.link(t, it.data.getString("url"), image); true }.obtainMessage()
                w.requestFocusNodeHref(m)
            }
            WebView.HitTestResult.IMAGE_TYPE -> panels.link(t, null, image)
            else -> return false
        }
        return true
    }

    // ---- Questions ----

    fun dialog() = AlertDialog.Builder(this, if (look.isDark) R.style.DialogDark else R.style.DialogLight)

    fun ask(text: String, yes: Int = R.string.allow, no: Int = R.string.deny, answer: (Boolean) -> Unit) {
        var done = false
        fun reply(b: Boolean) { if (!done) { done = true; answer(b) } }
        if (isFinishing) return answer(false)
        dialog().setMessage(text).setPositiveButton(yes) { _, _ -> reply(true) }.setNegativeButton(no) { _, _ -> reply(false) }.setOnDismissListener { reply(false) }.show()
    }

    private val waiting = mutableMapOf<Int, (IntArray) -> Unit>()
    private var nextRequest = 100
    fun permission(names: List<String>, any: Boolean = false, answer: (Boolean) -> Unit) {
        fun has(n: String) = checkSelfPermission(n) == PackageManager.PERMISSION_GRANTED
        if (names.all(::has) || any && names.any(::has)) return answer(true)
        val code = nextRequest++
        waiting[code] = { answer(names.all(::has) || any && names.any(::has)) }
        requestPermissions(names.toTypedArray(), code)
    }
    override fun onRequestPermissionsResult(code: Int, names: Array<out String>, results: IntArray) { waiting.remove(code)?.invoke(results) }

    @Deprecated("The framework has no other way without a library")
    override fun onActivityResult(code: Int, result: Int, data: Intent?) = files.result(code, result, data)

    fun toast(id: Int) = toast(getString(id))
    fun toast(text: String) = Toast.makeText(this, text, Toast.LENGTH_SHORT).show()

    fun copy(text: String) {
        getSystemService(ClipboardManager::class.java).setPrimaryClip(ClipData.newPlainText("", text))
        if (Build.VERSION.SDK_INT < 33) toast(R.string.copied) // later versions say so themselves
    }

    fun share(text: String) = startActivity(Intent.createChooser(Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_TEXT, text), null))

    // ---- Small helpers ----

    fun dp(n: Int) = (n * resources.displayMetrics.density + 0.5f).toInt()
    val currentLook get() = look

    fun ripple(): android.graphics.drawable.Drawable {
        val out = android.util.TypedValue()
        theme().resolveAttribute(android.R.attr.selectableItemBackgroundBorderless, out, true)
        return getDrawable(out.resourceId)!!
    }
    private fun theme() = super.getTheme()

    fun button(icon: Int, text: Int, run: () -> Unit) = ImageButton(this).apply {
        setImageResource(icon); contentDescription = getString(text); background = ripple(); setOnClickListener { run() }
        if (Build.VERSION.SDK_INT >= 26) tooltipText = contentDescription
    }

    fun accentButton(text: Int, t: Theme, run: () -> Unit) = Button(this).apply {
        setText(text); isAllCaps = false; setTextColor(solid(t.accentText)); stateListAnimator = null; setPadding(dp(22), 0, dp(22), 0)
        background = GradientDrawable().apply { setColor(solid(t.accent)); cornerRadius = dp(t.radius).toFloat() }
        setOnClickListener { run() }
    }

    fun background(t: Theme): android.graphics.drawable.Drawable {
        if (!t.marble) return android.graphics.drawable.ColorDrawable(solid(t.back))
        return android.graphics.drawable.BitmapDrawable(resources, android.graphics.BitmapFactory.decodeResource(resources, R.drawable.marble)).apply {
            tileModeX = android.graphics.Shader.TileMode.REPEAT; tileModeY = android.graphics.Shader.TileMode.REPEAT
            setTargetDensity(resources.displayMetrics.densityDpi / 2)
            t.tint?.let { c -> colorFilter = tint(c, t.tintAmount) }
        }
    }

    private fun tint(c: Int, amount: Float): android.graphics.ColorFilter {
        val k = 1 - amount
        return android.graphics.ColorMatrixColorFilter(floatArrayOf(k, 0f, 0f, 0f, (c shr 16 and 255) * amount, 0f, k, 0f, 0f, (c shr 8 and 255) * amount, 0f, 0f, k, 0f, (c and 255) * amount, 0f, 0f, 0f, 1f, 0f))
    }

    companion object { const val MAX_LIVE = 6 }
}

/** A colour of Theme for Android, which wants it with full opacity. */
fun solid(c: Int) = c or (0xFF shl 24)
