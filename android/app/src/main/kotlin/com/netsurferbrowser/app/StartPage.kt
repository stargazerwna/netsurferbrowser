package com.netsurferbrowser.app

import android.content.Context
import android.net.Uri
import android.webkit.WebResourceResponse
import java.io.ByteArrayInputStream

/** The pages at https://netsurfer.internal/, which never leave the phone. Runs on a background thread. */
class StartPage(private val context: Context, private val store: Store) {
    @Volatile var theme: Theme = Theme.all[0]
    /** The activity's texts, so that a language chosen for NetSurfer alone is used. */
    @Volatile var texts: Context = context

    fun respond(uri: Uri, private: Boolean): WebResourceResponse = when (uri.path) {
        "/start" -> html(StartHtml(theme, texts.resources.configuration.locales[0].language, store.engine.name) { id, args -> texts.getString(id, *args) }
            .run { if (private) privatePage() else page(store.bookmarks, store.history, store.links) })
        "/go" -> html(Address.resolve(uri.getQueryParameter("q") ?: "").let { t ->
            val url = t.url?.takeIf(Address::isWeb) ?: store.engine.query(t.search ?: "")
            "<!doctype html><meta http-equiv=refresh content=\"0;url=${Bookmarks.escape(url)}\">"
        })
        "/asset/netsurfer.webp" -> asset(R.drawable.netsurfer, "image/webp")
        "/asset/marble.jpg" -> asset(R.drawable.marble, "image/jpeg")
        else -> WebResourceResponse("text/plain", "utf-8", 404, "Not Found", emptyMap(), ByteArrayInputStream(ByteArray(0)))
    }

    private fun asset(id: Int, type: String) = WebResourceResponse(type, null, context.resources.openRawResource(id))

    private fun html(s: String) = WebResourceResponse("text/html", "utf-8", 200, "OK", mapOf(
        "Cache-Control" to "no-store",
        "Content-Security-Policy" to "default-src 'none'; img-src 'self'; style-src 'unsafe-inline'; form-action 'self'; frame-ancestors 'none'; base-uri 'none'",
    ), ByteArrayInputStream(s.toByteArray()))

}

/** The start page as text, so that it can be made without a phone. */
class StartHtml(private val theme: Theme, private val language: String, private val engine: String, private val text: (Int, Array<out Any>) -> String) {
    private fun t(id: Int, vararg a: Any) = Bookmarks.escape(text(id, a))

    private fun shell(t: Theme, body: String) = """<!doctype html><html lang="$language"><meta charset=utf-8>
<meta name=viewport content="width=device-width,initial-scale=1"><title>NetSurfer</title><style>
:root{color-scheme:${if (t.isDark) "dark" else "light"}}
*{box-sizing:border-box}
body{margin:0;padding:5vh 18px 24px;min-height:100vh;font:15px/1.5 ${if (t.retro) "Verdana,sans-serif" else "sans-serif"};color:${Rgb.css(if (t.retro) 0x0000a0 else Rgb.readable(t.text, t.page))};
background:${if (t.marble) "linear-gradient(#ffffffd9,#ffffffd9),url(/asset/marble.jpg)" else Rgb.css(t.page)}}
main{max-width:560px;margin:auto}header,.dim{text-align:center}header img{width:min(40vw,170px);height:auto}
form{display:flex;gap:8px;margin:18px 0 6px}
input{flex:1;min-width:0;font:inherit;font-size:16px;padding:12px 14px;color:${Rgb.css(if (t.retro) 0 else t.surfaceText)};background:${Rgb.css(if (t.retro) 0xffffff else if (t.isDark) t.surface else t.field)};border:1px solid ${Rgb.css(if (t.retro) 0x3333cc else Rgb.mix(t.surface, t.surfaceText, 0.4))};border-radius:${t.radius}px}
button{font:inherit;font-weight:bold;padding:0 16px;color:${Rgb.css(t.accentText)};background:${Rgb.css(t.accent)};border:0;border-radius:${t.radius}px}
.dim{font-size:13px;opacity:.85;margin:0 0 24px}
nav{display:grid;grid-template-columns:repeat(4,minmax(0,1fr));gap:10px}@media(max-width:340px){nav{grid-template-columns:repeat(3,minmax(0,1fr))}}
a{color:${Rgb.css(Rgb.readable(t.accent, t.page))};text-decoration:none}
nav a{display:flex;flex-direction:column;align-items:center;gap:8px;padding:14px 4px 10px;color:inherit;background:${if (t.retro) "#ffffffb0" else Rgb.css(if (t.isDark) t.surface else Rgb.mix(t.page, t.surfaceText, 0.045))};border-radius:${t.radius * 1.4}px${if (t.retro) ";border:1px solid #7fb4e6" else ""}}
nav span,li a{display:block;max-width:100%;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}nav span{font-size:12px}
nav b{width:36px;height:36px;line-height:36px;text-align:center;color:#fff;border-radius:${minOf(t.radius, 8)}px;font-size:18px}
h2{font-size:15px;margin:28px 0 4px}ul{list-style:none;margin:0;padding:0}li a{padding:9px 0;border-bottom:1px solid ${Rgb.css(Rgb.mix(t.page, t.surfaceText, 0.14))}}
.ours{display:flex;flex-wrap:wrap;justify-content:center;gap:8px;margin:20px 0 0}.ours a{padding:8px 14px;font-size:13px;border:1px solid ${Rgb.css(Rgb.mix(t.page, t.surfaceText, 0.25))};border-radius:${t.radius * 1.4}px${if (t.retro) ";background:#ffffffb0" else ""}}
</style><main>$body</main></html>"""

    private fun form() = "<form action=\"/go\"><input name=q autocomplete=off autocapitalize=off enterkeyhint=go aria-label=\"${t(R.string.start_box)}\" placeholder=\"${t(R.string.start_box)}\"><button>GoNet!</button></form>"
    private val logo = "<header><img src=\"/asset/netsurfer.webp\" alt=NetSurfer></header>"

    fun page(bookmarks: List<Bookmark>, history: List<Visit>, links: List<StartLink>): String {
        val e = Bookmarks::escape
        val tiles = bookmarks.filter { !it.isFolder && !it.isSeparator && Address.isWeb(it.url) }.distinctBy { it.url.trimEnd('/') }.take(12).joinToString("") {
            val name = it.title.ifEmpty { Address.short(it.url) }
            val color = tileColors[Math.floorMod(Address.host(it.url).hashCode(), tileColors.size)]
            "<a href=\"${e(it.url)}\"><b style=\"background:$color\" aria-hidden=true>${e(name.take(1).uppercase())}</b><span>${e(name)}</span></a>"
        }
        val ours = links.joinToString("") { "<a href=\"${e(it.url)}\">${e(it.title(language))}</a>" }
        val recent = history.take(6).joinToString("") { "<li><a href=\"${e(it.url)}\">${e(it.title.ifEmpty { it.url })}</a></li>" }
        return shell(theme, "$logo${form()}<p class=dim>${t(R.string.search_with, engine)}</p><nav>$tiles</nav>${if (links.isEmpty()) "" else "<p class=ours>$ours</p>"}" +
            if (recent.isEmpty()) "" else "<h2>${t(R.string.recent)}</h2><ul>$recent</ul>")
    }

    fun privatePage() = shell(Theme.private, "$logo${form()}<p class=dim>${t(R.string.search_with, engine)}</p><h2>${t(R.string.private_name)}</h2><p>${t(R.string.private_text)}</p>")

    /** All of them are dark enough for a white letter. */
    private val tileColors = listOf("#1a3fae", "#456511", "#a34d00", "#8a2b5b", "#0b6470", "#5b3aa8", "#9c2b2b", "#2f5d50")
}
