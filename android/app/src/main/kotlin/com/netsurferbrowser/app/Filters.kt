package com.netsurferbrowser.app

import java.util.regex.Pattern

/**
 * The filters of EasyList and EasyPrivacy, in the order that lists.mjs gives them. They stay bytes in memory, and each request looks only at those that share a word with its address.
 */
class Filters(private val data: ByteArray) {
    enum class Kind(val word: String) {
        SCRIPT("script"), IMAGE("image"), STYLE("stylesheet"), XHR("xmlhttprequest"), FRAME("subdocument"), FONT("font"), MEDIA("media"), OBJECT("object"), PING("ping"), OTHER("other"),
    }
    enum class Answer { BLOCK, ALLOW, NONE }

    private val lines: IntArray
    private val network: IntRange
    private val hosts: IntRange
    private val simple = HashSet<String>()
    private val base = ArrayList<String>()

    init {
        var n = 1
        for (b in data) if (b == NL) n++
        lines = IntArray(n + 1)
        n = 1
        for (i in data.indices) if (data[i] == NL) lines[n++] = i + 1
        lines[n] = data.size + 1
        var at = 0
        fun next(name: String): Int { val from = at; while (text(at) != name) at++; at++; return from }
        next("[network]")
        network = next("[simple]") until at - 1
        for (i in next("[base]") until at - 1) simple += text(i)
        for (i in next("[hosts]") until at - 1) base += text(i)
        hosts = next("[end]") until at - 1
    }

    private fun text(line: Int) = String(data, lines[line], lines[line + 1] - 1 - lines[line])

    /** Compares the first field of a line with a word. */
    private fun compare(line: Int, word: String): Int {
        var p = lines[line]
        for (c in word) {
            val b = if (p < data.size) data[p].toInt() and 255 else 0
            if (b == TAB.toInt() || b == NL.toInt() || b != c.code) return (if (b == TAB.toInt() || b == NL.toInt()) -1 else b) - c.code
            p++
        }
        return if (data[p] == TAB || data[p] == NL) 0 else 1
    }

    private fun first(range: IntRange, word: String): Int {
        var low = range.first
        var high = range.last + 1
        while (low < high) { val mid = (low + high) ushr 1; if (compare(mid, word) < 0) low = mid + 1 else high = mid }
        return low
    }

    // ---- Requests ----

    /** [page] is the address of the page, or of the frame in it, that asks. [kinds] is what the request can be. */
    fun check(url: String, page: String, kinds: Set<Kind>): Answer {
        if (url.length > 8000) return check(url.take(8000), page, kinds)
        var block = false
        each(url) { exception, pattern, options, lower, start ->
            if (!exception && block) return@each
            if (!matches(pattern, lower, url, start, options) || !fits(options, url, page, kinds)) return@each
            if (exception) return Answer.ALLOW
            block = true
        }
        return if (block) Answer.BLOCK else Answer.NONE
    }

    /** What the lists leave alone in a page: "document", "elemhide" or "generichide". */
    fun pardons(page: String): Set<String> {
        val out = HashSet<String>()
        each(page) { exception, pattern, options, lower, start ->
            val given = options.filter { it in PAGE }
            if (exception && given.isNotEmpty() && matches(pattern, lower, page, start, options) && fits(options.filter { it !in PAGE }, page, page, null)) out += given
        }
        return out
    }

    /** Runs over the filters that may match an address. */
    private inline fun each(url: String, run: (Boolean, String, List<String>, String, Int) -> Unit) {
        val lower = url.lowercase()
        val start = lower.indexOf("://") + 3
        val words = HashSet<String>().apply { add("") }
        var from = -1
        for (i in 0..lower.length) {
            val inside = i < lower.length && lower[i].let { it in 'a'..'z' || it in '0'..'9' || it == '%' }
            if (inside) { if (from < 0) from = i } else if (from >= 0) { words += lower.substring(from, i); from = -1 }
        }
        for (word in words) {
            var i = first(network, word)
            while (i <= network.last && compare(i, word) == 0) {
                val begin = lines[i] + word.length + 1
                val full = String(data, begin, lines[i + 1] - 1 - begin)
                i++
                val exception = full.startsWith("@@")
                val regex = full.startsWith("/") || full.startsWith("@@/")
                // A dollar sign may also belong to the address. The options begin after the last one.
                val dollar = full.lastIndexOf('$').let { if (it >= 0 && full.getOrNull(it + 1).let { c -> c != null && (c in 'a'..'z' || c == '~') }) it else full.length }
                val pattern = full.substring(if (exception) 2 else 0, dollar)
                if (regex && pattern.length > 1 && pattern.endsWith("/") && word.isNotEmpty()) continue
                run(exception, pattern, if (dollar == full.length) emptyList() else full.substring(dollar + 1).split(','), lower, start)
            }
        }
    }

    private fun fits(options: List<String>, url: String, page: String, kinds: Set<Kind>?): Boolean {
        if (options.isEmpty()) return true
        var wanted: HashSet<String>? = null
        var refused: HashSet<String>? = null
        for (o in options) when {
            o == "third-party" -> if (!third(url, page)) return false
            o == "~third-party" -> if (third(url, page)) return false
            o == "match-case" -> {}
            o.startsWith("domain=") -> if (!domains(o.substring(7), Address.host(page).lowercase())) return false
            o.startsWith("~") -> (refused ?: HashSet<String>().also { refused = it }) += o.substring(1)
            else -> (wanted ?: HashSet<String>().also { wanted = it }) += o
        }
        if (kinds == null) return true
        return kinds.any { k -> wanted?.contains(k.word) ?: (refused?.contains(k.word) != true) }
    }

    private fun third(url: String, page: String) = Address.site(Address.host(url).lowercase()) != Address.site(Address.host(page).lowercase())

    /** The longest name that fits decides: "a.com|~b.a.com". */
    private fun domains(list: String, host: String): Boolean {
        var best = -1
        var yes = true
        var anyYes = false
        for (d in list.split('|')) {
            val not = d.startsWith("~")
            val name = if (not) d.substring(1) else d
            if (!not) anyYes = true
            if (name.length > best && under(host, name)) { best = name.length; yes = !not }
        }
        return if (best < 0) !anyYes else yes
    }

    private fun under(host: String, name: String): Boolean {
        if (name.endsWith(".*")) return names(host).any { it == name }
        return host == name || host.endsWith(name) && host[host.length - name.length - 1] == '.'
    }

    /** A host and those above it, also in the form "amazon.*", which stands for the site in every country. */
    private fun names(host: String): List<String> {
        val site = Address.site(host)
        val label = site.substringBefore('.')
        return Trackers.parents(host).toList().ifEmpty { listOf(host) } + (if (site.contains('.')) listOf("$label.*") else emptyList())
    }

    private val expressions = java.util.concurrent.ConcurrentHashMap<String, Pattern>()

    private fun matches(pattern: String, lower: String, url: String, start: Int, options: List<String>): Boolean {
        val exact = "match-case" in options
        if (pattern.length > 1 && pattern[0] == '/' && pattern.endsWith("/"))
            return expressions.getOrPut(pattern) { runCatching { Pattern.compile(pattern.substring(1, pattern.length - 1), if (exact) 0 else Pattern.CASE_INSENSITIVE) }.getOrDefault(NEVER) }.matcher(url).find()
        return glob(if (exact) pattern else pattern.lowercase(), if (exact) url else lower, start)
    }

    companion object {
        private const val NL = '\n'.code.toByte()
        private const val TAB = '\t'.code.toByte()
        private val PAGE = setOf("document", "elemhide", "generichide")
        private val NEVER = Pattern.compile("(?!)")

        /** The patterns of the lists: "*" is anything, "^" a separator or the end, "||" the begin of a name in the host, "|" an end of the address. [start] is where the host begins. */
        fun glob(pattern: String, url: String, start: Int): Boolean {
            var p = 0
            val host = pattern.startsWith("||")
            val fixed = !host && pattern.startsWith("|")
            if (host) p = 2 else if (fixed) p = 1
            val ends = pattern.length > p && pattern.endsWith("|")
            val end = if (ends) pattern.length - 1 else pattern.length
            if (host) {
                var at = start
                val stop = url.indexOfAny(charArrayOf('/', '?', '#'), start).let { if (it < 0) url.length else it }
                while (at in start..stop) {
                    if (from(pattern, p, end, ends, url, at)) return true
                    at = url.indexOf('.', at) + 1
                    if (at == 0) return false
                }
                return false
            }
            if (fixed) return from(pattern, p, end, ends, url, 0)
            return anywhere(pattern, p, end, ends, url, 0)
        }

        private fun anywhere(pattern: String, p: Int, end: Int, ends: Boolean, url: String, at: Int): Boolean {
            if (p == end) return true
            val c = pattern[p]
            var u = at
            while (u <= url.length) {
                if (c != '^' && c != '*') { u = url.indexOf(c, u); if (u < 0) return false }
                if (from(pattern, p, end, ends, url, u)) return true
                u++
            }
            return false
        }

        private fun from(pattern: String, begin: Int, end: Int, ends: Boolean, url: String, at: Int): Boolean {
            var p = begin
            var u = at
            var star = -1
            var back = 0
            while (true) {
                val ok = if (p == end) { if (!ends || u >= url.length) return true; false }
                else when (val c = pattern[p]) {
                    '*' -> { star = ++p; back = u; if (p == end && !ends) return true; continue }
                    '^' -> if (u == url.length) { p++; continue } else separates(url[u])
                    else -> u < url.length && url[u] == c
                }
                if (ok) { p++; u++; continue }
                if (star < 0 || back >= url.length) return false
                p = star
                u = ++back
            }
        }

        private fun separates(c: Char) = !(c in 'a'..'z' || c in 'A'..'Z' || c in '0'..'9' || c == '_' || c == '-' || c == '.' || c == '%' || c.code > 127)

        /** The engine does not say what a request is for, so this tells it from the address and the headers. */
        fun kinds(url: String, method: String, headers: Map<String, String>): Set<Kind> {
            fun header(name: String) = headers.entries.firstOrNull { it.key.equals(name, true) }?.value ?: ""
            when (header("Sec-Fetch-Dest")) {
                "script", "worker", "sharedworker", "serviceworker" -> return setOf(Kind.SCRIPT); "image" -> return setOf(Kind.IMAGE); "style" -> return setOf(Kind.STYLE); "iframe", "frame" -> return setOf(Kind.FRAME)
                "font" -> return setOf(Kind.FONT); "audio", "video", "track" -> return setOf(Kind.MEDIA); "object", "embed" -> return setOf(Kind.OBJECT); "empty" -> return setOf(Kind.XHR, Kind.PING)
            }
            val accept = header("Accept")
            if (accept.startsWith("text/html")) return setOf(Kind.FRAME)
            if (accept.startsWith("text/css")) return setOf(Kind.STYLE)
            if (accept.startsWith("image/")) return setOf(Kind.IMAGE)
            if (method != "GET") return setOf(Kind.XHR, Kind.PING)
            if (accept.isNotEmpty() && accept != "*/*") return setOf(Kind.XHR)
            return when (url.substringBefore('?').substringBefore('#').substringAfterLast('/').substringAfterLast('.', "").lowercase()) {
                "js", "mjs" -> setOf(Kind.SCRIPT)
                "css" -> setOf(Kind.STYLE)
                "woff", "woff2", "ttf", "otf", "eot" -> setOf(Kind.FONT)
                "mp4", "webm", "mp3", "m4a", "ogg", "aac", "wav", "mov" -> setOf(Kind.MEDIA, Kind.XHR)
                "png", "jpg", "jpeg", "gif", "webp", "avif", "svg", "ico" -> setOf(Kind.IMAGE)
                "json", "m3u8", "mpd", "ts", "m4s" -> setOf(Kind.XHR)
                else -> if (header("Origin").isNotEmpty()) setOf(Kind.XHR, Kind.SCRIPT, Kind.FONT) else setOf(Kind.SCRIPT, Kind.XHR)
            }
        }
    }

    // ---- Empty places and the site's own advertisements ----

    /** What to hide in a page: [always] holds the rules, and [names] those of the words that the page uses. */
    inner class Hiding(page: String) {
        val pardoned = pardons(page)
        private val generic = "generichide" !in pardoned
        val nothing = "document" in pardoned || "elemhide" in pardoned
        private val yes = LinkedHashSet<String>()
        private val no = HashSet<String>()

        init {
            if (!nothing) for (name in names(Address.host(page).lowercase())) {
                val i = first(hosts, name)
                if (i <= hosts.last && compare(i, name) == 0) for (rule in text(i).split('\t').drop(1)) (if (rule[0] == '+') yes else no) += rule.substring(1)
            }
        }

        val always: List<String> get() = if (nothing) emptyList() else (if (generic) yes + base else yes).filter { it !in no }
        fun names(words: Iterable<String>): List<String> = if (nothing || !generic) emptyList() else words.filter { it in simple && it !in no }
    }
}
