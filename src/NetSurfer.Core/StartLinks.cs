using System.Text.Json;

namespace NetSurfer.Core;

/// <summary>A link to one of NetSurfer's own pages, for the row on the start page.</summary>
public sealed record StartLink(string English, string Greek, string Url)
{
    public string Title(string language) => language == "el" ? Greek : English;
}

/// <summary>
/// The links of the start page. A small file on the web site can replace the built-in ones, so that a new link needs no new version:
/// {"links":[{"en":"NetSurfer Mail","el":"NetSurfer Mail","url":"https://netsurferbrowser.com/mail/"}]}
/// It is only data: titles are shown as text, and the addresses must be on the site itself.
/// </summary>
public static class StartLinks
{
    public const string Address = "https://netsurferbrowser.com/browser/start-links.json";
    public const int MaxSize = 16 * 1024, MaxLinks = 8, MaxTitle = 40;

    public static readonly IReadOnlyList<StartLink> BuiltIn =
    [
        new("NetSurfer Mail", "NetSurfer Mail", "https://netsurferbrowser.com/mail/"),
        new("Support NetSurfer", "Στηρίξτε τον NetSurfer", Pages.SupportUrl),
    ];

    /// <summary>Leaves out links that are not allowed. Throws FormatException when nothing is left, so that the last good copy stays.</summary>
    public static IReadOnlyList<StartLink> Parse(string json)
    {
        if (json.Length > MaxSize) throw new FormatException("The file is too big.");
        try
        {
            using var d = JsonDocument.Parse(json);
            var links = d.RootElement.GetProperty("links").EnumerateArray().Select(Read).OfType<StartLink>().DistinctBy(l => l.Url).Take(MaxLinks).ToList();
            return links.Count > 0 ? links : throw new FormatException("There are no links.");
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { throw new FormatException(e.Message, e); }
    }

    static StartLink? Read(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object) return null;
        string Get(string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";
        string en = Get("en"), el = Get("el");
        if (el.Length == 0) el = en;
        static bool Good(string t) => t.Length is > 0 and <= MaxTitle && !t.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format);
        if (!Good(en) || !Good(el)) return null;
        return Uri.TryCreate(Get("url"), UriKind.Absolute, out var u) && u.Scheme == "https" && u.Authority == "netsurferbrowser.com" && u.UserInfo.Length == 0
            ? new StartLink(en, el, u.AbsoluteUri) : null;
    }
}
