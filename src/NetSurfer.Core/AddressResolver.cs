using System.Net;
using System.Text.RegularExpressions;

namespace NetSurfer.Core;

public enum AddressKind { Navigate, Search, Command, SearchMode }

/// <param name="CanFallBackToHttp">The user typed no scheme, so https was assumed.</param>
public sealed record Address(AddressKind Kind, string Value, bool CanFallBackToHttp = false);

public sealed record SearchEngine(string Name, string QueryUrl, string HomeUrl)
{
    public static readonly SearchEngine[] All =
    [
        new("Startpage", "https://www.startpage.com/sp/search?query=", "https://www.startpage.com/"),
        new("Google", "https://www.google.com/search?q=", "https://www.google.com/"),
        new("DuckDuckGo", "https://duckduckgo.com/?q=", "https://duckduckgo.com/"),
        new("Bing", "https://www.bing.com/search?q=", "https://www.bing.com/"),
        new("Yahoo", "https://search.yahoo.com/search?p=", "https://search.yahoo.com/"),
        new("Wikipedia", "https://en.wikipedia.org/w/index.php?search=", "https://en.wikipedia.org/"),
    ];
    public static SearchEngine ByName(string name) => All.FirstOrDefault(e => e.Name == name) ?? All[0];
    public string Query(string text) => QueryUrl + Uri.EscapeDataString(text);
}

/// <summary>Decides what the text in the Location box means.</summary>
public static partial class AddressResolver
{
    public const string InternalHost = "netsurfer.internal";
    public const string InternalBase = "https://" + InternalHost + "/";
    public const string Start = InternalBase + "start";

    [GeneratedRegex(@"^[a-z][a-z0-9+.\-]*:", RegexOptions.IgnoreCase)]
    private static partial Regex Scheme();

    [GeneratedRegex(@"^(?<host>\[[0-9a-f:.]+\]|[^\s/?#:]+)(:\d{1,5})?([/?#].*)?$", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex HostLike();

    static readonly string[] Openable = ["http", "https", "file", "ftp", "view-source", "about", "edge", "mailto", "tel"];

    public static Address Resolve(string text, bool searchMode = false)
    {
        text = text.Trim();
        if (text.Length == 0) return new(AddressKind.Navigate, Start);
        if (text == "?" || text.Equals("go", StringComparison.OrdinalIgnoreCase) || text.Equals("find", StringComparison.OrdinalIgnoreCase))
            return new(AddressKind.SearchMode, "");
        if (Nic.IsNic(text)) return new(AddressKind.Command, text);
        if (FromDisplay(text) is { } page) return new(AddressKind.Navigate, page);
        if (text[0] == '?') return new(AddressKind.Search, text[1..].Trim());
        if (searchMode) return new(AddressKind.Search, text);

        if (LocalPath(text) is { } file) return new(AddressKind.Navigate, file);

        var host = HostLike().Match(text);
        bool hostLike = host.Success && IsHost(host.Groups["host"].Value);
        var scheme = Scheme().Match(text);
        if (scheme.Success)
        {
            var name = scheme.Value[..^1].ToLowerInvariant();
            if (Openable.Contains(name)) return new(AddressKind.Navigate, text);
            // "localhost:8080" looks like a scheme but isn't. Anything else, such as javascript:, is searched for.
            if (!hostLike) return new(AddressKind.Search, text);
        }
        if (!hostLike) return new(AddressKind.Search, text);

        bool local = IsInLocalNetwork(host.Groups["host"].Value);
        return new(AddressKind.Navigate, (local ? "http://" : "https://") + text, !local);
    }

    static bool IsHost(string h)
    {
        if (h.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        if (h[0] == '[') return IPAddress.TryParse(h.Trim('[', ']'), out _);
        if (h.Contains('@') || Uri.CheckHostName(h) == UriHostNameType.Unknown) return false;
        if (h.All(c => char.IsAsciiDigit(c) || c == '.')) return h.Count(c => c == '.') == 3 && IPAddress.TryParse(h, out _);
        int dot = h.LastIndexOf('.');
        var tld = h[(dot + 1)..];
        return dot > 0 && tld.Length >= 2 && !tld.All(char.IsAsciiDigit);
    }

    static bool IsLocalHost(string h)
    {
        if (h.Equals("localhost", StringComparison.OrdinalIgnoreCase) || h.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)) return true;
        if (!IPAddress.TryParse(h.Trim('[', ']'), out var ip)) return false;
        if (IPAddress.IsLoopback(ip)) return true;
        var b = ip.GetAddressBytes();
        return b.Length == 4 && (b[0] == 10 || (b[0] == 192 && b[1] == 168) || (b[0] == 172 && b[1] is >= 16 and < 32));
    }

    /// <summary>The host itself or the nearest domain above it that is in a list, or null.</summary>
    public static string? ParentIn(string host, IEnumerable<string> list)
    {
        for (var h = host.ToLowerInvariant(); ;)
        {
            if (list.Contains(h)) return h;
            int dot = h.IndexOf('.');
            if (dot < 0 || Uri.CheckHostName(host) != UriHostNameType.Dns) return null;
            h = h[(dot + 1)..];
        }
    }

    /// <summary>A web address without https that is not in the local network.</summary>
    public static bool NeedsHttps(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttp && u.Host.Length > 0 && !IsInLocalNetwork(u.Host);

    static bool IsInLocalNetwork(string h)
    {
        if (IsLocalHost(h)) return true;
        if (IPAddress.TryParse(h.Trim('[', ']'), out var ip)) return IsLocal(ip);
        h = h.TrimEnd('.');
        return !h.Contains('.') || new[] { ".local", ".lan", ".home", ".home.arpa", ".internal" }.Any(e => h.EndsWith(e, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>An address of this computer or of the local network.</summary>
    public static bool IsLocal(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        var b = ip.GetAddressBytes();
        return IsLocalHost(ip.ToString()) || (b.Length == 4 ? b[0] == 169 && b[1] == 254 : ip.IsIPv6LinkLocal || ip.IsIPv6UniqueLocal);
    }

    /// <summary>The built-in page that asks before a site is opened without https.</summary>
    public static string InsecurePage(string url, bool badCertificate = false) => InternalBase + (badCertificate ? "insecure-certificate" : "insecure") + "?u=" + Uri.EscapeDataString(url);

    /// <summary>The address that the page above asks about.</summary>
    static string? AskedAbout(Uri page) =>
        page.AbsolutePath is "/insecure" or "/insecure-certificate" && page.Query.StartsWith("?u=", StringComparison.Ordinal) && Uri.UnescapeDataString(page.Query[3..]) is var url && NeedsHttps(url) ? url : null;

    static string? LocalPath(string t)
    {
        t = t.Trim('"');
        bool drive = t.Length >= 3 && char.IsAsciiLetter(t[0]) && t[1] == ':' && t[2] is '\\' or '/';
        if (!drive && !t.StartsWith(@"\\", StringComparison.Ordinal)) return null;
        return Uri.TryCreate(t, UriKind.Absolute, out var u) && u.IsFile ? u.AbsoluteUri : null;
    }

    public static bool IsWeb(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps);

    public static bool IsInternal(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.Host == InternalHost && u.IsDefaultPort;

    /// <summary>Addresses that may go into bookmarks and links. Keeps scripts and data: out.</summary>
    public static bool IsSafeToStore(string url) =>
        IsWeb(url) || Nic.IsNic(url) || (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "file" or "ftp");

    /// <summary>Built-in pages show as "netsurfer:start" rather than their internal address.</summary>
    public static string ToDisplay(string url) =>
        IsInternal(url) ? AskedAbout(new Uri(url)) ?? "netsurfer:" + new Uri(url).PathAndQuery.TrimStart('/') : url;

    static string? FromDisplay(string text) =>
        text.StartsWith("netsurfer:", StringComparison.OrdinalIgnoreCase) ? InternalBase + text[10..].TrimStart('/')
        : text.Replace(" ", "").Equals("about:netsurfer", StringComparison.OrdinalIgnoreCase) ? InternalBase + "about"
        : text.Equals("res://ns30plus.dll/gohome.htm", StringComparison.OrdinalIgnoreCase) ? InternalBase + "gohome" // the home page of version 3
        : null;

    public static string Translate(string url, string from, string to) =>
        $"https://translate.google.com/translate?sl={Uri.EscapeDataString(from)}&tl={Uri.EscapeDataString(to)}&u={Uri.EscapeDataString(url)}";
}
