package com.netsurferbrowser.app

import java.net.URLDecoder
import java.util.Base64

/** Addresses without the codes that follow a person from site to site, and links that pass through a tracking address first. The same rules as links.ts of the version for computers. */
object Links {
    private val codes = ("fbclid gclid gclsrc dclid gbraid wbraid gad_source gad_campaignid srsltid msclkid yclid ysclid twclid ttclid igshid igsh li_fat_id epik mc_cid mc_eid _hsenc _hsmi __hssc __hstc __hsfp hsctatracking " +
        "vero_id vero_conv mkt_tok oly_anon_id oly_enc_id ml_subscriber ml_subscriber_hash _openstat rb_clickid wickedid dm_i").split(' ').toSet()
    private fun isCode(name: String) = name.lowercase().let { it.startsWith("utm_") || it in codes }

    /** The same address without tracking codes. Everything else stays as it was written. */
    fun clean(url: String): String {
        val end = url.indexOf('#').let { if (it < 0) url.length else it }
        val ask = url.indexOf('?')
        if (!Address.isWeb(url) || ask < 0 || ask > end) return url
        val all = url.substring(ask + 1, end).split('&')
        val left = all.filterNot { isCode(it.substringBefore('=')) }
        return if (left.size == all.size) url else url.take(ask) + (if (left.isEmpty()) "" else "?" + left.joinToString("&")) + url.substring(end)
    }

    /** Host and path of pages that only pass a visitor on, and where they keep the real address. */
    private val passing = listOf(
        "www\\.google\\.(com?\\.)?[a-z]{2,3}/url" to "url q", "lm?\\.(facebook|messenger)\\.com/l\\.php" to "u", "l\\.(instagram|threads)\\.com/" to "u", "www\\.youtube\\.com/redirect" to "q",
        "out\\.reddit\\.com/.*" to "url", "t\\.umblr\\.com/redirect" to "z", "duckduckgo\\.com/l/" to "uddg", "steamcommunity\\.com/linkfilter/?" to "u url", "(www\\.)?vk\\.com/away\\.php" to "to",
        "www\\.linkedin\\.com/(redir/redirect|safety/go)/?" to "url", "slack-redir\\.net/link" to "url", "exit\\.sc/" to "url", "www\\.bing\\.com/ck/a" to "u",
        "(www\\.)?googleadservices\\.com/pagead/aclk" to "adurl", "adclick\\.g\\.doubleclick\\.net/(pcs|aclk).*" to "adurl",
    ).map { (where, names) -> Regex(where) to names.split(' ') }

    fun skip(url: String): String {
        var now = url
        repeat(3) {
            val host = Address.host(now).lowercase().ifEmpty { return now }
            val rest = now.substringAfter("://").substringBefore('#')
            val path = "/" + rest.substringBefore('?').substringAfter('/', "")
            val names = passing.firstOrNull { it.first.matches(host + path) }?.second ?: return now
            val has = rest.substringAfter('?', "").split('&').associate { it.substringBefore('=') to it.substringAfter('=', "") }
            val value = names.firstNotNullOfOrNull { has[it]?.ifEmpty { null } } ?: return now
            val to = runCatching {
                val text = URLDecoder.decode(value, "UTF-8")
                if (host != "www.bing.com") text else if (Regex("a1[\\w-]+").matches(text)) String(Base64.getUrlDecoder().decode(text.drop(2))) else ""
            }.getOrDefault("")
            val next = Address.host(to).lowercase()
            if (next.isEmpty() || next == host || to.any { it <= ' ' }) return now
            now = to
        }
        return now
    }
}
