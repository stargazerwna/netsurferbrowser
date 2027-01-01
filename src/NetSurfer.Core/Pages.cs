using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace NetSurfer.Core;

/// <param name="Protected">Whether the protection is on for the site, or null for pages that are not on the web.</param>
/// <param name="Blocked">How many trackers were blocked on the page.</param>
public sealed record PageInfo(string Url, string Title, string Security, SiteSettings? Site = null, bool? Protected = null, int Blocked = 0);

/// <summary>What one web site may do. Holds only what differs from "ask", under the names in <see cref="Names"/>.</summary>
public sealed record SiteSettings(string Origin, IReadOnlyDictionary<string, bool> Allowed)
{
    public static readonly string[] Names =
        ["Geolocation", "Camera", "Microphone", "Notifications", "ClipboardRead", "MultipleAutomaticDownloads", "Autoplay", "FileReadWrite", "OtherSensors", "MidiSystemExclusiveMessages", "LocalFonts", "WindowManagement"];

    /// <summary>The site of a page, or null for pages that are not on the web.</summary>
    public static string? OriginOf(string url) =>
        AddressResolver.IsWeb(url) && !AddressResolver.IsInternal(url) && Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.GetLeftPart(UriPartial.Authority) : null;

    public bool Same(SiteSettings? other) =>
        other != null && Origin == other.Origin && Allowed.Count == other.Allowed.Count && Allowed.All(a => other.Allowed.TryGetValue(a.Key, out var b) && a.Value == b);

    /// <summary>Reads "Camera|allow|https://example.com".</summary>
    public static (string Name, bool? Allow, string Origin)? ParseCommand(string target) =>
        target.Split('|', 3) is [var name, "ask" or "allow" or "block", var origin] p && Names.Contains(name) ? (name, p[1] == "ask" ? null : p[1] == "allow", origin) : null;
}

/// <summary>The built-in pages, served to the browser from https://netsurfer.internal/. They contain no scripts.</summary>
public sealed class Pages(Lang lang, Settings settings, History history, Func<IReadOnlyList<Bookmark>> bookmarks, string user, string version, Theme? theme = null, Func<IReadOnlyList<Link>>? quickLinks = null, Func<IReadOnlyList<StartLink>>? startLinks = null)
{
    readonly Theme _theme = theme ?? Theme.BuiltIn[0];

    public const string ContentSecurityPolicy =
        "default-src 'none'; style-src 'unsafe-inline'; img-src 'self' data:; form-action 'self'; base-uri 'none'; frame-ancestors 'none'";

    /// <summary>Set by the window before it shows the "info" page in the WebInfo panel.</summary>
    public PageInfo? Info { get; set; }

    static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
    string T(string key) => E(lang.Plain(key));

    /// <summary>Returns null for an address that has no page.</summary>
    public string? Render(string url, bool isPrivate = false)
    {
        var uri = new Uri(url);
        var q = Query(uri.Query);
        return uri.AbsolutePath.Trim('/').ToLowerInvariant() switch
        {
            "" or "start" => StartPage(isPrivate),
            "blank" => "<!DOCTYPE html><title></title>",
            "history" => HistoryPage(q.GetValueOrDefault("q", "")),
            "bookmarks" => BookmarksPage(),
            "info" => InfoPage(),
            "help" => HelpPage(),
            "about" => AboutPage(),
            "license" => LicensePage(),
            "notices" => Shell("THIRD-PARTY-NOTICES", $"<pre lang=en>{E(Original("notices.txt"))}</pre>", "pre { white-space: pre-wrap; }"),
            "gohome" => Original("gohome.htm"),
            "releases" => ReleasesPage(),
            "insecure" => InsecureAsk(q.GetValueOrDefault("u", ""), "x.http"),
            "insecure-certificate" => InsecureAsk(q.GetValueOrDefault("u", ""), "x.http.cert"),
            _ => null,
        };
    }

    /// <summary>The text of a search submitted from a built-in page, or null when the address isn't one.</summary>
    public static string? SearchFrom(string url) =>
        AddressResolver.IsInternal(url) && new Uri(url).AbsolutePath == "/go" ? Query(new Uri(url).Query).GetValueOrDefault("q", "") : null;

    static Dictionary<string, string> Query(string query)
    {
        var d = new Dictionary<string, string>();
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split('=', 2);
            d[Uri.UnescapeDataString(kv[0])] = kv.Length > 1 ? Uri.UnescapeDataString(kv[1].Replace('+', ' ')) : "";
        }
        return d;
    }

    /// <summary>Raised grey scroll bars with arrows, as in Windows 2000.</summary>
    static readonly string OldScrollBars = Bars();

    static string Bars()
    {
        const string Raised = "background-color: #d4d0c8; border: 1px solid; border-color: #d4d0c8 #404040 #404040 #d4d0c8; box-shadow: inset 1px 1px #fff, inset -1px -1px #808080;";
        static string Arrow(string where, string points) =>
            $"\n::-webkit-scrollbar-button:single-button:{where} {{ display: block; background: #d4d0c8 url(\"data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 16 16'%3E%3Cpath d='{points}'/%3E%3C/svg%3E\") center / 100% no-repeat; }}";
        return $"\n::-webkit-scrollbar {{ width: 16px; height: 16px; }} ::-webkit-scrollbar-track {{ background: #eae8e3; }} ::-webkit-scrollbar-corner {{ background: #d4d0c8; }} ::-webkit-scrollbar-thumb, ::-webkit-scrollbar-button:single-button {{ {Raised} }}"
            + Arrow("vertical:decrement", "M4 10h8L8 6z") + Arrow("vertical:increment", "M4 6h8l-4 4z") + Arrow("horizontal:decrement", "M10 4v8L6 8z") + Arrow("horizontal:increment", "M6 4v8l4-4z");
    }

    string Shell(string title, string body, string css = "") => $$"""
        <!DOCTYPE html>
        <html lang="{{lang.Code}}"><head><meta charset="utf-8"><title>{{title}}</title>
        <meta name="viewport" content="width=device-width">
        <style>
        :root { {{_theme.Css()}}{{(_theme.Classic == null ? " scrollbar-color: var(--bar) var(--barbg);" : "")}} }{{(_theme.Classic == null ? "" : OldScrollBars)}}
        body { margin: 0; padding: 14px 16px; background: var(--bg); color: var(--fg); font: var(--font); overflow-wrap: anywhere; }
        a { color: var(--link); text-decoration: none; } a:hover { color: var(--hover); text-decoration: underline; }
        a:focus-visible, input:focus-visible, button:focus-visible, summary:focus-visible { outline: 2px solid var(--focus); outline-offset: 1px; }
        h1 { font-size: 20px; margin: 0 0 12px; } h2 { font-size: 14px; margin: 18px 0 6px; border-bottom: 1px solid var(--line); }
        ul, ol { margin: 0; padding-left: 22px; } li { margin: 3px 0; }
        small, .dim { color: var(--dim); }
        input { font: inherit; padding: 6px 8px; border: 1px solid var(--fieldline); border-radius: var(--r); background: var(--field); color: var(--fieldfg); min-width: 0; }
        button { font: inherit; font-weight: bold; padding: 6px 14px; border: 1px solid var(--btnline); border-radius: var(--r); background: var(--btn); color: var(--btnfg); cursor: pointer; } button:hover { background: var(--btnhot); }
        {{css}}
        </style></head><body>
        {{body}}
        </body></html>
        """;

    static string Anchor(string url, string text, string? tip = null) =>
        AddressResolver.IsSafeToStore(url) ? $"<a href=\"{E(url)}\" title=\"{E(tip ?? url)}\">{E(text.Length > 0 ? text : url)}</a>" : E(text);

    const string MessageCss = """
            main { max-width: 620px; margin: 12vh auto 0; } main > img { display: block; margin-left: -12px; } h1 { font-size: 26px; line-height: 1.25; margin: 14px 0; }
            p { margin: 14px 0; } .again { display: inline-block; margin-right: 14px; padding: 8px 18px; font-weight: bold; border: 1px solid var(--btnline); border-radius: var(--r); background: var(--btn); color: var(--btnfg); }
            .again:hover { background: var(--btnhot); color: var(--btnfg); text-decoration: none; } footer { margin-top: 48px; padding-top: 12px; border-top: 1px solid var(--line); }
        """;

    /// <summary>Shown when a page can't be loaded, in place of the engine's own page.</summary>
    public string ErrorPage(string url, LoadError error, int httpStatus = 0)
    {
        var (key, code) = error switch
        {
            _ when httpStatus is 404 or 410 && error != LoadError.NoSuchPage => ("notFound", httpStatus),
            _ when httpStatus is 401 or 403 => ("denied", httpStatus),
            _ when httpStatus >= 500 => ("server", httpStatus),
            _ when httpStatus >= 400 && error != LoadError.NoSuchPage => ("other", httpStatus),
            LoadError.NoSuchPage => ("internal", 0),
            LoadError.NoSuchSite => ("site", 0),
            LoadError.Offline => ("offline", 0),
            LoadError.NoConnection => ("connect", 0),
            LoadError.Timeout => ("timeout", 0),
            _ when url.StartsWith("file:", StringComparison.OrdinalIgnoreCase) => ("file", 0),
            // The engine often gives no reason, for example when a site refuses the connection.
            _ when AddressResolver.IsWeb(url) => ("connect", 0),
            _ => ("other", 0),
        };
        // The engine lets no page open a file through a link, so the Reload button does it there. A NetSurfer page that is missing stays missing.
        var again = AddressResolver.IsWeb(url) && key != "internal" ? $"<a class=again href=\"{E(url)}\">{T("x.err.again")}</a>" : "";
        return Shell(T($"x.err.{key}.t"), $"""
            <main><img src="/asset/netsurfer.webp" alt="" width=120 height=120>
            <h1>{T($"x.err.{key}.t")}</h1>
            <p>{T($"x.err.{key}")}</p>
            <p class=dim>{E(AddressResolver.ToDisplay(url))}{(code > 0 ? $"<br>HTTP {code}" : "")}</p>
            <p>{again} <a href="{AddressResolver.Start}">{T("x.err.start")}</a></p>
            <footer class=dim>NetSurfer Browser</footer></main>
            """, MessageCss);
    }

    /// <summary>Shown while a site that gave no answer over https is tried over http. Appears only when that takes a moment. The id lets ErrorPages replace it.</summary>
    public string WaitingPage(string url)
    {
        var host = Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : url;
        return Shell(E(host), $"""
            <main id=content><img src="/asset/netsurfer.webp" alt="" width=120 height=120>
            <h1>{T("x.err.wait.t")}</h1>
            <p>{T("x.err.wait")}</p>
            <p class=dim>{E(host)}</p>
            <footer class=dim>NetSurfer Browser</footer></main>
            """, """
            main { max-width: 620px; margin: 12vh auto 0; animation: in .2s .6s both; } @keyframes in { from { opacity: 0; } }
            main > img { display: block; margin-left: -12px; } h1 { font-size: 26px; line-height: 1.25; margin: 14px 0; }
            p { margin: 14px 0; } footer { margin-top: 48px; padding-top: 12px; border-top: 1px solid var(--line); }
            """);
    }

    /// <summary>NetSurfer's own page about donations, so that the service behind it can change without an update.</summary>
    public const string SupportUrl = "https://netsurferbrowser.com/donate/";
    /// <summary>NetSurfer's own links for the start page, as the last copy of the file on the web site has them.</summary>
    IEnumerable<string> OwnLinks => (startLinks?.Invoke() ?? StartLinks.BuiltIn).Select(l => $"<a href=\"{E(l.Url)}\">{E(l.Title(lang.Code))}</a>");
    string SupportLink => $"<a href=\"{SupportUrl}\">{T("x.support")}</a>";

    string StartPage(bool isPrivate) => _theme.Classic == null ? ModernStartPage(isPrivate) : ClassicStartPage(isPrivate);

    /// <summary>A search box over tiles for the user's own pages, like the speed dial of other browsers.</summary>
    string ModernStartPage(bool isPrivate)
    {
        string Tile(string url, string title, string tip)
        {
            var host = Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : "";
            return $"<a class=tile href=\"{E(url)}\" title=\"{E(tip.Length > 0 ? tip : url)}\"><img src=\"/icon/{E(Uri.EscapeDataString(host.Length > 0 ? host : title))}\" alt=\"\" width=32 height=32><span>{E(title.Length > 0 ? title : host)}</span></a>";
        }
        var pages = (quickLinks?.Invoke() ?? []).Select(x => (x.Url, Title: x.Name, x.Tip)).Concat(bookmarks().Where(b => !b.IsFolder && !b.IsSeparator).Select(b => (b.Url, b.Title, Tip: b.Comment)))
            .Where(x => AddressResolver.IsWeb(x.Url)).DistinctBy(x => x.Url.TrimEnd('/')).Take(18).ToList();
        var recent = (isPrivate ? [] : history.Newest).Take(6).Select(e => $"<li>{Anchor(e.Url, e.Title)} <small>{E(new Uri(e.Url).Host)}</small></li>").ToList();
        bool picture = _theme.Picture.Length > 0;
        return Shell("NetSurfer", $"""
            <main><header><img src="/asset/netsurfer.webp" alt="NetSurfer" width=150 height=150></header>
            {(isPrivate ? PrivateNotice : "")}{ProtectionNotice}
            <form action="/go"><input name=q autofocus autocomplete=off aria-label="{T("x.startBox")}" placeholder="{T("x.startBox")}"><button>GoNet!</button></form>
            <p class=dim>{E(string.Format(CultureInfo.InvariantCulture, lang["x.searchWith"], settings.SearchEngine))}</p>
            <nav class=tiles aria-label="{T("f0mnuBmk0")}">{string.Concat(pages.Select(p => Tile(p.Url, p.Title, p.Tip)))}</nav>
            <nav class=own aria-label="NetSurfer">{string.Concat(OwnLinks)}</nav>
            {(recent.Count == 0 ? "" : $"<section><h2>{T("x.recent")}</h2><ul>{string.Concat(recent)}</ul><p><a href=\"/history\">{T("x.all")}</a></p></section>")}
            </main>
            """, $$"""
            {{(picture ? "body { background: var(--bg) url(/theme-picture) center / cover fixed; } main { background: color-mix(in srgb, var(--bg) 82%, transparent); padding: 24px; border-radius: calc(var(--r) * 2); }" : "")}}
            main { box-sizing: border-box; max-width: 860px; margin: 6vh auto 0; } header { text-align: center; }
            form { display: flex; gap: 8px; max-width: 620px; margin: 14px auto 0; } form input { flex: 1; font-size: 16px; padding: 10px 16px; } .dim { text-align: center; margin: 8px 0 28px; }
            .tiles { display: grid; grid-template-columns: repeat(auto-fill, minmax(118px, 1fr)); gap: 12px; }
            .tile { display: flex; flex-direction: column; align-items: center; gap: 10px; padding: 18px 10px 12px; background: var(--card); color: var(--fg); border: 1px solid transparent; border-radius: calc(var(--r) * 1.4); }
            .tile:hover { text-decoration: none; color: var(--fg); border-color: var(--btn); } .tile img { border-radius: 6px; }
            .tile span { max-width: 100%; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-size: 13px; }
            section { margin: 30px 0 20px; } section ul { list-style: none; padding: 0; } li { margin: 6px 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; } small { margin-left: 8px; }
            .own { display: flex; flex-wrap: wrap; justify-content: center; gap: 8px; margin: 24px 0 0; } .own a { padding: 6px 14px; background: var(--card); border: 1px solid transparent; border-radius: calc(var(--r) * 1.4); font-size: 13px; } .own a:hover { text-decoration: none; border-color: var(--btn); }
            """ + NoticeCss);
    }

    string ClassicStartPage(bool isPrivate)
    {
        var recent = history.Newest.Take(8).Select(e => $"<li>{Anchor(e.Url, e.Title)}</li>").ToList();
        var marks = bookmarks().Where(b => !b.IsFolder && !b.IsSeparator).Take(8).Select(b => $"<li>{Anchor(b.Url, b.Title, b.Comment)}</li>").ToList();
        string Box(string title, List<string> items, string none, string more) =>
            $"<section><h2>{title}</h2>{(items.Count > 0 ? $"<ul>{string.Concat(items)}</ul>" : $"<p class=dim>{none}</p>")}<p>{more}</p></section>";
        // Arranged like the first page of NetSurfer2000: a sand-coloured strip, a sea-blue column and the big picture.
        return Shell("NetSurfer", $"""
            <header><b>&#123;{T("x.welcome")}&#125;</b> == [ <a href="/help">{T("f0mnuView17")}</a> | <a href="/releases">{T("f0mnuHelp2")}</a> | <a href="/about">{T("x.about")}</a> | {string.Join(" | ", OwnLinks)} ]</header>
            <main><aside><img src="/asset/cyber.gif" alt="" width=100 height=100>
            {Box(T("f0mnuBmk0"), marks, T("x.noBookmarks"), $"<a href=\"/bookmarks\">{T("x.all")}</a>")}
            {(isPrivate ? "" : Box(T("x.recent"), recent, T("x.noHistory"), $"<a href=\"/history\">{T("x.all")}</a>"))}
            </aside><article><img src="/asset/netsurfer.webp" alt="NetSurfer" width=230 height=230>
            {(isPrivate ? PrivateNotice : "")}{ProtectionNotice}
            <form action="/go"><input name=q autofocus autocomplete=off aria-label="{T("x.startBox")}" placeholder="{T("x.startBox")}"><button>GoNet!</button></form>
            <p>{E(string.Format(CultureInfo.InvariantCulture, lang["x.searchWith"], settings.SearchEngine))}</p></article></main>
            """, """
            html { height: 100%; } body { min-height: 100%; box-sizing: border-box; padding: 0; display: flex; flex-direction: column; }
            header { background: #d8cc98; color: #330066; padding: 3px 4px; } header a { color: #0000a0; text-decoration: underline; }
            main { flex: 1; display: flex; }
            aside { box-sizing: border-box; width: 240px; flex: none; padding: 6px 10px 16px; background: #006698; color: #fff; } aside h2 { border-color: #7fc0dc; } aside a, aside .dim { color: #fff; } aside a:hover { color: #ffe9a0; }
            aside ul { padding-left: 18px; } aside li { list-style: disc; }
            article { flex: 1; min-width: 0; box-sizing: border-box; padding: 5vh 24px 24px; text-align: center; color: #1c1c50;
              background: radial-gradient(circle at 50% 32%, #fffd 0, #fff0 34%), repeating-conic-gradient(from 8deg at 50% 32%, #fff3 0 1.2deg, #fff0 1.2deg 19deg, #2338c833 23deg 27deg, #fff0 33deg), repeating-radial-gradient(circle at -12% 118%, #fff0 0 60px, #ffffff66 64px, #6f748a55 70px, #fff0 84px 130px), linear-gradient(135deg, #4c6ee6, #a9adc4 38%, #8f95d6 62%, #eceef6); }
            form { display: flex; max-width: 560px; margin: 24px auto 8px; } form input { flex: 1; font-size: 15px; } button { border-radius: 0; }
            @media (max-width: 620px) { main { flex-direction: column-reverse; } aside { width: auto; } }
            """ + NoticeCss);
    }

    string HistoryPage(string search)
    {
        var culture = CultureInfo.GetCultureInfo(lang.Code);
        var sb = new StringBuilder($"<h1>{T("x.historyFor")} {E(user)}</h1><form action=\"/history\"><input name=q value=\"{E(search)}\" aria-label=\"{T("x.searchHistory")}\" placeholder=\"{T("x.searchHistory")}\"> <button>{T("mstb11")}</button></form>");
        var entries = (search.Length > 0 ? history.Search(search) : history.Newest).Take(500).ToList();
        if (entries.Count == 0) sb.Append($"<p>{T("x.noHistory")}</p>");
        foreach (var day in entries.GroupBy(e => e.LastVisit.Date))
        {
            sb.Append($"<h2>{E(day.Key.ToString("D", culture))}</h2><ul>");
            foreach (var e in day)
                sb.Append($"<li>{Anchor(e.Url, e.Title)} <small>{e.LastVisit:HH:mm}</small> <a class=x href=\"nic:history.remove({E(Uri.EscapeDataString(e.Url))})\" title=\"{T("x.remove")}\" aria-label=\"{T("x.remove")}: {E(e.Title)}\">&#215;</a></li>");
            sb.Append("</ul>");
        }
        return Shell(T("mstb17"), sb.ToString(), "li { list-style: square; } .x { padding: 0 6px; }");
    }

    string BookmarksPage()
    {
        var items = bookmarks();
        var sb = new StringBuilder($"<h1>{T("x.bookmarksFor")} {E(user)}</h1>");
        if (items.Count == 0) sb.Append($"<p>{T("x.noBookmarks")}</p>");
        sb.Append("<ul>");
        int level = 1;
        foreach (var b in items)
        {
            for (; level > b.Level; level--) sb.Append("</ul></details></li>");
            if (b.IsFolder)
            {
                sb.Append($"<li class=f><details open><summary title=\"{E(b.Comment)}\">{E(b.Title)}</summary><ul>");
                level = b.Level + 1;
            }
            else if (b.IsSeparator) sb.Append($"<li class=s>{(b.Title.Length > 0 ? E(b.Title) : "<hr>")}</li>");
            else sb.Append($"<li>{Anchor(b.Url, b.Title, b.Comment)}</li>");
        }
        for (; level > 1; level--) sb.Append("</ul></details></li>");
        sb.Append("</ul>");
        return Shell(T("f0mnuBmk0"), sb.ToString(), """
            li { list-style-image: url(/asset/star_small.png); } li.f { list-style-image: url(/asset/folder.png); } li.s { list-style: none; }
            summary { cursor: pointer; font-weight: bold; } hr { border: 0; border-top: 1px solid var(--line); }
            """);
    }

    string InfoPage()
    {
        bool classic = _theme.Classic != null;
        var links = $"""
            <li><a href="nic:winfo.activate(1)">{T("f0mnuView15")}</a></li><li><a href="nic:winfo.activate(2)">{T("f0mnuView16")}</a></li>
            <li><a href="nic:winfo.activate(3)">{T("f0mnuView17")}</a></li><li><a href="nic:winfo.activate(4)">{T("f0mnuView18")}</a></li>
            """;
        // The classic themes open with the page that WebInfo had in NetSurfer2000.
        var sb = new StringBuilder(classic ? $"<h1>{T("x.welcome")}</h1><p>{T("x.wi.intro")}</p><ol>{links}</ol>" : "");
        if (Info is { } p && p.Url.Length > 0)
        {
            var visit = history.Find(p.Url);
            var display = AddressResolver.ToDisplay(p.Url);
            sb.Append($"<h2>{T("x.thisPage")}</h2><p><b>{E(p.Title)}</b><br><small>{E(display)}</small></p><p>{E(p.Security)}</p>");
            if (visit != null)
                sb.Append($"<p class=dim>{E(string.Format(CultureInfo.InvariantCulture, lang["x.visits"], visit.Count, visit.FirstVisit.ToString("d", CultureInfo.GetCultureInfo(lang.Code))))}</p>");
        }
        if (Info?.Site is { } site) sb.Append(SitePart(site));
        if (!classic) sb.Append($"<h2>WebInfo</h2><ul>{links}</ul>");
        return Shell("WebInfo", sb.ToString(), !classic ? "li { list-style-image: url(/asset/star_small.png); }" + SiteCss : SiteCss + """
            html { min-height: 100%; background: radial-gradient(ellipse 60% 32% at 84% 74%, #fff 25%, #fff0), radial-gradient(ellipse 75% 24% at 12% 40%, #eaffff, #fff0), radial-gradient(ellipse 60% 22% at 72% 8%, #c9f4ff, #fff0), linear-gradient(170deg, #4fb4f6, #8fe6fb 36%, #58c4f4 66%, #b4f1fd) fixed; }
            body { background: none; color: #000; } h1 { font: 19px "Times New Roman", serif; color: #0000d0; margin: 4px 0 18px; } a { color: #000099; }
            ol { margin: 20px 0; padding-left: 42px; } h2 { border-color: #2a7fb8; } .site b { background: #000099; color: #fff; } small, .dim { color: #1c2c48; }
            """);
    }

    const string SiteCss = """
         .site { width: 100%; border-collapse: collapse; } .site th { text-align: left; font-weight: normal; padding: 5px 6px 5px 0; } .site td { text-align: right; white-space: nowrap; padding: 5px 0; }
         .site a, .site b { display: inline-block; padding: 1px 6px; } .site b { background: var(--link); color: var(--bg); border-radius: var(--r); }
        """;

    /// <summary>The settings of the site. The page has no scripts, so every choice is a link with an internal command.</summary>
    string SitePart(SiteSettings site)
    {
        var sb = new StringBuilder($"<h2>{T("x.site")}</h2><p><small>{E(site.Origin)}</small></p><table class=site>");
        if (Info?.Protected is { } on)
        {
            string Choice(bool way) => way == on ? $"<b>{T(way ? "x.shield.on" : "x.shield.off")}</b>" : $"<a href=\"nic:site.shield({E(Uri.EscapeDataString($"{(way ? "on" : "off")}|{site.Origin}"))})\">{T(way ? "x.shield.on" : "x.shield.off")}</a>";
            sb.Append($"<tr><th>{T("x.shield")}<br><small>{E(string.Format(CultureInfo.InvariantCulture, lang["x.shield.count"], Info.Blocked))}</small></th><td>{Choice(true)}{Choice(false)}</td></tr>");
        }
        foreach (var name in SiteSettings.Names)
        {
            var now = !site.Allowed.TryGetValue(name, out var allowed) ? "ask" : allowed ? "allow" : "block";
            sb.Append($"<tr><th>{T("x.site." + name)}</th><td>");
            foreach (var choice in new[] { "ask", "allow", "block" })
            {
                var text = T(choice == "ask" && name == "Autoplay" ? "x.site.auto" : "x.site." + choice);
                sb.Append(choice == now ? $"<b>{text}</b>" : $"<a href=\"nic:site.set({E(Uri.EscapeDataString($"{name}|{choice}|{site.Origin}"))})\">{text}</a>");
            }
            sb.Append("</td></tr>");
        }
        var origin = E(Uri.EscapeDataString(site.Origin));
        return sb.Append($"</table><p class=dim>{T("x.site.reload")} <a href=\"nic:reload.main\">{T("x.site.reloadNow")}</a></p><p><a href=\"nic:site.reset({origin})\">{T("x.site.reset")}</a><br><a href=\"nic:site.clear({origin})\">{T("x.site.clear")}</a></p>").ToString();
    }

    string HelpPage()
    {
        var sb = new StringBuilder($"<h1>{T("f0mnuView17")}</h1><p>{T("x.help.intro")}</p>");
        foreach (var part in new[] { "modes", "webinfo", "mini", "screens", "skins", "ext", "files" })
            sb.Append($"<h2>{T($"x.help.{part}.t")}</h2><p>{T($"x.help.{part}")}</p>");
        sb.Append($"<h2>{T("x.help.keys")}</h2><table>");
        foreach (var (keys, name) in new[]
        {
            ("Ctrl+T", "x.newTab"), ("Ctrl+W", "x.closeTab"), ("Ctrl+Shift+T", "x.reopenTab"), ("Ctrl+N", "f0mnuFile1"), ("Ctrl+Shift+N", "x.newPrivate"),
            ("Alt+D", "f0cboAddr_KeyPress1"), ("Ctrl+D", "f0mnuBmk1"), ("Ctrl+E", "f0mnuBmk2"), ("Ctrl+L", "f0mnuBmk3"), ("Ctrl+H", "f0mnuView34"),
            ("Ctrl+F", "f0mnuEdit6"), ("Ctrl+M", "f0mnuView4"), ("F11", "f0mnuView1"), ("F12", "f0mnuView2"), ("Shift+F2", "f0mnuEdit8"), ("Alt+Home", "mstb9"), ("Ctrl+Shift+I", "x.devTools"),
        }) sb.Append($"<tr><th>{keys}</th><td>{T(name)}</td></tr>");
        sb.Append($"</table><h2>{T("x.help.nic.t")}</h2><p>{T("x.help.nic")}</p><p><code>nic:surf.to(https://example.com/)<br>nic:do.websearch(netsurfer)<br>nic:winfo.activate(1)<br>nic:bookmarks.addnew</code></p>");
        return Shell(T("f0mnuView17"), sb.ToString(), "body { max-width: 760px; } th { text-align: left; padding: 2px 22px 2px 0; white-space: nowrap; } td { padding: 2px 0; } code { background: var(--code); border-radius: var(--r); padding: 6px; display: inline-block; }");
    }

    /// <summary>A page of version 3, as it was in ns30plus.dll.</summary>
    static string Original(string name)
    {
        using var r = new StreamReader(typeof(Pages).Assembly.GetManifestResourceStream("html." + name)!);
        return r.ReadToEnd();
    }

    /// <summary>Microsoft asks programs with SmartScreen to tell their users about it.</summary>
    string SmartScreenNotice => $"{T("x.smart.notice")} <a href=\"https://aka.ms/privacy\">{T("x.smart.privacy")}</a> &middot; <a href=\"https://learn.microsoft.com/legal/microsoft-edge/privacy#smartscreen\">SmartScreen</a>";

    string ProtectionNotice => settings.ProtectionSeen ? "" : $"<aside class=\"notice{(_theme.Classic == null ? "" : " old")}\"><b>{T("x.prot.t")}</b><p>{T("x.prot")}</p><p>{SmartScreenNotice}</p><a class=ok href=\"nic:protection.seen\">{T("x.ok")}</a></aside>";

    /// <summary>On the start page of a private window: what is not kept, and what does not run there.</summary>
    string PrivateNotice => $"<aside class=\"notice private\"><b>{T("x.priv.t")}</b><p>{T("x.priv.kept")}</p><p>{T("x.priv.ext")}{(settings.StrictTracking ? " " + T("x.priv.track") : "")}</p></aside>";

    const string NoticeCss = """
         .notice { box-sizing: border-box; width: auto; max-width: 620px; margin: 0 auto 20px; padding: 14px 18px; text-align: left; background: var(--card, var(--bg)); color: var(--fg); border: 1px solid var(--line); border-radius: var(--r); } .notice p { margin: 8px 0; } .notice a { color: var(--link); }
         .notice.private { background: #4b2380; color: #fff; border-color: #9a6ad6; } .notice.private b { font-size: 1.25em; }
         .notice.old { background: #fffff4; color: #000; border: 1px solid #000080; } .notice.old a:not(.ok) { color: #0000c0; text-decoration: underline; }
         .notice .ok { display: inline-block; margin-top: 4px; padding: 5px 18px; font-weight: bold; border: 1px solid var(--btnline); border-radius: var(--r); background: var(--btn); color: var(--btnfg); }
        """;

    /// <summary>Asks before a site is opened without https.</summary>
    string InsecureAsk(string url, string why)
    {
        if (!AddressResolver.NeedsHttps(url)) return Shell("NetSurfer", "");
        var uri = new Uri(url);
        return Shell(E(uri.Host), $"""
            <main><img src="/asset/netsurfer.webp" alt="" width=120 height=120>
            <h1>{E(string.Format(CultureInfo.InvariantCulture, lang["x.http.t"], uri.Host))}</h1>
            <p>{T(why)}</p>
            <p class=dim>{E(url)}</p>
            <p><a class=again href="{AddressResolver.Start}">{T("x.err.start")}</a> <a href="nic:http.allow({E(Uri.EscapeDataString(uri.AbsoluteUri))})">{T("x.http.open")}</a></p>
            <footer class=dim>NetSurfer Browser</footer></main>
            """, MessageCss);
    }

    string AboutPage() => Shell(T("f0mnuHelp8"), $"""
        <main><img src="/asset/netsurfer.webp" alt="NetSurfer" width=170 height=170><h1>NetSurfer Browser {E(version)}</h1>
        <p>{T("x.about.engine")}</p><p>CyberStar Development Team<br>&copy; 1999&ndash;2027 <a href="https://nerdid.lpapadopoulos.com/">Leonidas Papadopoulos</a></p>
        <p><a href="https://netsurferbrowser.com/">netsurferbrowser.com</a> &middot; <a href="/releases">{T("f0mnuHelp2")}</a> &middot; <a href="/license">{T("x.license")}</a></p>
        <p>{SupportLink}</p><p class=dim><small>{SmartScreenNotice}</small></p></main>
        """, "main { text-align: center; margin-top: 6vh; } h1 { margin-top: 16px; }");

    /// <summary>LICENSE.md, with the few kinds of Markdown that it uses.</summary>
    string LicensePage()
    {
        var sb = new StringBuilder();
        bool list = false;
        foreach (var raw in Original("LICENSE.md").Split('\n'))
        {
            var s = raw.Trim();
            bool item = s.StartsWith("- ", StringComparison.Ordinal);
            if (item != list) sb.Append(item ? "<ul>" : "</ul>");
            list = item;
            string Inline(string x) => Regex.Replace(E(x), @"\*\*(.+?)\*\*", "<b>$1</b>");
            if (item) sb.Append($"<li>{Inline(s[2..])}</li>");
            else if (s.StartsWith("## ", StringComparison.Ordinal)) sb.Append($"<h2>{Inline(s[3..])}</h2>");
            else if (s.StartsWith("# ", StringComparison.Ordinal)) sb.Append($"<h1>{Inline(s[2..])}</h1>");
            else if (s.StartsWith("> ", StringComparison.Ordinal)) sb.Append($"<blockquote>{Inline(s[2..])}</blockquote>");
            else if (s is "" or "---") sb.Append("<p>");
            else sb.Append(Inline(s)).Append(raw.TrimEnd('\r').EndsWith("  ", StringComparison.Ordinal) ? "<br>" : " ");
        }
        return Shell(T("x.license"), $"<main lang=en>{sb}<p><a href=\"/notices\">THIRD-PARTY-NOTICES.txt</a></p></main>", "body { max-width: 760px; }");
    }

    string ReleasesPage()
    {
        var sb = new StringBuilder($"<h1>{T("f0mnuHelp2")}</h1>");
        foreach (var v in new[] { "4", "31", "3" })
            sb.Append($"<h2>{T($"x.rel.{v}.t")}</h2><ul>{string.Concat(lang[$"x.rel.{v}"].Split('\n').Select(s => $"<li>{E(s)}</li>"))}</ul>");
        return Shell(T("f0mnuHelp2"), sb.ToString(), "body { max-width: 760px; }");
    }
}

/// <summary>Why a page could not be loaded.</summary>
public enum LoadError { Other, NoSuchPage, NoSuchSite, Offline, NoConnection, Timeout }
