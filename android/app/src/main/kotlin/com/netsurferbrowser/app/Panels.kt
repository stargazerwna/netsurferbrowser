package com.netsurferbrowser.app

import android.app.DownloadManager
import android.app.role.RoleManager
import android.content.Intent
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.net.Uri
import android.os.Build
import android.provider.Settings
import android.text.Editable
import android.text.InputType
import android.text.TextUtils
import android.text.TextWatcher
import android.text.format.DateUtils
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.view.Window
import android.webkit.CookieManager
import android.webkit.WebStorage
import android.widget.*
import androidx.webkit.WebStorageCompat
import androidx.webkit.WebViewCompat
import androidx.webkit.WebViewFeature

/** A line of a list. [checked] is null when there is nothing to switch. */
class Row(val icon: Int, val title: String, val text: String = "", val checked: Boolean? = null, val hold: (() -> Unit)? = null, val run: () -> Unit)

/** The menu and the full-screen lists. */
class Panels(private val a: MainActivity) {
    private val store get() = a.store
    private var open: View? = null
    private var onBack: (() -> Boolean)? = null
    private fun s(id: Int, vararg x: Any) = a.getString(id, *x)

    fun close() { open?.let { (it.parent as? ViewGroup)?.removeView(it) }; open = null; onBack = null }
    fun back(): Boolean { if (open == null) return false; if (onBack?.invoke() != true) close(); return true }

    private fun panel(title: String, actions: List<View>, body: View, goBack: (() -> Boolean)? = null) {
        close()
        val t = a.currentLook
        val head = LinearLayout(a).apply {
            gravity = Gravity.CENTER_VERTICAL
            addView(a.button(R.drawable.ic_back, R.string.back) { back() }, a.dp(50), a.dp(52))
            addView(TextView(a).apply { text = title; textSize = 19f; setSingleLine(); ellipsize = TextUtils.TruncateAt.END; typeface = Typeface.DEFAULT_BOLD; setTextColor(solid(t.barText)) }, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
            actions.forEach { addView(it, a.dp(50), a.dp(52)) }
            for (i in 0 until childCount) (getChildAt(i) as? ImageButton)?.setColorFilter(solid(t.barText))
        }
        open = LinearLayout(a).apply {
            orientation = LinearLayout.VERTICAL; isClickable = true; background = a.background(t)
            addView(head, MATCH_PARENT, WRAP_CONTENT)
            addView(body, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
        }
        onBack = goBack
        (a.findViewById<ViewGroup>(android.R.id.content).getChildAt(0) as ViewGroup).addView(open, MATCH_PARENT, MATCH_PARENT)
    }

    fun adapter(rows: List<Row>, t: Theme): ListAdapter = object : BaseAdapter() {
        override fun getCount() = rows.size
        override fun getItem(i: Int) = rows[i]
        override fun getItemId(i: Int) = i.toLong()
        override fun getView(i: Int, old: View?, parent: ViewGroup): View {
            val r = rows[i]
            return LinearLayout(a).apply {
                gravity = Gravity.CENTER_VERTICAL; minimumHeight = a.dp(50); setPadding(a.dp(18), a.dp(8), a.dp(14), a.dp(8))
                if (r.icon != 0) addView(ImageView(a).apply { setImageResource(r.icon); setColorFilter(solid(t.accentOnSurface)) }, LinearLayout.LayoutParams(a.dp(24), a.dp(24)).apply { marginEnd = a.dp(16) })
                addView(LinearLayout(a).apply {
                    orientation = LinearLayout.VERTICAL
                    addView(TextView(a).apply { text = r.title; textSize = 16f; maxLines = 4; ellipsize = TextUtils.TruncateAt.END; setTextColor(solid(t.surfaceText)) })
                    if (r.text.isNotEmpty()) addView(TextView(a).apply { text = r.text; textSize = 13f; maxLines = 3; ellipsize = TextUtils.TruncateAt.END; setTextColor(solid(t.dim)) })
                }, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
                if (r.checked != null) addView(Switch(a).apply { isChecked = r.checked; isClickable = false; isFocusable = false
                    thumbTintList = android.content.res.ColorStateList.valueOf(solid(if (r.checked) t.accentOnSurface else t.dim)) })
            }
        }
    }

    private fun list(rows: List<Row>) = ListView(a).apply {
        divider = null; setBackgroundColor(solid(a.currentLook.surface)); adapter = adapter(rows, a.currentLook)
        setOnItemClickListener { p, _, i, _ -> (p.getItemAtPosition(i) as Row).run() }
        setOnItemLongClickListener { p, _, i, _ -> (p.getItemAtPosition(i) as Row).hold?.let { it(); true } ?: false }
    }

    private fun empty(text: Int) = TextView(a).apply { setText(text); textSize = 16f; gravity = Gravity.CENTER; setPadding(a.dp(24), 0, a.dp(24), 0); setTextColor(solid(a.currentLook.surfaceText)); setBackgroundColor(solid(a.currentLook.surface)) }

    /** A menu that comes from below, where the thumb is. */
    private fun sheet(title: String?, rows: List<Row>) {
        val t = a.currentLook
        val d = android.app.Dialog(a, if (t.isDark) R.style.DialogDark else R.style.DialogLight)
        d.requestWindowFeature(Window.FEATURE_NO_TITLE)
        val view = LinearLayout(a).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(0, a.dp(8), 0, a.dp(8))
            background = GradientDrawable().apply { setColor(solid(t.surface)); cornerRadius = a.dp(t.radius * 2).toFloat() }
            if (title != null) addView(TextView(a).apply { text = title; textSize = 13f; maxLines = 2; ellipsize = TextUtils.TruncateAt.END; setTextColor(solid(t.dim)); setPadding(a.dp(18), a.dp(8), a.dp(18), a.dp(8)) })
            addView(ListView(a).apply {
                divider = null; adapter = adapter(rows, t)
                setOnItemClickListener { p, _, i, _ -> val r = p.getItemAtPosition(i) as Row; d.dismiss(); r.run() }
            })
        }
        d.setContentView(view)
        d.window!!.run {
            setBackgroundDrawable(android.graphics.drawable.ColorDrawable(0))
            setGravity(Gravity.BOTTOM)
            setLayout(minOf(a.resources.displayMetrics.widthPixels - a.dp(16), a.dp(460)), WRAP_CONTENT)
            if (a.tab.private) addFlags(android.view.WindowManager.LayoutParams.FLAG_SECURE)
        }
        d.show()
    }

    fun menu() {
        val tab = a.tab
        val web = Address.isWeb(tab.url) && !Address.isInternal(tab.url)
        // Asked now, because the page may lose its selection while the menu is open.
        var text = ""
        if (SealActivity.available && web && tab.failure == null) tab.web?.evaluateJavascript(SealActivity.PAGE_TEXT) { text = SealActivity.textFrom(it) }
        sheet(null, listOfNotNull(
            Row(R.drawable.ic_plus, s(R.string.new_tab)) { a.newTab(false) },
            Row(R.drawable.ic_private, s(R.string.new_private)) { a.newTab(true) },
            Row(R.drawable.ic_reload, s(R.string.reopen)) { a.reopen() }.takeIf { a.canReopen && !tab.private },
            Row(R.drawable.ic_star, s(R.string.bookmarks)) { bookmarks() },
            Row(R.drawable.ic_star, s(R.string.bookmarks_online)) { a.addTab(Tab(tab.private, Store.ONLINE_BOOKMARKS)) },
            Row(R.drawable.ic_page, s(R.string.history)) { history() },
            Row(R.drawable.ic_lock, s(R.string.seal)) { if (text.length > SealActivity.LONGEST) a.toast(R.string.seal_long); SealActivity.open(a, if (text.length > SealActivity.LONGEST) "" else text) }.takeIf { SealActivity.available },
            Row(R.drawable.ic_down, s(R.string.downloads)) { runCatching { a.startActivity(Intent(DownloadManager.ACTION_VIEW_DOWNLOADS)) } },
            Row(R.drawable.ic_forward, s(R.string.share)) { a.share(tab.url) }.takeIf { web },
            Row(R.drawable.ic_search, s(R.string.find)) { a.startFind() }.takeIf { web },
            Row(R.drawable.ic_page, s(R.string.translate)) { a.load(tab, Address.translate(tab.url, a.resources.configuration.locales[0].language)) }.takeIf { web },
            Row(R.drawable.ic_info, s(R.string.webinfo)) { webInfo() }.takeIf { web },
            Row(R.drawable.ic_page, s(R.string.desktop), checked = tab.desktop) { tab.desktop = !tab.desktop; tab.web?.let { a.web.apply(it, tab); it.reload() } }.takeIf { web },
            Row(R.drawable.ic_up, s(R.string.theater)) { a.theater(true) }.takeIf { web },
            Row(R.drawable.ic_menu, s(R.string.settings)) { settings() },
        ))
    }

    fun link(t: Tab, link: String?, image: String?) {
        val web = link?.takeIf(Address::isWeb)
        val rows = listOfNotNull(
            web?.let { Row(R.drawable.ic_plus, s(R.string.open_new)) { a.addTab(Tab(t.private, it).apply { opener = t }, background = true); a.toast(R.string.opened_background) } },
            web?.takeIf { !t.private }?.let { Row(R.drawable.ic_private, s(R.string.open_private)) { a.addTab(Tab(true, it)) } },
            link?.let { Row(R.drawable.ic_page, s(R.string.copy_link)) { a.copy(a.web.direct(it, t.private)) } },
            web?.let { Row(R.drawable.ic_forward, s(R.string.share_link)) { a.share(a.web.direct(it, t.private)) } },
            image?.takeIf(Address::isWeb)?.let { Row(R.drawable.ic_page, s(R.string.open_image)) { a.addTab(Tab(t.private, it).apply { opener = t }) } },
            image?.let { Row(R.drawable.ic_down, s(R.string.save_image)) { a.files.askDownload(t, it, t.web?.settings?.userAgentString, null, null, 0) } },
        )
        if (rows.isNotEmpty()) sheet((link ?: image)!!.take(200), rows)
    }

    // ---- Tabs ----

    fun tabs(private: Boolean = a.tab.private) {
        val shown = a.tabs.filter { it.private == private }
        val t = if (private) Theme.private else a.theme
        val grid = GridView(a).apply {
            numColumns = if (a.resources.configuration.screenWidthDp > 600) 4 else 2
            horizontalSpacing = a.dp(12); verticalSpacing = a.dp(12); setPadding(a.dp(12), a.dp(8), a.dp(12), a.dp(12)); clipToPadding = false
            adapter = object : BaseAdapter() {
                override fun getCount() = shown.size
                override fun getItem(i: Int) = shown[i]
                override fun getItemId(i: Int) = i.toLong()
                override fun getView(i: Int, old: View?, parent: ViewGroup) = card(shown[i], t, private)
            }
            setOnItemClickListener { _, _, i, _ -> close(); a.show(shown[i]) }
            setSelection(shown.indexOf(a.tab).coerceAtLeast(0))
        }
        val other = a.button(if (private) R.drawable.ic_page else R.drawable.ic_private, if (private) R.string.tabs else R.string.private_name) { tabs(!private) }
        panel(if (private) s(R.string.private_name) else s(R.string.tabs), listOf(other,
            a.button(R.drawable.ic_stop, R.string.close_all) { a.ask(s(R.string.close_all) + "?", R.string.close, R.string.cancel) { if (it) { close(); a.closeAll(private) } } },
            a.button(R.drawable.ic_plus, if (private) R.string.new_private else R.string.new_tab) { close(); a.newTab(private) }),
            if (shown.isEmpty()) TextView(a).apply { setText(R.string.private_text); textSize = 15f; setPadding(a.dp(24), a.dp(24), a.dp(24), 0); setTextColor(solid(t.surfaceText)); setBackgroundColor(solid(t.surface)) } else grid)
    }

    private fun card(x: Tab, t: Theme, private: Boolean) = LinearLayout(a).apply {
        orientation = LinearLayout.VERTICAL
        val edge = a.dp(if (x === a.tab) 3 else 1)
        background = GradientDrawable().apply { setColor(solid(t.surface)); cornerRadius = a.dp(t.radius).toFloat(); setStroke(edge, solid(if (x === a.tab) t.accentOnSurface else t.line)) }
        setPadding(edge, edge, edge, edge)
        clipToOutline = true
        val name = x.title.ifEmpty { Address.short(x.url).ifEmpty { "NetSurfer" } }
        contentDescription = name
        addView(LinearLayout(a).apply {
            gravity = Gravity.CENTER_VERTICAL
            addView(TextView(a).apply { text = name; textSize = 13f; setSingleLine(); ellipsize = TextUtils.TruncateAt.END; setTextColor(solid(t.surfaceText)); setPadding(a.dp(10), 0, 0, 0) }, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
            addView(a.button(R.drawable.ic_stop, R.string.close_tab) { a.close(x); if (a.tabs.any { it.private == private }) tabs(private) else close() }.apply { setColorFilter(solid(t.dim)); isFocusable = false }, a.dp(40), a.dp(40))
        })
        addView(ImageView(a).apply {
            if (x.picture != null) { setImageBitmap(x.picture); scaleType = ImageView.ScaleType.CENTER_CROP } else { setImageResource(R.drawable.netsurfer); scaleType = ImageView.ScaleType.CENTER_INSIDE; setPadding(a.dp(30), a.dp(30), a.dp(30), a.dp(30)) }
        }, MATCH_PARENT, a.dp(170))
    }

    // ---- Bookmarks ----

    fun bookmarks(folder: Int = -1) {
        val items = store.bookmarks
        if (folder >= items.size) return bookmarks()
        val rows = Bookmarks.children(items, folder).filter { !items[it].isSeparator }.map { i ->
            val b = items[i]
            if (b.isFolder) Row(R.drawable.ic_folder, b.title, hold = { folderMenu(i, folder) }) { bookmarks(i) }
            else Row(R.drawable.ic_star, b.title.ifEmpty { b.url }, b.url.substringAfter("://"), hold = { bookmarkMenu(i, folder) }) { close(); a.go(b.url) }
        }
        panel(if (folder < 0) s(R.string.bookmarks) else items[folder].title, listOf(
            a.button(R.drawable.ic_folder, R.string.new_folder) { name(R.string.new_folder, "") { store.saveBookmarks(Bookmarks.add(store.bookmarks, folder, Bookmark(title = it, url = Bookmark.FOLDER))); bookmarks(folder) } },
            a.button(R.drawable.ic_menu, R.string.menu) { sheet(null, listOf(
                Row(R.drawable.ic_down, s(R.string.bookmarks_import), s(R.string.bookmarks_import_text)) { close(); a.files.importBookmarks() },
                Row(R.drawable.ic_up, s(R.string.bookmarks_export), s(R.string.bookmarks_export_text)) { a.files.exportBookmarks() })) },
        ), if (rows.isEmpty()) empty(R.string.bookmarks_none) else list(rows)) { if (folder < 0) false else { bookmarks(Bookmarks.parent(store.bookmarks, folder)); true } }
    }

    private fun bookmarkMenu(i: Int, folder: Int) {
        val b = store.bookmarks[i]
        sheet(b.url, listOf(
            Row(R.drawable.ic_plus, s(R.string.open_new)) { close(); a.addTab(Tab(a.tab.private, b.url)) },
            Row(R.drawable.ic_private, s(R.string.open_private)) { close(); a.addTab(Tab(true, b.url)) },
            Row(R.drawable.ic_page, s(R.string.edit)) { edit(i) { bookmarks(folder) } },
            Row(R.drawable.ic_stop, s(R.string.delete)) { store.saveBookmarks(Bookmarks.remove(store.bookmarks, i)); bookmarks(folder); a.changed(a.tab) },
        ))
    }

    private fun folderMenu(i: Int, parent: Int) {
        val b = store.bookmarks[i]
        sheet(b.title, listOf(
            Row(R.drawable.ic_page, s(R.string.edit)) { name(R.string.edit, b.title) { store.saveBookmarks(store.bookmarks.toMutableList().apply { set(i, b.copy(title = it)) }); bookmarks(parent) } },
            Row(R.drawable.ic_stop, s(R.string.delete)) { a.ask(s(R.string.delete_folder, b.title), R.string.delete, R.string.cancel) { if (it) { store.saveBookmarks(Bookmarks.remove(store.bookmarks, i)); bookmarks(parent) } } },
        ))
    }

    private fun name(title: Int, old: String, done: (String) -> Unit) {
        val box = EditText(a).apply { setSingleLine(); setText(old); setSelectAllOnFocus(true); hint = s(R.string.title) }
        a.dialog().setTitle(title).setView(FrameLayout(a).apply { setPadding(a.dp(20), a.dp(8), a.dp(20), 0); addView(box) })
            .setPositiveButton(R.string.save) { _, _ -> box.text.toString().trim().let { if (it.isNotEmpty()) done(it) } }.setNegativeButton(R.string.cancel, null).show()
    }

    /** The star: adds the page at once, or opens the bookmark that is there. */
    fun star() {
        val tab = a.tab
        val at = store.bookmarks.indexOfFirst { it.url == tab.url }
        if (at >= 0) return edit(at) { }
        store.saveBookmarks(Bookmarks.add(store.bookmarks, -1, Bookmark(title = tab.title.ifEmpty { Address.short(tab.url) }, url = tab.url)))
        a.toast(R.string.bookmark_saved)
        a.changed(tab)
    }

    private fun edit(i: Int, done: () -> Unit) {
        val items = store.bookmarks
        val b = items[i]
        val title = EditText(a).apply { setSingleLine(); setText(b.title); hint = s(R.string.title) }
        val url = EditText(a).apply { setSingleLine(); setText(b.url); hint = s(R.string.address); inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_URI }
        val folders = listOf(-1) + items.indices.filter { items[it].isFolder }
        val here = Bookmarks.parent(items, i)
        val folder = Spinner(a).apply {
            adapter = ArrayAdapter(a, android.R.layout.simple_spinner_dropdown_item, folders.map { if (it < 0) s(R.string.top_level) else "  ".repeat(items[it].level) + items[it].title })
            setSelection(folders.indexOf(here)); contentDescription = s(R.string.folder)
        }
        val box = LinearLayout(a).apply { orientation = LinearLayout.VERTICAL; setPadding(a.dp(20), a.dp(8), a.dp(20), 0); addView(title); addView(url); addView(folder, MATCH_PARENT, a.dp(48)) }
        a.dialog().setTitle(R.string.bookmark_edit).setView(box)
            .setPositiveButton(R.string.save) { _, _ ->
                val address = Address.resolve(url.text.toString()).url?.takeIf(Address::isWeb) ?: b.url
                val new = b.copy(title = title.text.toString().trim(), url = address)
                val to = folders[folder.selectedItemPosition]
                store.saveBookmarks(if (to == here) items.toMutableList().apply { set(i, new) }
                    else Bookmarks.add(Bookmarks.remove(items, i), if (to > i) to - 1 else to, new))
                done(); a.changed(a.tab)
            }
            .setNeutralButton(R.string.delete) { _, _ -> store.saveBookmarks(Bookmarks.remove(items, i)); done(); a.changed(a.tab) }
            .setNegativeButton(R.string.cancel, null).show()
    }

    // ---- History ----

    fun history() {
        val t = a.currentLook
        fun rows(q: String) = store.history.asSequence().filter { q.isEmpty() || q in it.title.lowercase() || q in it.url.lowercase() }.take(500).map { v ->
            Row(R.drawable.ic_page, v.title.ifEmpty { v.url }, DateUtils.getRelativeTimeSpanString(v.time, System.currentTimeMillis(), DateUtils.MINUTE_IN_MILLIS).toString() + " · " + Address.short(v.url),
                hold = { sheet(v.url, listOf(
                    Row(R.drawable.ic_plus, s(R.string.open_new)) { close(); a.addTab(Tab(a.tab.private, v.url)) },
                    Row(R.drawable.ic_stop, s(R.string.delete)) { store.forget(v.url); history() })) }) { close(); a.load(a.tab, v.url) }
        }.toList()
        if (store.history.isEmpty()) return panel(s(R.string.history), emptyList(), empty(R.string.history_none))
        val list = list(rows(""))
        val box = EditText(a).apply {
            setSingleLine(); setHint(R.string.history_search); setTextColor(solid(t.surfaceText)); setHintTextColor(solid(t.dim)); setPadding(a.dp(18), 0, a.dp(18), 0); setBackgroundColor(solid(t.field))
            addTextChangedListener(object : TextWatcher {
                override fun afterTextChanged(e: Editable) { list.adapter = adapter(rows(e.toString().trim().lowercase()), t) }
                override fun beforeTextChanged(c: CharSequence, x: Int, y: Int, z: Int) {}
                override fun onTextChanged(c: CharSequence, x: Int, y: Int, z: Int) {}
            })
        }
        panel(s(R.string.history), listOf(a.button(R.drawable.ic_stop, R.string.clear) { clear() }), LinearLayout(a).apply {
            orientation = LinearLayout.VERTICAL; addView(box, MATCH_PARENT, a.dp(50)); addView(list, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
        })
    }

    private fun clear() {
        val on = booleanArrayOf(true, false, true)
        a.dialog().setTitle(R.string.clear).setMultiChoiceItems(arrayOf(s(R.string.clear_history), s(R.string.clear_cookies), s(R.string.clear_cache)), on) { _, i, v -> on[i] = v }
            .setPositiveButton(R.string.delete) { _, _ ->
                if (on[0]) { store.clearHistory(); store.forgetSites(); a.forgetClosed() }
                if (on[1]) { CookieManager.getInstance().run { removeAllCookies(null); flush() }; WebStorage.getInstance().deleteAllData(); android.webkit.GeolocationPermissions.getInstance().clearAll() }
                if (on[2]) (a.tabs.firstOrNull { !it.private && it.web != null }?.web ?: android.webkit.WebView(a)).clearCache(true)
                close(); a.toast(R.string.cleared)
            }.setNegativeButton(R.string.cancel, null).show()
    }

    // ---- The shield ----

    fun guard() {
        val tab = a.tab
        val host = Address.host(tab.url).removePrefix("www.").ifEmpty { return }
        val on = a.web.guards(tab.url, tab.private)
        sheet(if (on) s(R.string.blocked, tab.blocked.get()) else s(R.string.unprotected), listOf(
            Row(R.drawable.ic_shield, s(R.string.guard_site, host), checked = on) { store.setException(SiteChoice.UNPROTECTED, host, tab.private, on); a.reload() }))
    }

    // ---- WebInfo ----

    fun webInfo() {
        val tab = a.tab
        if (!Address.isWeb(tab.url) || Address.isInternal(tab.url)) return
        val certificate = tab.web?.certificate?.takeIf { tab.url.startsWith("https:") && tab.failure == null }
        val text = listOfNotNull(tab.title.ifEmpty { null }, tab.url,
            if (certificate != null) s(R.string.secure) else if (tab.failure == null && tab.url.startsWith("http:")) s(R.string.not_secure) else null,
            certificate?.let { s(R.string.certificate, it.issuedBy?.oName?.ifEmpty { null } ?: it.issuedBy?.cName ?: "?", android.text.format.DateFormat.getDateFormat(a).format(it.validNotAfterDate)) },
            if (a.web.guards(tab.url, tab.private)) s(R.string.blocked, tab.blocked.get()) else null).joinToString("\n\n")
        val d = a.dialog().setTitle(R.string.webinfo).setMessage(text).setPositiveButton(R.string.ok, null).setNeutralButton(R.string.copy_link) { _, _ -> a.copy(tab.url) }
        if (!tab.private && WebViewFeature.isFeatureSupported(WebViewFeature.DELETE_BROWSING_DATA))
            d.setNegativeButton(R.string.clear_site) { _, _ -> WebStorageCompat.deleteBrowsingDataForSite(WebStorage.getInstance(), Address.host(tab.url)) { a.toast(R.string.cleared); a.reload() } }
        d.show()
    }

    // ---- Settings ----

    private fun themeName(name: String) = if (name == Theme.AUTOMATIC) s(R.string.theme_auto) else name

    fun settings() {
        lateinit var view: ListView
        // The list is made again after a change, and stays where the user was.
        fun again(change: () -> Unit) { val at = view.firstVisiblePosition; val y = view.getChildAt(0)?.top ?: 0; change(); settings(); settingsList?.setSelectionFromTop(at, y) }
        val sizes = listOf(80, 100, 115, 130, 150, 175, 200)
        val roles = if (Build.VERSION.SDK_INT >= 29) a.getSystemService(RoleManager::class.java) else null
        val isDefault = if (Build.VERSION.SDK_INT >= 29) roles?.isRoleHeld(RoleManager.ROLE_BROWSER) == true else false
        view = list(listOfNotNull(
            Row(R.drawable.ic_home, s(if (isDefault) R.string.default_already else R.string.default_browser)) {
                runCatching {
                    if (Build.VERSION.SDK_INT >= 29 && !isDefault && roles?.isRoleAvailable(RoleManager.ROLE_BROWSER) == true) a.startActivityForResult(roles.createRequestRoleIntent(RoleManager.ROLE_BROWSER), 9)
                    else a.startActivity(Intent(Settings.ACTION_MANAGE_DEFAULT_APPS_SETTINGS))
                }
            },
            Row(R.drawable.ic_star, s(R.string.theme), themeName(store.theme)) { choose(R.string.theme, listOf(Theme.AUTOMATIC) + Theme.all.map { it.name }, store.theme, ::themeName) { store.theme = it; a.applyTheme(true); settings() } },
            Row(R.drawable.ic_down, s(R.string.bar_bottom), checked = store.barAtBottom) { again { store.barAtBottom = !store.barAtBottom; a.arrange() } },
            Row(R.drawable.ic_search, s(R.string.search_engine), store.engine.name) { choose(R.string.search_engine, SearchEngine.all.map { it.name }, store.engine.name, { it }) { store.engine = SearchEngine.byName(it); settings() } },
            Row(R.drawable.ic_shield, s(R.string.trackers), s(R.string.trackers_text), store.blockTrackers) { again { store.blockTrackers = !store.blockTrackers; a.changed(a.tab) } },
            Row(R.drawable.ic_lock, s(R.string.cookies), checked = store.blockCookies) { again { store.blockCookies = !store.blockCookies; renew() } },
            Row(R.drawable.ic_lock, s(R.string.https), checked = store.httpsFirst) { again { store.httpsFirst = !store.httpsFirst } },
            Row(R.drawable.ic_lock, s(R.string.clean_links), checked = store.cleanLinks) { again { store.cleanLinks = !store.cleanLinks } },
            Row(R.drawable.ic_lock, s(R.string.gpc), checked = store.privacyControl) { again { store.privacyControl = !store.privacyControl; a.web.applyControl(); renew() } },
            Row(R.drawable.ic_page, s(R.string.dark_pages), s(R.string.dark_pages_text), store.darkPages) { again { store.darkPages = !store.darkPages; renew() } },
            Row(R.drawable.ic_page, s(R.string.text_size), "${store.textZoom} %") { choose(R.string.text_size, sizes.map { "$it %" }, "${store.textZoom} %", { it }) { store.textZoom = it.substringBefore(' ').toInt(); renew(); settings() } },
            Row(R.drawable.ic_reload, s(R.string.restore), checked = store.restoreTabs) { again { store.restoreTabs = !store.restoreTabs } },
            Row(R.drawable.ic_info, s(R.string.language), a.resources.configuration.locales[0].let { it.getDisplayLanguage(it) }) {
                if (Build.VERSION.SDK_INT >= 33) runCatching { a.startActivity(Intent(Settings.ACTION_APP_LOCALE_SETTINGS, Uri.parse("package:${a.packageName}"))) }
            }.takeIf { Build.VERSION.SDK_INT >= 33 },
            Row(R.drawable.ic_stop, s(R.string.clear)) { clear() },
            Row(R.drawable.ic_reload, s(R.string.update_auto), s(R.string.update_auto_text), store.checkUpdates) { again { store.checkUpdates = !store.checkUpdates } },
            Row(R.drawable.ic_down, s(R.string.update_now), BuildConfig.VERSION_NAME) { a.updates.check(true) },
            Row(R.drawable.ic_info, s(R.string.about)) { about() },
        ))
        settingsList = view
        panel(s(R.string.settings), emptyList(), view)
    }
    private var settingsList: ListView? = null

    private fun renew() = a.tabs.forEach { t -> t.web?.let { a.web.apply(it, t) } }

    private fun choose(title: Int, names: List<String>, now: String, show: (String) -> String, done: (String) -> Unit) {
        a.dialog().setTitle(title).setSingleChoiceItems(names.map(show).toTypedArray(), names.indexOf(now)) { d, i -> d.dismiss(); done(names[i]) }.setNegativeButton(R.string.cancel, null).show()
    }

    private fun about() {
        val engine = WebViewCompat.getCurrentWebViewPackage(a)
        a.dialog().setTitle(R.string.about).setIcon(R.drawable.netsurfer)
            .setMessage(s(R.string.about_text, BuildConfig.VERSION_NAME, "Chromium ${engine?.versionName ?: "?"} (Android WebView)"))
            .setPositiveButton(R.string.website) { _, _ -> close(); a.addTab(Tab(a.tab.private, "https://netsurferbrowser.com/")) }
            .setNeutralButton(R.string.support) { _, _ -> close(); a.addTab(Tab(a.tab.private, "https://netsurferbrowser.com/donate/")) }
            .show()
    }
}
