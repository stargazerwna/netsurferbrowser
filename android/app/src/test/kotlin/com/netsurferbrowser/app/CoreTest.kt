package com.netsurferbrowser.app

import org.junit.Assert.*
import org.junit.Test

class CoreTest {
    private fun url(s: String) = Address.resolve(s).url
    private fun search(s: String) = Address.resolve(s).search

    @Test fun addresses() {
        assertEquals("https://netsurferbrowser.com", url("netsurferbrowser.com"))
        assertTrue(Address.resolve("in.gr/a?b=1").canFallBack)
        assertEquals("http://192.168.1.1/x", url("192.168.1.1/x"))
        assertEquals("http://localhost:8080", url("localhost:8080"))
        assertEquals("https://παράδειγμα.ελ", url("παράδειγμα.ελ"))
        assertEquals("http://a.gr/", url(" http://a.gr/ "))
        assertEquals(Address.START, url(""))
        assertEquals("tel:123", url("tel:123"))
    }

    @Test fun searches() {
        for (s in listOf("καιρός Αθήνα", "javascript:alert(1)", "3.14", "file:///sdcard/x", "intent://x#Intent;end", "what is a.b c", "a..b", "me@example.com"))
            assertEquals(s, search(s))
        assertEquals("a.gr", search("?a.gr"))
        assertEquals("https://www.startpage.com/sp/search?query=a%20%26b", SearchEngine.byName(null).query("a &b"))
    }

    @Test fun hosts() {
        assertEquals("evil.com", Address.host("https://bank.gr@evil.com/x"))
        assertEquals("evil.com", Address.host("https://bank.gr|@evil.com/x"))
        assertEquals("a.gr", Address.short("https://www.a.gr/x"))
        assertFalse(Address.isInternal("https://netsurfer.internal.evil.com/"))
    }

    private val csr = "x\r\nformat=ndf3\r\n\r\nlev=1\r\nttl=Νέα\r\nurl=<folder>\r\nlev=2\r\nttl=In\r\nurl=https://in.gr/?a=b\r\ncom=c\r\nlev=1\r\nttl=\r\nurl=<separator>\r\nlev=1\r\nttl=Z\r\nurl=https://z.gr/\r\n"

    @Test fun csrRoundTrip() {
        val b = Bookmarks.read(csr)
        assertEquals(4, b.size)
        assertEquals("https://in.gr/?a=b", b[1].url)
        assertEquals(b, Bookmarks.read(Bookmarks.writeCsr(b)))
        assertEquals("Νέα", Bookmarks.read(Bookmarks.decode(csr.toByteArray(charset("windows-1253"))))[0].title)
    }

    @Test fun htmlRoundTrip() {
        val b = Bookmarks.read(csr).map { if (it.title == "Z") it.copy(title = "Z & <Q> \"'") else it }
        assertEquals(b, Bookmarks.read(Bookmarks.writeHtml(b, "T")))
        assertTrue(Bookmarks.readHtml("<DL><DT><A HREF=\"javascript:1\">x</A></DL>").isEmpty())
        assertThrows(IllegalArgumentException::class.java) { Bookmarks.read("hello") }
    }

    @Test fun folders() {
        val b = Bookmarks.read(csr)
        assertEquals(listOf(0, 2, 3), Bookmarks.children(b, -1))
        assertEquals(listOf(1), Bookmarks.children(b, 0))
        assertEquals(0, Bookmarks.parent(b, 1))
        val c = Bookmarks.add(b, 0, Bookmark(title = "n", url = "https://n.gr"))
        assertEquals(listOf(1, 2), Bookmarks.children(c, 0))
        assertEquals(listOf("", "Z"), Bookmarks.remove(b, 0).map { it.title })
        assertEquals(b, Bookmarks.merge(b, b))
        assertEquals(b.size + 1, Bookmarks.merge(b, c).count { !it.isFolder } + 1)
    }

    @Test fun trackers() {
        assertTrue(Trackers.blocks("https://www.google-analytics.com/a.js", "https://in.gr/"))
        assertTrue(Trackers.blocks("https://stats.g.doubleclick.net/x", "https://in.gr/"))
        assertFalse(Trackers.blocks("https://www.criteo.com/a.js", "https://criteo.com/"))
        assertFalse(Trackers.blocks("https://notdoubleclick.net/x", "https://in.gr/"))
        assertFalse(Trackers.blocks("https://www.yahoo.com/x", "https://in.gr/"))
    }

    @Test fun updateFile() {
        assertEquals(UpdateInfo(2, "4.3-mobile-preview2"), UpdateInfo.parse("{\"versionCode\":2,\"versionName\":\"4.3-mobile-preview2\",\"url\":\"https://evil.com/\"}"))
        assertEquals("httpsevil.com", UpdateInfo.parse("{\"versionCode\":2,\"versionName\":\"https://evil.com\\n\"}")?.name)
        for (s in listOf("", "<html>404</html>", "[]", "{}", "{\"versionCode\":\"2\",\"versionName\":\"x\"}", "{\"versionCode\":-2,\"versionName\":\"x\"}", "{\"versionCode\":99999999999,\"versionName\":\"x\"}", "{\"versionCode\":2,\"versionName\":\"\"}"))
            assertNull(s, UpdateInfo.parse(s))
        val now = 100 * UpdateInfo.DAY
        assertTrue(UpdateInfo.due(now, 0))
        assertFalse(UpdateInfo.due(now, now + 7 * UpdateInfo.DAY))
        assertTrue(UpdateInfo.due(now, now + 400 * UpdateInfo.DAY))
    }

    @Test fun themesAreReadable() {
        for (t in Theme.all + Theme.private) {
            assertTrue(t.name, Rgb.contrast(t.barText, t.back) >= 4.5)
            assertTrue(t.name, Rgb.contrast(t.surfaceText, t.surface) >= 4.5)
            assertTrue(t.name, Rgb.contrast(t.dim, t.surface) >= 4.5)
        }
    }

    /** With NETSURFER_SHOTS set to a folder it saves the pages, to look at them in a browser. */
    @Test fun startPage() {
        val marks = listOf(Bookmark(title = "NetSurfer", url = "https://netsurferbrowser.com/"), Bookmark(title = "<script>x</script>", url = "https://e.gr/\"onclick=1"), Bookmark(title = "Folder", url = Bookmark.FOLDER), Bookmark(title = "Βικιπαίδεια", url = "https://el.wikipedia.org/"), Bookmark(title = "bad", url = "javascript:1"))
        val visits = listOf(Visit("https://in.gr/", "", 0, 1), Visit("https://a.gr/", "<b>Τίτλος & κάτι πολύ μεγάλο που δεν χωράει στην οθόνη του τηλεφώνου</b>", 0, 1))
        for (t in Theme.all) {
            val made = StartHtml(t, "el", "Startpage") { id, a -> if (a.isEmpty()) "Κείμενο $id" else "Οι αναζητήσεις γίνονται στο ${a[0]}" }
            val html = made.page(marks, visits, StartLink.builtIn)
            assertFalse("<script" in html || "javascript:" in html || "\"onclick" in html || "<b>Τ" in html)
            System.getenv("NETSURFER_SHOTS")?.let { java.io.File(it, t.name + ".html").writeText(html); java.io.File(it, "Private.html").writeText(made.privatePage()) }
        }
    }

    @Test fun cleanLinks() {
        assertEquals("https://a.gr/x?b=1&c#utm_x", Links.clean("https://a.gr/x?utm_source=q&b=1&FBCLID=3&c#utm_x"))
        assertEquals("https://a.gr/", Links.clean("https://a.gr/?gclid=1"))
        for (s in listOf("https://a.gr/#?gclid=1", "https://a.gr/?a=gclid", "mailto:a@b.gr?utm_source=1", "https://a.gr/?")) assertEquals(s, Links.clean(s))
        assertEquals("https://in.gr/a?b=1", Links.skip("https://www.google.com/url?sa=t&url=https%3A%2F%2Fin.gr%2Fa%3Fb%3D1&usg=2"))
        assertEquals("https://in.gr/", Links.skip("https://l.facebook.com/l.php?u=https%3A%2F%2Fwww.google.gr%2Furl%3Fq%3Dhttps%253A%252F%252Fin.gr%252F&h=x"))
        assertEquals("https://in.gr/", Links.skip("https://www.bing.com/ck/a?!&&p=1&u=a1" + java.util.Base64.getUrlEncoder().withoutPadding().encodeToString("https://in.gr/".toByteArray()) + "&ntb=1"))
        for (s in listOf("https://www.google.com/url?q=javascript:alert(1)", "https://www.google.com/url?q=%2Fsearch", "https://www.google.com.evil.com/url?q=https://in.gr/", "https://www.youtube.com/redirect?q=https://www.youtube.com/x", "https://www.google.com/url?q=%zz", "https://in.gr/?url=https://a.gr/")) assertEquals(s, Links.skip(s))
    }

    @Test fun nearAndSites() {
        for (s in listOf("localhost", "192.168.1.1", "10.0.0.2", "172.16.0.1", "169.254.1.1", "[::1]", "[fe80::1]", "[fd00::1]", "router", "nas.local", "x.home.arpa")) assertTrue(s, Address.isNear(s))
        for (s in listOf("in.gr", "8.8.8.8", "172.32.0.1", "[2001:db8::1]", "local.gr", "fd00.gr", "192.168.1.1.gr")) assertFalse(s, Address.isNear(s))
        assertEquals("a.com.gr", Address.site("x.a.com.gr")); assertEquals("a.gr", Address.site("x.a.gr")); assertEquals("t.co", Address.site("www.t.co")); assertEquals("1.2.3.4", Address.site("1.2.3.4"))
        assertTrue(Address.needsCookies("https://drive.google.com/file")); assertTrue(Address.needsCookies("https://x.sharepoint.com/"))
        for (s in listOf("http://drive.google.com/", "https://www.google.com/", "https://evilmicrosoft.com/")) assertFalse(Address.needsCookies(s))
    }

    @Test fun startLinks() {
        fun file(vararg x: String) = StartLink.parse("{\"links\":[${x.joinToString(",")}]}")
        fun link(en: String, url: String, more: String = "") = "{\"en\":\"$en\",\"url\":\"$url\"$more}"
        val ok = "https://netsurferbrowser.com/mail/"
        assertEquals(listOf(StartLink("A", "A", ok)), file(link("A", ok), link("B", ok)))
        assertEquals("Ά", file(link("A", ok, ",\"el\":\"Ά\",\"x\":1"))!![0].title("el"))
        for (u in listOf("http://netsurferbrowser.com/", "https://www.netsurferbrowser.com/", "https://netsurferbrowser.com.evil.com/", "https://netsurferbrowser.com:443/", "https://a@netsurferbrowser.com/", "https://netsurferbrowser.com@evil.com/", "https://netsurferbrowser.com\\\\@evil.com/", "javascript:1", "")) assertNull(u, file(link("A", u)))
        for (t in listOf("", "  ", "x".repeat(41), "a\\u202eb", "a\\nb", "a\\u200bb")) assertNull(t, file(link(t, ok)))
        assertNull(file(link("A", ok, ",\"el\":\"\"")))
        assertEquals(8, file(*Array(12) { link("A", "$ok$it") })!!.size)
        for (s in listOf("", "<html>", "[]", "{}", "{\"links\":{}}", "{\"links\":[1,null]}", "{\"links\":[${link("A", ok)}]}" + " ".repeat(StartLink.LIMIT))) assertNull(StartLink.parse(s))
    }

    @Test fun cipherSeal() {
        for (u in listOf("https://a.gr/.well-known/openpgpkey/hu/x?l=a", "https://openpgpkey.a.gr/.well-known/openpgpkey/a.gr/hu/x")) assertTrue(KeyDirectory.allowed(java.net.URL(u)))
        for (u in listOf("http://a.gr/.well-known/openpgpkey/hu/x", "https://a.gr:8443/.well-known/openpgpkey/hu/x", "https://u@a.gr/.well-known/openpgpkey/hu/x", "https://a.gr/x")) assertFalse(u, KeyDirectory.allowed(java.net.URL(u)))
        assertEquals("a\"b\nγ", SealActivity.textFrom("\"a\\\"b\\n\\u03b3\"")); for (s in listOf(null, "null", "1", "{}", "")) assertEquals("", SealActivity.textFrom(s))
    }

    @Test fun patterns() {
        fun m(p: String, u: String) = Filters.glob(p, u, u.indexOf("://") + 3)
        for ((p, u) in listOf("||a.gr^" to "https://x.a.gr/", "||a.gr^" to "https://a.gr", "/ad/*.js" to "https://b.gr/ad/1/x.js?q", "|https://a" to "https://a.gr/", ".gif|" to "https://a.gr/x.gif", "||a.gr/x*y^" to "https://a.gr/xzzyy", "^ad^" to "https://a.gr/ad", "&b=" to "https://a.gr/?a&b=1", "||a.gr/*.gif|" to "https://a.gr/a.gif.gif")) assertTrue("$p $u", m(p, u))
        for ((p, u) in listOf("||a.gr^" to "https://ba.gr/", "||a.gr^" to "https://b.gr/a.gr/", "||a.gr^" to "https://a.gr.com/", ".gif|" to "https://a.gr/x.gif?1", "|a.gr" to "https://a.gr/", "^ad^" to "https://a.gr/ad-x", "||a.gr/x*y^" to "https://a.gr/xzzyb")) assertFalse("$p $u", m(p, u))
    }

    private val filters by lazy { Filters(java.io.File("src/main/assets/lists.txt").readBytes()) }

    @Test fun lists() {
        val s = setOf(Filters.Kind.SCRIPT)
        assertEquals(Filters.Answer.BLOCK, filters.check("https://securepubads.g.doubleclick.net/tag/js/gpt.js", "https://in.gr/", s))
        assertEquals(Filters.Answer.BLOCK, filters.check("https://www.googletagmanager.com/gtm.js?id=1", "https://in.gr/", s))
        assertEquals(Filters.Answer.NONE, filters.check("https://in.gr/site.js", "https://in.gr/", s))
        val h = filters.Hiding("https://www.in.gr/")
        assertEquals(listOf(".adsbygoogle-wrapper"), h.names(listOf(".adsbygoogle-wrapper", ".content"))); assertTrue(h.always.size > 300)
        assertTrue("#cm_cr-rvw_summary-ads" in filters.Hiding("https://www.amazon.de/").always); assertFalse("#cm_cr-rvw_summary-ads" in h.always)
    }

    /** With NETSURFER_URLS set to a file of "kind, page, address" lines it writes what the lists say, to compare it with another program. */
    @Test fun compare() {
        val file = java.io.File(System.getenv("NETSURFER_URLS") ?: return)
        filters; val begin = System.nanoTime(); var n = 0
        java.io.File(file.path + ".out").writeText(file.readLines().joinToString("\n") { l -> n++; val (k, p, u) = l.split('\t'); filters.check(u, p, setOf(Filters.Kind.entries.first { it.word == k })).name })
        println("${(System.nanoTime() - begin) / 1000 / n} microseconds each")
    }
}
