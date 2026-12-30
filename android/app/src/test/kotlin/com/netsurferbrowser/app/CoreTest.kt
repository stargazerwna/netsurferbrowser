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
            val html = made.page(marks, visits)
            assertFalse("<script" in html || "javascript:" in html || "\"onclick" in html || "<b>Τ" in html)
            System.getenv("NETSURFER_SHOTS")?.let { java.io.File(it, t.name + ".html").writeText(html); java.io.File(it, "Private.html").writeText(made.privatePage()) }
        }
    }
}
