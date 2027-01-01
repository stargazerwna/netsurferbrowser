package com.netsurferbrowser.app

/** Companies that follow people from site to site. Their own sites still work: only requests from other sites are blocked. Used next to the lists of Filters. */
object Trackers {
    private val hosts = setOf(
        "2mdn.net", "2o7.net", "33across.com", "adform.net", "adnxs.com", "adroll.com", "adsafeprotected.com", "adsrvr.org", "adsymptotic.com",
        "adtechus.com", "advertising.com", "agkn.com", "amazon-adsystem.com", "amplitude.com", "app-measurement.com", "bidswitch.net", "bluekai.com",
        "branch.io", "casalemedia.com", "chartbeat.com", "chartbeat.net", "clarity.ms", "contextweb.com", "crazyegg.com", "criteo.com", "criteo.net",
        "crwdcntrl.net", "demdex.net", "dotomi.com", "doubleclick.net", "doubleverify.com", "everesttech.net", "exelator.com", "eyeota.net",
        "fullstory.com", "google-analytics.com", "googleadservices.com", "googlesyndication.com", "gemius.pl", "heapanalytics.com", "hotjar.com",
        "hotjar.io", "id5-sync.com", "krxd.net", "lijit.com", "liveramp.com", "mathtag.com", "mixpanel.com", "moatads.com", "mookie1.com",
        "mouseflow.com", "nr-data.net", "omtrdc.net", "openx.net", "outbrain.com", "pubmatic.com", "quantserve.com", "quantcount.com",
        "rfihub.com", "rlcdn.com", "rubiconproject.com", "scorecardresearch.com", "segment.io", "serving-sys.com", "sharethrough.com",
        "simpli.fi", "sitescout.com", "smartadserver.com", "taboola.com", "tapad.com", "teads.tv", "tribalfusion.com", "turn.com", "yieldmo.com",
        "zemanta.com", "zeotap.com", "connect.facebook.net", "analytics.tiktok.com", "analytics.twitter.com", "ads-twitter.com", "bat.bing.com",
        "px.ads.linkedin.com", "snap.licdn.com", "ct.pinterest.com", "tr.snapchat.com", "mc.yandex.ru", "ads.yahoo.com", "analytics.yahoo.com",
    )

    fun blocks(url: String, page: String?): Boolean {
        val host = Address.host(url).lowercase()
        val hit = parents(host).firstOrNull { it in hosts } ?: return false
        val from = Address.host(page).lowercase()
        return from != hit && !from.endsWith(".$hit") && Address.site(from) != Address.site(host)
    }

    /** The host and the names above it, without the last one. */
    fun parents(host: String) = generateSequence(host) { h -> h.substringAfter('.', "").takeIf { '.' in it } }
}
