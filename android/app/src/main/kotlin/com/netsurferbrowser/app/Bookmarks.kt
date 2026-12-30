package com.netsurferbrowser.app

import java.nio.ByteBuffer
import java.nio.charset.Charset
import java.nio.charset.CodingErrorAction

/** One entry of a NetSurfer bookmark file. Nesting is by level (1 to 9), as in the original. */
data class Bookmark(val level: Int = 1, val title: String = "", val url: String = "", val comment: String = "", val data: String = "") {
    val isFolder get() = url.equals(FOLDER, true)
    val isSeparator get() = url.equals(SEPARATOR, true)

    companion object {
        const val FOLDER = "<folder>"
        const val SEPARATOR = "<separator>"
    }
}

object Bookmarks {
    const val MAX_LEVEL = 9

    /** Old files are Windows-1253, new ones UTF-8. */
    fun decode(bytes: ByteArray): String = try {
        Charsets.UTF_8.newDecoder().onMalformedInput(CodingErrorAction.REPORT).decode(ByteBuffer.wrap(bytes)).toString().removePrefix("\uFEFF")
    } catch (_: java.nio.charset.CharacterCodingException) { String(bytes, Charset.forName("windows-1253")) }

    /** Reads a .csr file of any NetSurfer, or the HTML file that every other browser exports. */
    fun read(text: String): List<Bookmark> {
        if (Regex("(?m)^\\s*format=ndf3", RegexOption.IGNORE_CASE).containsMatchIn(text)) return readCsr(text)
        if (Regex("<dl|<a\\s", RegexOption.IGNORE_CASE).containsMatchIn(text)) return readHtml(text)
        throw IllegalArgumentException("Not a bookmark file")
    }

    fun readCsr(text: String): List<Bookmark> {
        val list = mutableListOf<Bookmark>()
        for (raw in text.lineSequence()) {
            val line = raw.trim()
            val eq = line.indexOf('=')
            if (eq <= 0) continue
            val value = line.substring(eq + 1).trim()
            val key = line.substring(0, eq).lowercase()
            if (key == "lev") { list += Bookmark(value.firstOrNull()?.digitToIntOrNull() ?: 1); continue }
            val b = list.lastOrNull() ?: continue
            list[list.lastIndex] = when (key) {
                "ttl" -> b.copy(title = value)
                "url" -> b.copy(url = value)
                "com" -> b.copy(comment = value)
                "dat" -> b.copy(data = value)
                else -> b
            }
        }
        return normalize(list.filter { it.url.isNotEmpty() || it.title.isNotEmpty() })
    }

    fun writeCsr(items: List<Bookmark>): String = buildString {
        append("CyberStar NetSurfer Browser <User Bookmarks for Default>\r\nformat=ndf3\r\nparam=\r\ntag=\r\n\r\n")
        fun field(k: String, v: String) { append(k).append('=').append(v.replace(Regex("[\\r\\n]+"), " ").trim()).append("\r\n") }
        for (b in items) {
            field("lev", b.level.coerceIn(1, MAX_LEVEL).toString())
            field("ttl", b.title); field("url", b.url)
            if (b.comment.isNotEmpty()) field("com", b.comment)
            if (b.data.isNotEmpty()) field("dat", b.data)
        }
    }

    private val token = Regex("<h3[^>]*>(.*?)</h3>|<a\\s([^>]*)>(.*?)</a>|(<dl)|(</dl)|(<hr)|<dd>([^<]*)", setOf(RegexOption.IGNORE_CASE, RegexOption.DOT_MATCHES_ALL))
    private val href = Regex("href\\s*=\\s*\"([^\"]*)\"", RegexOption.IGNORE_CASE)

    fun readHtml(html: String): List<Bookmark> {
        val list = mutableListOf<Bookmark>()
        var depth = 0
        for (m in token.findAll(html)) {
            val g = m.groups
            val level = depth.coerceIn(1, MAX_LEVEL)
            when {
                g[4] != null -> depth++
                g[5] != null -> depth = maxOf(0, depth - 1)
                g[6] != null -> list += Bookmark(level, url = Bookmark.SEPARATOR)
                g[1] != null -> list += Bookmark(level, plain(g[1]!!.value), Bookmark.FOLDER)
                g[7] != null -> if (list.isNotEmpty()) list[list.lastIndex] = list.last().copy(comment = plain(g[7]!!.value))
                else -> {
                    val url = unescape(href.find(g[2]!!.value)?.groupValues?.get(1) ?: "")
                    if (Address.isWeb(url)) list += Bookmark(level, plain(g[3]!!.value), url)
                }
            }
        }
        return normalize(list)
    }

    fun writeHtml(items: List<Bookmark>, title: String): String = buildString {
        append("<!DOCTYPE NETSCAPE-Bookmark-file-1>\n<META HTTP-EQUIV=\"Content-Type\" CONTENT=\"text/html; charset=UTF-8\">\n")
        append("<TITLE>${escape(title)}</TITLE>\n<H1>${escape(title)}</H1>\n<DL><p>\n")
        var level = 1
        for (b in items) {
            while (level > b.level) { append("</DL><p>\n"); level-- }
            when {
                b.isFolder -> append("<DT><H3>${escape(b.title)}</H3>\n")
                b.isSeparator -> append("<HR>\n")
                else -> append("<DT><A HREF=\"${escape(b.url)}\">${escape(b.title)}</A>\n")
            }
            if (b.comment.isNotEmpty() && !b.isSeparator) append("<DD>${escape(b.comment)}\n")
            if (b.isFolder) { append("<DL><p>\n"); level = b.level + 1 }
        }
        while (level > 1) { append("</DL><p>\n"); level-- }
        append("</DL><p>\n")
    }

    /** An entry can only be one deeper than a folder just above it. */
    fun normalize(items: List<Bookmark>): List<Bookmark> {
        var max = 1
        return items.map { b ->
            b.copy(level = b.level.coerceIn(1, max)).also { max = minOf(MAX_LEVEL, if (it.isFolder) it.level + 1 else it.level) }
        }
    }

    /** The index after the last entry inside the folder at [folder], or the end of the list for -1. */
    fun end(items: List<Bookmark>, folder: Int): Int {
        if (folder < 0) return items.size
        var i = folder + 1
        while (i < items.size && items[i].level > items[folder].level) i++
        return i
    }

    /** The indexes of the entries directly inside a folder; -1 is the top. */
    fun children(items: List<Bookmark>, folder: Int): List<Int> {
        val level = if (folder < 0) 1 else items[folder].level + 1
        return (folder + 1 until end(items, folder)).filter { items[it].level == level }
    }

    /** The folder that holds the entry at [index], or -1. */
    fun parent(items: List<Bookmark>, index: Int): Int =
        (index - 1 downTo 0).firstOrNull { items[it].isFolder && items[it].level < items[index].level } ?: -1

    fun add(items: List<Bookmark>, folder: Int, b: Bookmark): List<Bookmark> {
        val level = if (folder < 0) 1 else minOf(MAX_LEVEL, items[folder].level + 1)
        return normalize(items.toMutableList().apply { add(end(items, folder), b.copy(level = level)) })
    }

    /** Removes an entry, and with a folder everything in it. */
    fun remove(items: List<Bookmark>, index: Int): List<Bookmark> =
        normalize(items.take(index) + items.drop(if (items[index].isFolder) end(items, index) else index + 1))

    /** Adds the entries of [other] whose address is not here yet. Folders come along only when something new is in them. */
    fun merge(items: List<Bookmark>, other: List<Bookmark>): List<Bookmark> {
        val known = items.map { it.url.trimEnd('/') }.toMutableSet()
        val keep = other.map { !it.isFolder && !it.isSeparator && known.add(it.url.trimEnd('/')) }
        val new = other.filterIndexed { i, b -> if (b.isFolder) (i + 1 until end(other, i)).any { keep[it] } else keep[i] }
        return normalize(items + new)
    }

    fun escape(s: String) = s.replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;").replace("\"", "&quot;").replace("'", "&#39;")
    private val entity = Regex("&(#x[0-9a-f]{1,6}|#\\d{1,7}|amp|lt|gt|quot|apos|nbsp);", RegexOption.IGNORE_CASE)
    private fun unescape(s: String) = entity.replace(s) {
        val e = it.groupValues[1].lowercase()
        when (e) {
            "amp" -> "&"; "lt" -> "<"; "gt" -> ">"; "quot" -> "\""; "apos" -> "'"; "nbsp" -> " "
            else -> {
                val n = if (e.startsWith("#x")) e.drop(2).toInt(16) else e.drop(1).toInt()
                if (n in 1..0x10FFFF && n !in 0xD800..0xDFFF) String(Character.toChars(n)) else ""
            }
        }
    }
    private fun plain(s: String) = unescape(s.replace(Regex("<[^>]+>"), "")).replace(Regex("[\\r\\n]+"), " ").trim()
}
