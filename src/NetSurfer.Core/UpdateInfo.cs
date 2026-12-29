using System.Text.Json;

namespace NetSurfer.Core;

/// <summary>What the update file on the web site says about the newest NetSurfer.</summary>
public sealed record UpdateInfo(Version Version, string Url, string Sha256)
{
    public const string Address = "https://netsurferbrowser.com/browser/netsurfer4.json";

    /// <summary>Reads the file. The download must come from the site that the file came from, over https.</summary>
    public static UpdateInfo Parse(string json, string address)
    {
        try
        {
            using var d = JsonDocument.Parse(json);
            string Get(string name) => d.RootElement.GetProperty(name).GetString() ?? "";
            var from = new Uri(address);
            var info = new UpdateInfo(Version.Parse(Get("version")), Get("url"), Get("sha256"));
            if (!Uri.TryCreate(info.Url, UriKind.Absolute, out var u) || u.Scheme != from.Scheme || u.Authority != from.Authority) throw new FormatException("The download is on another site.");
            if (info.Sha256.Length != 64 || !info.Sha256.All(char.IsAsciiHexDigit)) throw new FormatException("There is no SHA-256.");
            return info;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or ArgumentException or OverflowException) { throw new FormatException(e.Message, e); }
    }
}
