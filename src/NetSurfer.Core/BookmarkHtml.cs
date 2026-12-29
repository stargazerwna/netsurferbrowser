using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace NetSurfer.Core;

/// <summary>Netscape bookmark HTML, which every current browser can export and import.</summary>
public static partial class BookmarkHtml
{
    [GeneratedRegex(@"<h3[^>]*>(?<folder>.*?)</h3>|<a\s(?<attrs>[^>]*)>(?<title>.*?)</a>|(?<open><dl)|(?<close></dl)|(?<hr><hr)|<dd>(?<dd>[^<]*)",
        RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Token();

    [GeneratedRegex(@"href\s*=\s*""(?<u>[^""]*)""", RegexOptions.IgnoreCase)]
    private static partial Regex Href();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tag();

    public static List<Bookmark> Parse(string html)
    {
        var list = new List<Bookmark>();
        int depth = 0;
        foreach (Match m in Token().Matches(html))
        {
            int level = Math.Clamp(depth, 1, CsrFile.MaxLevel);
            if (m.Groups["open"].Success) depth++;
            else if (m.Groups["close"].Success) depth = Math.Max(0, depth - 1);
            else if (m.Groups["hr"].Success) list.Add(new Bookmark { Level = level, Url = Bookmark.SeparatorUrl });
            else if (m.Groups["folder"].Success)
                list.Add(new Bookmark { Level = level, Title = Text(m.Groups["folder"].Value), Url = Bookmark.FolderUrl });
            else if (m.Groups["dd"].Success)
            {
                if (list.Count > 0) list[^1].Comment = Text(m.Groups["dd"].Value);
            }
            else
            {
                var url = WebUtility.HtmlDecode(Href().Match(m.Groups["attrs"].Value).Groups["u"].Value);
                if (AddressResolver.IsSafeToStore(url))
                    list.Add(new Bookmark { Level = level, Title = Text(m.Groups["title"].Value), Url = url });
            }
        }
        CsrFile.Normalize(list);
        return list;

        static string Text(string s) => WebUtility.HtmlDecode(Tag().Replace(s, "")).ReplaceLineEndings(" ").Trim();
    }

    public static string Write(IReadOnlyList<Bookmark> items, string title)
    {
        static string E(string s) => WebUtility.HtmlEncode(s);
        var sb = new StringBuilder("<!DOCTYPE NETSCAPE-Bookmark-file-1>\n<META HTTP-EQUIV=\"Content-Type\" CONTENT=\"text/html; charset=UTF-8\">\n");
        sb.Append($"<TITLE>{E(title)}</TITLE>\n<H1>{E(title)}</H1>\n<DL><p>\n");
        int level = 1;
        for (int i = 0; i < items.Count; i++)
        {
            var b = items[i];
            for (; level > b.Level; level--) sb.Append("</DL><p>\n");
            if (b.IsFolder)
            {
                sb.Append($"<DT><H3>{E(b.Title)}</H3>\n");
                if (b.Comment.Length > 0) sb.Append($"<DD>{E(b.Comment)}\n");
                sb.Append("<DL><p>\n");
                level = b.Level + 1;
                continue;
            }
            if (b.IsSeparator) sb.Append("<HR>\n");
            else sb.Append($"<DT><A HREF=\"{E(b.Url)}\">{E(b.Title)}</A>\n");
            if (b.Comment.Length > 0 && !b.IsSeparator) sb.Append($"<DD>{E(b.Comment)}\n");
        }
        for (; level > 1; level--) sb.Append("</DL><p>\n");
        return sb.Append("</DL><p>\n").ToString();
    }
}
