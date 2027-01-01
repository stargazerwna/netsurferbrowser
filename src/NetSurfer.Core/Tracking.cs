using System.Text;

namespace NetSurfer.Core;

/// <summary>Companies that follow people from site to site. Their own sites still work: only requests from other sites are blocked. NetSurfer for Android has the same list.</summary>
public static class Trackers
{
    public static readonly IReadOnlySet<string> Hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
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
    };

    /// <summary>Whether a request for an address, made by a page, goes to a tracker of another site.</summary>
    public static bool Blocks(string url, string page)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || AddressResolver.ParentIn(u.Host, Hosts) is not { } hit) return false;
        return !Uri.TryCreate(page, UriKind.Absolute, out var p) || AddressResolver.ParentIn(p.Host, [hit]) == null && Site(p.Host) != Site(u.Host);
    }

    static string Site(string host) => string.Join('.', host.ToLowerInvariant().Split('.').TakeLast(2));
}

/// <summary>Takes out of a web address what only serves to follow the visitor.</summary>
public static partial class CleanLinks
{
    [System.Text.RegularExpressions.GeneratedRegex(@"^www\.google\.(com?\.)?[a-z]{2,3}$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex GoogleHost();

    static readonly HashSet<string> Codes = new(StringComparer.OrdinalIgnoreCase)
    {
        "fbclid", "gclid", "gclsrc", "dclid", "gbraid", "wbraid", "gad_source", "gad_campaignid", "srsltid", "msclkid", "twclid", "ttclid", "yclid", "ysclid", "igshid", "igsh", "li_fat_id",
        "epik", "mc_cid", "mc_eid", "mkt_tok", "vero_id", "vero_conv", "oly_anon_id", "oly_enc_id", "_hsenc", "_hsmi", "__hssc", "__hstc", "__hsfp", "hsctatracking",
        "ml_subscriber", "ml_subscriber_hash", "rb_clickid", "wickedid", "_openstat", "dm_i",
    };

    static bool IsCode(string name) => Codes.Contains(name) || name.StartsWith("utm_", StringComparison.OrdinalIgnoreCase);

    /// <summary>Addresses that only count a click and then send on to the real page, which is in one of these parameters.</summary>
    static readonly (string Host, string Path, string[] Names)[] Redirects =
    [
        ("l.facebook.com", "/l.php", ["u"]), ("lm.facebook.com", "/l.php", ["u"]), ("l.messenger.com", "/l.php", ["u"]), ("l.instagram.com", "/", ["u"]), ("l.threads.com", "/", ["u"]), ("l.threads.net", "/", ["u"]),
        ("www.google.*", "/url", ["url", "q"]), ("www.youtube.com", "/redirect", ["q"]), ("out.reddit.com", "*", ["url"]), ("vk.com", "/away.php", ["to"]), ("www.vk.com", "/away.php", ["to"]),
        ("duckduckgo.com", "/l/", ["uddg"]), ("steamcommunity.com", "/linkfilter/", ["u", "url"]), ("slack-redir.net", "/link", ["url"]), ("t.umblr.com", "/redirect", ["z"]),
        ("www.linkedin.com", "/redir/redirect", ["url"]), ("www.linkedin.com", "/safety/go", ["url"]), ("www.bing.com", "/ck/a", ["u"]), ("exit.sc", "/", ["url"]),
        ("www.googleadservices.com", "/pagead/aclk", ["adurl"]), ("adclick.g.doubleclick.net", "/pcs/click", ["adurl"]), ("adclick.g.doubleclick.net", "/aclk", ["adurl"]),
    ];

    /// <summary>The address without tracking codes and without the detour. The same text when there is nothing to take out.</summary>
    public static string Clean(string url)
    {
        for (int i = 0; i < 4 && Target(url) is { } next; i++) url = next;
        int q = url.IndexOf('?'), h = url.IndexOf('#');
        if (q < 0 || h >= 0 && h < q || !AddressResolver.IsWeb(url)) return url;
        var end = h < 0 ? url.Length : h;
        var all = url[(q + 1)..end].Split('&');
        // The other parts stay letter for letter, because a site may have signed them.
        var kept = all.Where(p => !IsCode(Uri.UnescapeDataString(p.Split('=', 2)[0]))).ToArray();
        return kept.Length == all.Length ? url : url[..q] + (kept.Length > 0 ? "?" + string.Join('&', kept) : "") + url[end..];
    }

    static string? Target(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || !AddressResolver.IsWeb(url)) return null;
        foreach (var (host, path, names) in Redirects)
        {
            if (!(host.EndsWith(".*", StringComparison.Ordinal) ? GoogleHost().IsMatch(u.Host) : u.Host.Equals(host, StringComparison.OrdinalIgnoreCase)) || path != "*" && u.AbsolutePath.TrimEnd('/') != path.TrimEnd('/')) continue;
            foreach (var name in names)
                foreach (var part in u.Query.TrimStart('?').Split('&'))
                {
                    if (!part.StartsWith(name + "=", StringComparison.Ordinal)) continue;
                    var value = Uri.UnescapeDataString(part[(name.Length + 1)..].Replace('+', ' '));
                    if (host == "www.bing.com") value = FromBing(value);
                    if (AddressResolver.IsWeb(value) && !AddressResolver.IsInternal(value)) return value;
                }
        }
        return null;
    }

    /// <summary>Bing writes the address as "a1" and then in base 64.</summary>
    static string FromBing(string value)
    {
        if (!value.StartsWith("a1", StringComparison.Ordinal)) return "";
        var text = value[2..].Replace('-', '+').Replace('_', '/');
        try { return Encoding.UTF8.GetString(Convert.FromBase64String(text.PadRight((text.Length + 3) / 4 * 4, '='))); }
        catch (FormatException) { return ""; }
    }
}
