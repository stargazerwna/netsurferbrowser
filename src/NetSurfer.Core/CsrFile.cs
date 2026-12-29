using System.Text;

namespace NetSurfer.Core;

/// <summary>One entry of a NetSurfer bookmark file. Nesting is by level (1 to 9), as in the original.</summary>
public sealed class Bookmark
{
    public const string FolderUrl = "<folder>";
    public const string SeparatorUrl = "<separator>";

    public int Level { get; set; } = 1;
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
    public string Comment { get; set; } = "";
    public string Data { get; set; } = "";

    public bool IsFolder => Url.Equals(FolderUrl, StringComparison.OrdinalIgnoreCase);
    public bool IsSeparator => Url.Equals(SeparatorUrl, StringComparison.OrdinalIgnoreCase);
    public Bookmark Clone() => (Bookmark)MemberwiseClone();
}

public sealed record Link(string Name, string Url, string Tip);

/// <summary>
/// Reads and writes the original .csr text formats: "ndf3" for bookmarks and "ndf4" for the links bar.
/// Old files are Windows-1253 or Windows-1252. New files are UTF-8, which the bookmarks web app also uses.
/// </summary>
public static class CsrFile
{
    public const int MaxLevel = 9;

    static CsrFile() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static string Decode(byte[] bytes)
    {
        try { return new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF'); }
        catch (DecoderFallbackException) { return Encoding.GetEncoding(1253).GetString(bytes); }
    }

    public static List<Bookmark> ParseBookmarks(string text)
    {
        RequireFormat(text, "ndf3");
        var list = new List<Bookmark>();
        foreach (var (key, value) in Fields(text))
        {
            if (key == "lev")
            {
                int level = value.Length > 0 && char.IsAsciiDigit(value[0]) ? value[0] - '0' : 1;
                list.Add(new Bookmark { Level = level });
            }
            else if (list.Count > 0)
            {
                var b = list[^1];
                switch (key)
                {
                    case "ttl": b.Title = value; break;
                    case "url": b.Url = value; break;
                    case "com": b.Comment = value; break;
                    case "dat": b.Data = value; break;
                }
            }
        }
        list.RemoveAll(b => b.Url.Length == 0 && b.Title.Length == 0);
        Normalize(list);
        return list;
    }

    public static List<Link> ParseLinks(string text)
    {
        RequireFormat(text, "ndf4");
        var list = new List<Link>();
        foreach (var (key, value) in Fields(text))
        {
            if (key == "nme") list.Add(new Link(value, "", ""));
            else if (list.Count > 0 && key == "url") list[^1] = list[^1] with { Url = value };
            else if (list.Count > 0 && key == "tip") list[^1] = list[^1] with { Tip = value };
        }
        // The original always wrote an empty first record, because its array was 1-based.
        list.RemoveAll(l => l.Url.Length == 0);
        return list;
    }

    public static string WriteBookmarks(IEnumerable<Bookmark> items, string user)
    {
        var sb = Header("Bookmarks", user, "ndf3");
        foreach (var b in items)
        {
            sb.Append("lev=").Append(Math.Clamp(b.Level, 1, MaxLevel)).Append("\r\n");
            Field(sb, "ttl", b.Title);
            Field(sb, "url", b.Url);
            if (b.Comment.Length > 0) Field(sb, "com", b.Comment);
            if (b.Data.Length > 0) Field(sb, "dat", b.Data);
        }
        return sb.ToString();
    }

    public static string WriteLinks(IEnumerable<Link> items, string user)
    {
        var sb = Header("Links", user, "ndf4");
        foreach (var l in items)
        {
            Field(sb, "nme", l.Name);
            Field(sb, "url", l.Url);
            Field(sb, "tip", l.Tip);
        }
        return sb.ToString();
    }

    /// <summary>Makes levels consistent: an entry can only be one deeper than a folder just above it.</summary>
    public static void Normalize(List<Bookmark> items)
    {
        int max = 1;
        foreach (var b in items)
        {
            b.Level = Math.Clamp(b.Level, 1, max);
            max = Math.Min(MaxLevel, b.IsFolder ? b.Level + 1 : b.Level);
        }
    }

    static StringBuilder Header(string what, string user, string format) =>
        new StringBuilder($"CyberStar NetSurfer Browser <User {what} for {OneLine(user)}>\r\n")
            .Append($"format={format}\r\nparam=\r\ntag=\r\n\r\n");

    static void Field(StringBuilder sb, string key, string value) =>
        sb.Append(key).Append('=').Append(OneLine(value)).Append("\r\n");

    static string OneLine(string s) => s.ReplaceLineEndings(" ").Trim();

    static void RequireFormat(string text, string format)
    {
        foreach (var (key, value) in Fields(text))
            if (key == "format")
            {
                if (value.StartsWith(format, StringComparison.OrdinalIgnoreCase)) return;
                break;
            }
        throw new FormatException($"This is not a NetSurfer {format} file.");
    }

    static IEnumerable<(string Key, string Value)> Fields(string text)
    {
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            int eq = line.IndexOf('=');
            if (eq > 0) yield return (line[..eq].ToLowerInvariant(), line[(eq + 1)..].Trim());
        }
    }
}
