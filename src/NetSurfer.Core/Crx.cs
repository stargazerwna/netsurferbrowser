using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace NetSurfer.Core;

/// <summary>What the user is told about an extension before it is installed.</summary>
public sealed record ExtensionInfo(string Name, string Version, string Description, IReadOnlyList<string> Permissions, IReadOnlyList<string> Sites, JsonElement? ChromeTheme);

/// <summary>A Chrome extension package: finding its address, checking its signature and unpacking it.</summary>
public static partial class Crx
{
    [GeneratedRegex(@"^https://(chromewebstore\.google\.com/(?:u/\d+/)?detail|chrome\.google\.com/webstore/detail|microsoftedge\.microsoft\.com/addons/detail)/(?:[^/?#]+/)?(?<id>[a-p]{32})(?:[/?#]|$)", RegexOptions.IgnoreCase)]
    private static partial Regex StoreLink();
    [GeneratedRegex("^[a-p]{32}$")]
    private static partial Regex IdOnly();

    /// <summary>The extension that a store page, or a bare id, is about.</summary>
    public static (string Id, bool Edge)? FromStore(string text)
    {
        text = text.Trim();
        if (IdOnly().IsMatch(text)) return (text, false);
        var m = StoreLink().Match(text);
        return m.Success ? (m.Groups["id"].Value.ToLowerInvariant(), text.Contains("microsoftedge.", StringComparison.OrdinalIgnoreCase)) : null;
    }

    /// <summary>The store's own update service, which says where the newest package is.</summary>
    public static string UpdateUrl(string id, bool edge, string engineVersion, string installed = "0")
    {
        var x = Uri.EscapeDataString($"id={id}&v={installed}&uc");
        return edge
            ? $"https://edge.microsoft.com/extensionwebstorebase/v1/crx?response=updatecheck&prodversion={engineVersion}&acceptformat=crx3&x={x}"
            : $"https://clients2.google.com/service/update2/crx?response=updatecheck&prodversion={engineVersion}&acceptformat=crx3&x={x}";
    }

    /// <summary>Reads the update service's answer. Null when there is nothing newer.</summary>
    public static (string Url, string Version, string Sha256)? ParseUpdate(string xml, string id)
    {
        System.Xml.Linq.XDocument doc;
        try { doc = System.Xml.Linq.XDocument.Parse(xml); }
        catch (System.Xml.XmlException e) { throw new FormatException(e.Message, e); }
        var app = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "app" && (string?)e.Attribute("appid") == id);
        if (app?.Elements().FirstOrDefault(e => e.Name.LocalName == "updatecheck") is not { } u || (string?)u.Attribute("codebase") is not { } url) return null;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) throw new FormatException("The store gave an address that is not secure.");
        return (url, (string?)u.Attribute("version") ?? "", (string?)u.Attribute("hash_sha256") ?? "");
    }

    /// <summary>Checks the package and returns the zip archive in it. Throws FormatException when the signature is not right.</summary>
    public static (byte[] Zip, string Id, string Key) Open(byte[] file, string? expectedId)
    {
        const string bad = "This is not a valid extension package.";
        if (file.Length < 16 || !file.AsSpan(0, 4).SequenceEqual("Cr24"u8)) throw new FormatException(bad);
        if (BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(4)) != 3) throw new FormatException("Only packages in the CRX3 format can be installed.");
        long headerSize = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(8));
        if (headerSize > file.Length - 12) throw new FormatException(bad);
        var header = file.AsSpan(12, (int)headerSize).ToArray();
        var zip = file.AsSpan(12 + (int)headerSize).ToArray();

        var fields = Fields(header);
        var signed = fields.FirstOrDefault(f => f.Number == 10000).Data ?? throw new FormatException(bad);
        var idBytes = Fields(signed).FirstOrDefault(f => f.Number == 1).Data;
        if (idBytes is not { Length: 16 }) throw new FormatException(bad);
        var id = IdText(idBytes);
        if (expectedId != null && id != expectedId) throw new FormatException("The package is for another extension.");

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData("CRX3 SignedData\0"u8);
        var size = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(size, signed.Length);
        hash.AppendData(size);
        hash.AppendData(signed);
        hash.AppendData(zip);
        var digest = hash.GetHashAndReset();

        // The id is a hash of the developer's key, so that key's signature proves who made the package.
        foreach (var (number, data) in fields.Where(f => f.Number is 2 or 3))
        {
            var proof = Fields(data);
            var key = proof.FirstOrDefault(f => f.Number == 1).Data;
            var signature = proof.FirstOrDefault(f => f.Number == 2).Data;
            if (key == null || signature == null || !SHA256.HashData(key).AsSpan(0, 16).SequenceEqual(idBytes)) continue;
            try
            {
                bool ok;
                if (number == 2)
                {
                    using var rsa = RSA.Create();
                    rsa.ImportSubjectPublicKeyInfo(key, out _);
                    ok = rsa.VerifyHash(digest, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                }
                else
                {
                    using var ec = ECDsa.Create();
                    ec.ImportSubjectPublicKeyInfo(key, out _);
                    ok = ec.VerifyHash(digest, signature, DSASignatureFormat.Rfc3279DerSequence);
                }
                if (ok) return (zip, id, Convert.ToBase64String(key));
            }
            catch (CryptographicException) { }
        }
        throw new FormatException("The signature of the package is not right. It may be damaged or changed.");
    }

    public static string IdText(ReadOnlySpan<byte> id)
    {
        var s = new StringBuilder(32);
        foreach (var b in id) s.Append((char)('a' + (b >> 4))).Append((char)('a' + (b & 15)));
        return s.ToString();
    }

    /// <summary>The length-delimited fields of a protocol buffer.</summary>
    static List<(int Number, byte[] Data)> Fields(byte[] b)
    {
        var list = new List<(int, byte[])>();
        int i = 0;
        ulong Varint()
        {
            ulong v = 0;
            for (int shift = 0; shift < 64; shift += 7)
            {
                if (i >= b.Length) throw new FormatException("The package header is cut off.");
                byte x = b[i++];
                v |= (ulong)(x & 127) << shift;
                if (x < 128) return v;
            }
            throw new FormatException("The package header is damaged.");
        }
        while (i < b.Length)
        {
            ulong tag = Varint();
            switch (tag & 7)
            {
                case 0: Varint(); break;
                case 1: i += 8; break;
                case 5: i += 4; break;
                case 2:
                    ulong n = Varint();
                    if (n > (ulong)(b.Length - i)) throw new FormatException("The package header is cut off.");
                    list.Add(((int)(tag >> 3), b.AsSpan(i, (int)n).ToArray()));
                    i += (int)n;
                    break;
                default: throw new FormatException("The package header is damaged.");
            }
        }
        return list;
    }

    const long MaxUnpacked = 600L << 20;

    /// <summary>Unpacks into an empty folder. Files can't end up outside it.</summary>
    public static void Unpack(byte[] zip, string folder)
    {
        try
        {
            using var z = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
            if (z.Entries.Count > 50_000 || z.Entries.Sum(e => e.Length) > MaxUnpacked) throw new FormatException("The package is too big.");
            Directory.CreateDirectory(folder);
            z.ExtractToDirectory(folder);
        }
        catch (InvalidDataException e) { throw new FormatException(e.Message, e); }
    }

    static readonly JsonDocumentOptions Relaxed = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    static JsonObject Manifest(string folder)
    {
        var path = Path.Combine(folder, "manifest.json");
        if (!File.Exists(path)) throw new FormatException("There is no manifest.json in this folder.");
        try { return JsonNode.Parse(File.ReadAllText(path), null, Relaxed) as JsonObject ?? throw new FormatException("The manifest is not readable."); }
        catch (JsonException e) { throw new FormatException(e.Message, e); }
    }

    static IEnumerable<string> Strings(JsonNode? n) =>
        n is JsonArray a ? a.OfType<JsonValue>().Select(v => v.TryGetValue<string>(out var s) ? s : "").Where(s => s.Length > 0) : [];

    static string Text(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";

    static bool IsPattern(string p) => p == "<all_urls>" || p.Contains("://", StringComparison.Ordinal);
    /// <summary>
    /// "activeTab" gives an extension the page when its toolbar button is pressed. The engine has no such button, so it becomes a lasting
    /// permission: to change all pages when the extension puts scripts into pages, otherwise only to see the address and title of the tabs.
    /// </summary>
    static bool ChangesPages(JsonObject m, List<string> permissions) => permissions.Contains("activeTab") && (permissions.Contains("scripting") || !IsV3(m));
    static bool IsV3(JsonObject m) => m["manifest_version"] is JsonValue v && v.TryGetValue<int>(out int n) && n >= 3;

    public static ExtensionInfo Read(string folder, string language)
    {
        var m = Manifest(folder);
        string Local(string s)
        {
            if (!s.StartsWith("__MSG_", StringComparison.Ordinal) || !s.EndsWith("__", StringComparison.Ordinal)) return s;
            foreach (var code in new[] { language, Text(m["default_locale"]), "en" })
            {
                var file = Path.Combine(folder, "_locales", Path.GetFileName(code), "messages.json");
                if (code.Length == 0 || !File.Exists(file)) continue;
                try
                {
                    if (JsonNode.Parse(File.ReadAllText(file), null, Relaxed) is JsonObject o
                        && o.FirstOrDefault(p => p.Key.Equals(s[6..^2], StringComparison.OrdinalIgnoreCase)).Value is JsonObject e && Text(e["message"]) is { Length: > 0 } t) return t;
                }
                catch (JsonException) { }
            }
            return s;
        }
        var permissions = Strings(m["permissions"]).Where(p => !IsPattern(p)).ToList();
        var sites = Strings(m["permissions"]).Where(IsPattern).Concat(Strings(m["host_permissions"]))
            .Concat((m["content_scripts"] as JsonArray ?? []).OfType<JsonObject>().SelectMany(c => Strings(c["matches"]))).Distinct().ToList();
        if (ChangesPages(m, permissions) && !sites.Contains("<all_urls>")) sites.Insert(0, "<all_urls>");
        JsonElement? theme = m["theme"] is JsonObject t ? JsonSerializer.SerializeToElement(t) : null;
        return new(Local(Text(m["name"])), Text(m["version"]), Local(Text(m["description"])), permissions, sites, theme);
    }

    public const string ShimName = "netsurfer-shim.js";

    /// <summary>What an extension asks for later, while it runs.</summary>
    public static (List<string> Permissions, List<string> Sites) Optional(string folder)
    {
        var m = Manifest(folder);
        var all = Strings(m["optional_permissions"]).ToList();
        return (all.Where(p => !IsPattern(p)).ToList(), all.Where(IsPattern).Concat(Strings(m["optional_host_permissions"])).ToList());
    }

    /// <summary>The key that decides the id of an extension, when its manifest has one.</summary>
    public static string? KeyOf(string folder) => Text(Manifest(folder)["key"]) is { Length: > 0 } k ? k : null;

    public static string IdOf(string key)
    {
        try { return IdText(SHA256.HashData(Convert.FromBase64String(key)).AsSpan(0, 16)); }
        catch (FormatException e) { throw new FormatException("The key in the manifest is not right.", e); }
    }

    /// <summary>A new key, for an extension that has none. Without one its id, and so its saved data, would depend on the folder it is in.</summary>
    public static string NewKey()
    {
        using var rsa = RSA.Create(2048);
        return Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo());
    }

    /// <summary>
    /// Makes an unpacked extension ready for the engine. It keeps its id, it stays out of NetSurfer's own pages, and a script goes in front of its
    /// background script that passes toolbar, side panel and shortcut requests to NetSurfer. The engine can't ask for optional permissions,
    /// so they are given here, and that script lets NetSurfer ask the user before the extension hears that it has them.
    /// </summary>
    public static void Prepare(string folder, string key, string shim)
    {
        var m = Manifest(folder);
        m["key"] = key;
        m.Remove("update_url");
        foreach (var c in (m["content_scripts"] as JsonArray ?? []).OfType<JsonObject>()) ListOf(c, "exclude_matches").Add(AddressResolver.InternalBase + "*");

        var permissions = Strings(m["permissions"]).ToList();
        var hosts = IsV3(m) ? "host_permissions" : "permissions";
        void Give(string list, string permission) { if (!Strings(m[list]).Contains(permission)) ListOf(m, list).Add(permission); }
        if (ChangesPages(m, permissions)) Give(hosts, "<all_urls>");
        else if (permissions.Contains("activeTab")) Give("permissions", "tabs");
        var (later, sites) = Optional(folder);
        foreach (var p in later) Give("permissions", p);
        foreach (var p in sites) Give(hosts, p);
        m.Remove("optional_permissions");
        m.Remove("optional_host_permissions");

        File.WriteAllText(Path.Combine(folder, ShimName), shim);
        if (m["background"] is JsonObject b)
        {
            if (Text(b["service_worker"]) is { Length: > 0 } worker)
            {
                // In the same folder as the real script, because that is where its own relative addresses start.
                worker = worker.TrimStart('/');
                int slash = worker.LastIndexOf('/') + 1;
                var wrapper = worker[..slash] + "netsurfer-worker.js";
                string first = JsonSerializer.Serialize("/" + ShimName), second = JsonSerializer.Serialize("/" + worker);
                File.WriteAllText(Inside(folder, wrapper), Text(b["type"]) == "module" ? $"import {first};\nimport {second};\n" : $"importScripts({first});\nimportScripts({second});\n");
                b["service_worker"] = wrapper;
            }
            else if (b["scripts"] is JsonArray scripts) scripts.Insert(0, ShimName);
        }
        File.WriteAllText(Path.Combine(folder, "manifest.json"), m.ToJsonString(new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        // The store's own checksums. The engine refuses a loose extension that has them.
        var meta = Path.Combine(folder, "_metadata");
        if (Directory.Exists(meta)) Directory.Delete(meta, true);
    }

    static JsonArray ListOf(JsonObject o, string name)
    {
        if (o[name] is not JsonArray list) o[name] = list = [];
        return list;
    }

    /// <summary>A path inside the folder. Refuses one that leads out of it.</summary>
    static string Inside(string folder, string path)
    {
        var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, path.TrimStart('/', '\\')));
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full : throw new FormatException("The manifest names a file outside the extension.");
    }

    /// <summary>The keyboard shortcuts of an extension, for example "save" and "Ctrl+Shift+U".</summary>
    public static List<(string Name, string Keys)> Commands(string folder) =>
        (Manifest(folder)["commands"] as JsonObject ?? []).Select(p => (p.Key, (p.Value as JsonObject)?["suggested_key"] switch
        {
            JsonObject k => Text(k["windows"]) is { Length: > 0 } w ? w : Text(k["default"]),
            var k => Text(k),
        })).Where(c => c.Item2.Length > 0).ToList();

    /// <summary>The page behind the toolbar button, the options page and the best icon, as paths in the folder.</summary>
    public static (string Popup, string Options, string? Icon) Parts(string folder)
    {
        var m = Manifest(folder);
        var action = m["action"] as JsonObject ?? m["browser_action"] as JsonObject ?? m["page_action"] as JsonObject;
        var options = Text((m["options_ui"] as JsonObject)?["page"]) is { Length: > 0 } o ? o : Text(m["options_page"]);
        string? icon = null;
        foreach (var node in new[] { m["icons"], action?["default_icon"] })
        {
            if (icon != null) break;
            icon = node is JsonObject sizes
                ? sizes.Select(p => (Size: int.TryParse(p.Key, out int n) ? n : 0, File: Text(p.Value))).Where(p => p.File.Length > 0)
                    .OrderBy(p => p.Size >= 32 ? p.Size : 1000 - p.Size).Select(p => p.File).FirstOrDefault()
                : Text(node) is { Length: > 0 } one ? one : null;
        }
        if (icon != null)
        {
            icon = Inside(folder, icon) is var full && File.Exists(full) ? full : null;
        }
        return (Text(action?["default_popup"]).TrimStart('/'), options.TrimStart('/'), icon);
    }
}
