package com.netsurferbrowser.app

import java.net.URI
import java.net.URLEncoder

class SearchEngine(val name: String, private val queryUrl: String) {
    fun query(text: String) = queryUrl + encode(text)

    companion object {
        val all = listOf(
            SearchEngine("Startpage", "https://www.startpage.com/sp/search?query="),
            SearchEngine("Google", "https://www.google.com/search?q="),
            SearchEngine("DuckDuckGo", "https://duckduckgo.com/?q="),
            SearchEngine("Bing", "https://www.bing.com/search?q="),
            SearchEngine("Yahoo", "https://search.yahoo.com/search?p="),
            SearchEngine("Wikipedia", "https://en.wikipedia.org/w/index.php?search="),
        )
        fun byName(name: String?) = all.firstOrNull { it.name == name } ?: all[0]
    }
}

fun encode(s: String): String = URLEncoder.encode(s, "UTF-8").replace("+", "%20")

/** What the text in the Location box means. [canFallBack]: the user typed no scheme, so https was assumed. */
data class Target(val url: String?, val search: String? = null, val canFallBack: Boolean = false)

/** The same rules as AddressResolver.cs of the Windows version, without Windows paths and nic: commands. */
object Address {
    const val INTERNAL_HOST = "netsurfer.internal"
    const val START = "https://$INTERNAL_HOST/start"

    private val scheme = Regex("^([a-z][a-z0-9+.\\-]*):", RegexOption.IGNORE_CASE)
    private val hostLike = Regex("^(\\[[0-9a-f:.]+]|[^\\s/?#:]+)(:\\d{1,5})?([/?#]\\S*)?$", RegexOption.IGNORE_CASE)
    private val openable = setOf("http", "https", "mailto", "tel")

    fun resolve(input: String): Target {
        val text = input.trim()
        if (text.isEmpty() || text.equals("netsurfer:start", true) || text.equals("netsurfer:", true)) return Target(START)
        if (text[0] == '?') return Target(null, text.drop(1).trim())
        val host = hostLike.find(text)?.groupValues?.get(1)
        val isHost = host != null && isHost(host)
        scheme.find(text)?.let {
            if (it.groupValues[1].lowercase() in openable) return if (text.any(Char::isWhitespace)) Target(null, text) else Target(text)
            // "localhost:8080" looks like a scheme but isn't. Anything else, such as javascript:, is searched for.
            if (!isHost) return Target(null, text)
        }
        if (!isHost) return Target(null, text)
        val local = isLocal(host!!)
        return Target((if (local) "http://" else "https://") + text, canFallBack = !local)
    }

    private fun octets(h: String) = h.split('.').takeIf { p -> p.size == 4 && p.all { it.length in 1..3 && it.all { c -> c in '0'..'9' } && it.toInt() < 256 } }?.map { it.toInt() }

    private fun isHost(h: String): Boolean {
        if (h.equals("localhost", true)) return true
        if (h[0] == '[') return h.count { it == ':' } >= 2
        if (h.any { !(it.isLetterOrDigit() || it == '.' || it == '-' || it == '_') } || ".." in h || h[0] == '.') return false
        if (h.all { it in '0'..'9' || it == '.' }) return octets(h) != null
        val tld = h.trimEnd('.').substringAfterLast('.', "")
        return tld.length >= 2 && !tld.all { it in '0'..'9' }
    }

    private fun isLocal(h: String): Boolean {
        if (h.equals("localhost", true) || h.endsWith(".localhost", true) || h == "[::1]") return true
        val b = octets(h) ?: return false
        return b[0] == 127 || b[0] == 10 || (b[0] == 192 && b[1] == 168) || (b[0] == 172 && b[1] in 16..31)
    }

    /** At home or at work, where sites seldom have a certificate. */
    fun isNear(h: String) = isLocal(h) || octets(h)?.let { it[0] == 169 && it[1] == 254 } == true || h.startsWith("[") && Regex("^\\[(::1]|f([cd][0-9a-f]{2}|e[89ab][0-9a-f]):)", RegexOption.IGNORE_CASE).containsMatchIn(h) ||
        h.none { it == '.' || it == ':' } || Regex("\\.(local|lan|home|internal|home\\.arpa)$", RegexOption.IGNORE_CASE).containsMatchIn(h)

    private val shared = setOf("co", "com", "org", "net", "gov", "edu", "ac", "gr")
    /** The registered name of a host, near enough without the list of all public suffixes. */
    fun site(host: String): String {
        val p = host.split('.')
        if (octets(host) != null) return host
        return p.takeLast(if (p.size > 2 && p.last().length == 2 && p[p.size - 2] in shared) 3 else 2).joinToString(".")
    }

    /** Cookies of other sites are blocked. Downloads from Google Drive and the sign-in of Microsoft's offices fail without them, so these pages are spared. */
    fun needsCookies(url: String): Boolean {
        val h = host(url).lowercase()
        return url.startsWith("https://", true) && (h == "drive.google.com" || h == "docs.google.com" || listOf("live.com", "microsoft.com", "office.com", "office365.com", "outlook.com", "sharepoint.com").any { h == it || h.endsWith(".$it") })
    }

    fun host(url: String?): String {
        if (url == null || !isWeb(url)) return ""
        return try { URI(url).host } catch (_: Exception) { null }
            // Addresses with characters that java.net.URI refuses. The user name part must not pass as the host.
            ?: url.substringAfter("://").substringBefore('/').substringBefore('?').substringBefore('#').substringBefore('\\').substringAfterLast('@').substringBefore(':')
    }

    fun isWeb(url: String?) = url != null && (url.startsWith("https://", true) || url.startsWith("http://", true))
    fun isInternal(url: String?) = url != null && url.startsWith("https://$INTERNAL_HOST/")
    fun display(url: String) = if (isInternal(url)) "" else url
    /** What fits on a phone: the site, without the "www." */
    fun short(url: String) = if (isInternal(url)) "" else host(url).removePrefix("www.").ifEmpty { url }

    fun translate(url: String, to: String) = "https://translate.google.com/translate?sl=auto&tl=$to&u=${encode(url)}"
}
