using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using NetSurfer.Core;

namespace NetSurfer;

/// <summary>An installed extension, as kept in extensions.json.</summary>
sealed class Extension
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>"chrome", "edge", "file", "folder", or the name of the package in NetSurfer itself.</summary>
    public string From { get; set; } = "";
    /// <summary>The folder it was loaded from, for an extension that is being developed.</summary>
    public string Source { get; set; } = "";
    /// <summary>Its own folder, under Extensions.</summary>
    public string Folder { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public bool ShowButton { get; set; } = true;
    public List<string> Permissions { get; set; } = [];
    public List<string> Sites { get; set; } = [];
    /// <summary>What it may ask for while it runs, and what the user has allowed.</summary>
    public List<string> Later { get; set; } = [];
    public List<string> Allowed { get; set; } = [];

    internal Bitmap? Icon;
    internal string Options = "", Popup = "";
    internal List<(string Name, Keys Keys)> Shortcuts = [];
    internal string Badge = "";
    internal Color BadgeColor = Color.FromArgb(90, 90, 90);
    internal string Page(string path) => path.StartsWith("chrome-extension:", StringComparison.Ordinal) ? path : $"chrome-extension://{Id}/{path.TrimStart('/')}";
}

/// <summary>Installs Chrome extensions into the engine, and does for them what the engine leaves to the browser: buttons, popups, the side panel, badges and shortcuts.</summary>
sealed class Extensions : IDisposable
{
    /// <summary>The extensions that come with NetSurfer. Bookmarks updates itself from its own site, the others by others from the Chrome Web Store.</summary>
    const string AdBlocker = "ublock-origin-lite";
    static readonly (string Name, string File, string? Key, string? UpdateUrl)[] Included =
    [
        ("netsurfer-bookmarks", "netsurfer-bookmarks.crx", null, "https://bookmarks.netsurferbrowser.com/netsurfer-bookmarks-updates.xml"),
        // This key only fixes the id. The vault of CipherSeal belongs to the id, so it must never change.
        ("cipherseal", "cipherseal.zip", "MIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8AMIIBCgKCAQEA32po98xMJXc4VCVOKe4w8bF+lmNfI4LwUO/qZt7RpFPm+zILzr0pfrWWRwrKhvZ18bQhaVnW4tFBKKquLYIf/libpT0ZFLF/E1NGXZ+X4dfBWhFGItgIER5bjhEPtkwYU26YggsjIN/FtxsJ3OThwpeldRjUSmvozueld9n8y8Xl2bM1ZIqQ0pCPagWI9BeqWwt729YHIUJcxvH/vSYIbxafUzxDeHuniDcVT1/wOTgSPM8ac4WfUhkrh3KG3Vmrhs4WvWAIIqZnd0yDaBU8tiDtGMcdkZ8LDtZ/+DLcBTOgS4vPIaQbtmlWwRzVA1K3FUG87srZfoqmp1J12lTd1QIDAQAB", null),
        // By others, under the GPL, and packed as it came from the store: see THIRD-PARTY-NOTICES.txt.
        ("litewarden", "litewarden.crx", null, "chrome"),
        (AdBlocker, "ublock-origin-lite.crx", null, "chrome"),
    ];

    sealed class State
    {
        public List<Extension> Items { get; set; } = [];
        /// <summary>Included extensions that the user has removed, so that they stay away.</summary>
        public List<string> Removed { get; set; } = [];
    }

    static readonly string Shim = ReadShim();
    // The first test keeps this out of web pages: they can't see that it is there.
    public static readonly string PageScript = $"if (location.protocol === 'chrome-extension:') {{ {Shim} }}";
    public static readonly string HostedScript = $"if (location.protocol === 'chrome-extension:') {{ globalThis.__netsurferHosted = true; {Shim} }}";

    readonly NsApp _app;
    readonly string _folder, _file;
    readonly State _state;
    readonly Dictionary<string, Helper> _helpers = [];
    static readonly HttpClient Http = new(new SocketsHttpHandler { MaxAutomaticRedirections = 5 }) { Timeout = TimeSpan.FromMinutes(5), MaxResponseContentBufferSize = 300 << 20 };
    CoreWebView2Profile? _profile;
    Task? _start;
    bool _again, _disposed;

    /// <summary>A profile that still works. The object ends with the view that it came from.</summary>
    CoreWebView2Profile Profile
    {
        get
        {
            foreach (var h in _helpers.Values) if (h.View is { IsDisposed: false, CoreWebView2: { } core }) return core.Profile;
            foreach (var w in _app.Windows) if (!w.IsPrivate) foreach (var t in w.Tabs) if (t.Core is { } core) return core.Profile;
            return _profile ?? throw new InvalidOperationException("The engine has not started.");
        }
    }

    public Extensions(NsApp app, string folder, string file)
    {
        (_app, _folder, _file) = (app, folder, file);
        _state = Load();
        foreach (var x in Items) ReadParts(x);
    }

    public IReadOnlyList<Extension> Items => _state.Items;
    /// <summary>An extension, its badge or its button has changed.</summary>
    public event Action? Changed;
    /// <summary>Set by tests, to answer the questions that would otherwise be asked in a window.</summary>
    internal Func<string, bool>? Answer { get; set; }
    /// <summary>Ends when the installed extensions are in the engine.</summary>
    internal Task Ready => _start ?? Task.CompletedTask;

    static string ReadShim()
    {
        using var r = new StreamReader(Packed("shim.js"));
        return r.ReadToEnd();
    }

    /// <summary>A build can leave a package out with -p:LeaveOut.</summary>
    internal static bool IsPacked(string name) => Assembly.GetExecutingAssembly().GetManifestResourceInfo("ext." + name) != null;
    static Stream Packed(string name) => Assembly.GetExecutingAssembly().GetManifestResourceStream("ext." + name) ?? throw new FileNotFoundException(name);

    State Load()
    {
        if (!File.Exists(_file)) return new();
        try
        {
            var s = JsonSerializer.Deserialize<State>(File.ReadAllText(_file)) ?? new();
            s.Items = (s.Items ?? []).Where(x => x is { Id.Length: 32, Folder.Length: > 0 } && x.Folder == Path.GetFileName(x.Folder) && File.Exists(Path.Combine(_folder, x.Folder, "manifest.json"))).ToList();
            s.Removed ??= [];
            return s;
        }
        catch (JsonException) { SafeFile.KeepBad(_file); return new(); }
    }

    void Save() => NsApp.TrySave(() => SafeFile.Write(_file, JsonSerializer.Serialize(_state, new JsonSerializerOptions { WriteIndented = true })));

    void ReadParts(Extension x)
    {
        try
        {
            var folder = Path.Combine(_folder, x.Folder);
            var (popup, options, icon) = Crx.Parts(folder);
            (x.Popup, x.Options) = (popup, options);
            x.Shortcuts = Crx.Commands(folder).Select(c => (c.Name, Keys: ParseKeys(c.Keys))).Where(c => c.Keys != Keys.None).ToList();
            if (icon != null)
            {
                using var s = new MemoryStream(File.ReadAllBytes(icon));
                using var b = new Bitmap(s);
                x.Icon = new Bitmap(b);
            }
        }
        catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException or ArgumentException) { }
    }

    internal static Keys ParseKeys(string text)
    {
        var k = Keys.None;
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries))
        {
            k |= part switch
            {
                "Ctrl" => Keys.Control, "Alt" => Keys.Alt, "Shift" => Keys.Shift,
                "Comma" => Keys.Oemcomma, "Period" => Keys.OemPeriod, "PageUp" => Keys.PageUp, "PageDown" => Keys.PageDown,
                [>= '0' and <= '9'] => Keys.D0 + (part[0] - '0'),
                _ => Enum.TryParse<Keys>(part, true, out var one) && part.Length > 0 && !char.IsDigit(part[0]) ? one : Keys.None,
            };
        }
        return (k & Keys.KeyCode) == Keys.None || (k & (Keys.Control | Keys.Alt)) == 0 && (k & Keys.KeyCode) is < Keys.F1 or > Keys.F12 ? Keys.None : k;
    }

    // ---- Start ----

    /// <summary>Called when a view is ready. The first one that isn't private brings the profile, which the extensions live in.</summary>
    public void Start(CoreWebView2Profile? profile)
    {
        if (profile == null || _disposed) return;
        _profile = profile;
        // Once is enough, unless the window was closed too early.
        if (_start != null && !(_start.IsCompleted && _again)) return;
        _start = StartAsync();
    }

    async Task StartAsync()
    {
        (_again, Problem) = (false, "");
        try
        {
            foreach (var (name, file, key, _) in Included)
            {
                if (_state.Removed.Contains(name) || !IsPacked(file)) continue;
                try { await IncludeAsync(name, file, key); }
                catch (Exception e) when (e is FormatException || IsEngineError(e)) { Failed(name, e); }
            }
            var there = (await Profile.GetBrowserExtensionsAsync()).ToDictionary(e => e.Id);
            // Left from the last time. What the user chose is in the profile of the engine by now.
            if (_cookies == null) foreach (var e in there.Values.Where(e => e.Name == CookieToolName)) try { await e.RemoveAsync(); } catch (Exception x) when (IsEngineError(x)) { }
            foreach (var x in Items.ToList())
            {
                try
                {
                    if (!there.TryGetValue(x.Id, out var e)) e = await Profile.AddBrowserExtensionAsync(Path.Combine(_folder, x.Folder));
                    if (e.IsEnabled != x.Enabled) await e.EnableAsync(x.Enabled);
                }
                catch (Exception e) when (IsEngineError(e)) { Failed(x.Name, e); }
            }
            RemoveOldFolders();
            foreach (var x in Items.Where(x => x.Enabled)) await HelpAsync(x);
        }
        catch (Exception e) when (IsEngineError(e)) { if (!_disposed) Failed("", e); }
        Changed?.Invoke();
    }

    static bool IsEngineError(Exception e) => e is System.Runtime.InteropServices.COMException or InvalidOperationException or ArgumentException or IOException or NotImplementedException or ObjectDisposedException or UnauthorizedAccessException;

    /// <summary>The last thing that went wrong, for the Extensions window.</summary>
    public string Problem { get; private set; } = "";
    void Failed(string name, Exception e) => (_again, Problem) = (true, name.Length > 0 ? $"{name}: {e.Message}" : e.Message);

    async Task IncludeAsync(string name, string file, string? key)
    {
        using var s = Packed(file);
        using var m = new MemoryStream();
        s.CopyTo(m);
        var (version, id) = await Task.Run(() => (PackageVersion(m.ToArray()), PackageId(m.ToArray(), key)));
        var have = Items.FirstOrDefault(x => x.From == name || x.Id == id);
        if (have != null && !IsNewer(version, have.Version))
        {
            // The user had it from the store already. From now on it counts as included, so that it stays away once removed.
            if (have.From != name) { have.From = name; Save(); }
            return;
        }
        bool off = have is { Enabled: false };
        await InstallAsync(m.ToArray(), name, "", null, key, false);
        if (off && Items.FirstOrDefault(x => x.Id == id) is { } now) await EnableAsync(now, false);
    }

    static string PackageId(byte[] package, string? key) =>
        package.AsSpan(0, 4).SequenceEqual("Cr24"u8) ? Crx.IdOf(Crx.Open(package, null).Key) : key == null ? "" : Crx.IdOf(key);

    static string PackageVersion(byte[] package)
    {
        if (package.AsSpan(0, 4).SequenceEqual("Cr24"u8)) package = Crx.Open(package, null).Zip;
        using var z = new ZipArchive(new MemoryStream(package));
        using var s = (z.Entries.FirstOrDefault(e => e.FullName.TrimStart('.', '/') == "manifest.json") ?? throw new FormatException("There is no manifest.json.")).Open();
        using var d = JsonDocument.Parse(s);
        return d.RootElement.GetProperty("version").GetString() ?? "";
    }

    internal static bool IsNewer(string a, string b) =>
        Version.TryParse(a.Contains('.') ? a : a + ".0", out var x) && (!Version.TryParse(b.Contains('.') ? b : b + ".0", out var y) || x > y);

    void RemoveOldFolders()
    {
        if (!Directory.Exists(_folder)) return;
        foreach (var d in Directory.GetDirectories(_folder).Where(d => Items.All(x => x.Folder != Path.GetFileName(d))))
            try { Directory.Delete(d, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // ---- Install, update, remove ----

    async Task<byte[]?> DownloadAsync(string updateUrl, string id, string installed)
    {
        if (Crx.ParseUpdate(await Http.GetStringAsync(updateUrl), id) is not { } u || (installed != "0" && !IsNewer(u.Version, installed))) return null;
        var file = await Http.GetByteArrayAsync(u.Url);
        if (u.Sha256.Length > 0 && !Convert.ToHexString(SHA256.HashData(file)).Equals(u.Sha256, StringComparison.OrdinalIgnoreCase)) throw new FormatException("The download is damaged.");
        return file;
    }

    static string EngineVersion => CoreWebView2Environment.GetAvailableBrowserVersionString().Split(' ')[0];

    /// <summary>Installs from a store page address or an id. Returns null when the user says no.</summary>
    public async Task<string?> InstallFromStoreAsync(string link)
    {
        if (Crx.FromStore(link) is not { } s) throw new FormatException(_app.Lang["x.ext.badLink"]);
        var file = await DownloadAsync(Crx.UpdateUrl(s.Id, s.Edge, EngineVersion), s.Id, "0") ?? throw new FormatException(_app.Lang["x.ext.notFound"]);
        return await InstallAsync(file, s.Edge ? "edge" : "chrome", "", s.Id, null, true);
    }

    public async Task<string?> InstallFileAsync(string path) => await InstallAsync(await File.ReadAllBytesAsync(path), "file", "", null, null, true);

    /// <summary>Copies an unpacked extension. Loading the same folder again brings in the changes.</summary>
    public async Task<string?> InstallFolderAsync(string path)
    {
        path = Path.GetFullPath(path);
        if (!File.Exists(Path.Combine(path, "manifest.json"))) throw new FormatException(_app.Lang["x.ext.noManifest"]);
        return await InstallAsync(null, "folder", path, null, null, true);
    }

    async Task<string?> InstallAsync(byte[]? package, string from, string source, string? expectedId, string? key, bool ask)
    {
        var name = Guid.NewGuid().ToString("N");
        var folder = Path.Combine(_folder, name);
        bool keep = false;
        try
        {
            string id = "";
            var before = Items.FirstOrDefault(x => source.Length > 0 && x.Source == source);
            await Task.Run(() =>
            {
                if (package == null) CopyFolder(source, folder);
                else if (package.AsSpan(0, Math.Min(4, package.Length)).SequenceEqual("Cr24"u8))
                {
                    var c = Crx.Open(package, expectedId);
                    key = c.Key;
                    Crx.Unpack(c.Zip, folder);
                }
                else Crx.Unpack(package, folder);
                key ??= Crx.KeyOf(folder) ?? (before == null ? null : Crx.KeyOf(Path.Combine(_folder, before.Folder))) ?? Crx.NewKey();
                id = Crx.IdOf(key);
            });
            var info = Crx.Read(folder, _app.Lang.Code);
            if (info.ChromeTheme is { } t) { _app.AddChromeTheme(info.Name, t, folder); return info.Name; }

            var old = Items.FirstOrDefault(x => x.Id == id);
            var (later, laterSites) = Crx.Optional(folder);
            // An update may go on without a question when it wants nothing new.
            bool wantsMore = old == null || info.Permissions.Except(old.Permissions).Any() || info.Sites.Except(old.Sites).Any();
            if (ask && wantsMore && !Ask(Question(info, later.Count + laterSites.Count > 0))) return null;

            Crx.Prepare(folder, key!, Shim);
            await StopHelpAsync(id);
            CoreWebView2BrowserExtension e;
            // The engine gives no reason, only a number that says something else.
            try { e = await Profile.AddBrowserExtensionAsync(folder); }
            catch (System.Runtime.InteropServices.COMException x) when (ask) { throw new FormatException(_app.Lang["x.ext.refused"], x); }
            if (e.Id != id) throw new FormatException("The engine gave the extension another id.");
            keep = true;
            var added = new Extension
            {
                Id = id, Name = e.Name.Length > 0 ? e.Name : info.Name, Version = info.Version, Description = info.Description, From = from, Source = source, Folder = name,
                Permissions = [.. info.Permissions], Sites = [.. info.Sites], Later = [.. later, .. laterSites],
                Allowed = old?.Allowed ?? [], ShowButton = old?.ShowButton ?? true,
            };
            ReadParts(added);
            int at = old == null ? _state.Items.Count : _state.Items.IndexOf(old);
            if (old != null) _state.Items.RemoveAt(at);
            _state.Items.Insert(at, added);
            _state.Removed.Remove(from);
            Save();
            if (!e.IsEnabled) await e.EnableAsync(true);
            await HelpAsync(added);
            RemoveOldFolders();
            Changed?.Invoke();
            return added.Name;
        }
        finally { if (!keep) try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    }

    static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.EnumerateFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.EnumerateDirectories(from))
            if (Path.GetFileName(d) is var n && n is not ("node_modules" or ".git")) CopyFolder(d, Path.Combine(to, n));
    }

    string Question(ExtensionInfo i, bool mayAskLater)
    {
        var l = _app.Lang;
        var lines = new List<string>();
        bool all = i.Sites.Any(s => s is "<all_urls>" or "*://*/*" or "http://*/*" or "https://*/*");
        if (all) lines.Add(l["x.ext.allSites"]);
        else if (i.Sites.Count > 0) lines.Add(l["x.ext.someSites"] + " " + string.Join(", ", i.Sites.Select(HostOf).Distinct().Take(6)) + (i.Sites.Count > 6 ? " ..." : ""));
        foreach (var (p, key) in new[] { ("tabs", "x.ext.p.tabs"), ("activeTab", "x.ext.p.tabs"), ("cookies", "x.ext.p.cookies"), ("webRequest", "x.ext.p.requests"), ("declarativeNetRequest", "x.ext.p.block"), ("clipboardRead", "x.ext.p.clipboard"), ("proxy", "x.ext.p.proxy") })
            if (i.Permissions.Contains(p) && !lines.Contains(l[key])) lines.Add(l[key]);
        if (lines.Count == 0) lines.Add(l["x.ext.p.none"]);
        if (mayAskLater) lines.Add(l["x.ext.p.later"]);
        return string.Format(l["x.ext.ask"], i.Name, i.Version) + "\n\n" + string.Join("\n", lines.Select(s => "\u2022 " + s));
    }

    static string HostOf(string pattern) => pattern.Split("://") is [_, var rest] ? rest.Split('/')[0] : pattern;

    bool Ask(string question) => Answer?.Invoke(question)
        ?? MessageBox.Show(_app.LastWindow, question, "NetSurfer", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    /// <summary>Brings the extensions up to date and returns the names of those that changed.</summary>
    public async Task<List<string>> UpdateAsync()
    {
        var done = new List<string>();
        foreach (var x in Items.ToList())
        {
            string? url = Included.FirstOrDefault(i => i.Name == x.From).UpdateUrl;
            if (x.From is "chrome" or "edge" || url == "chrome") url = Crx.UpdateUrl(x.Id, x.From == "edge", EngineVersion, x.Version);
            if (url == null) continue;
            bool was = x.Enabled;
            if (await DownloadAsync(url, x.Id, x.Version) is not { } file || await InstallAsync(file, x.From, "", x.Id, null, true) is not { } name) continue;
            done.Add(name);
            if (!was && Items.FirstOrDefault(i => i.Id == x.Id) is { } now) await EnableAsync(now, false);
        }
        return done;
    }

    async Task<CoreWebView2BrowserExtension?> InEngineAsync(string id) => (await Profile.GetBrowserExtensionsAsync()).FirstOrDefault(e => e.Id == id);

    public async Task EnableAsync(Extension x, bool on)
    {
        if (await InEngineAsync(x.Id) is { } e) await e.EnableAsync(on);
        x.Enabled = on;
        x.Badge = "";
        Save();
        if (on) await HelpAsync(x); else await StopHelpAsync(x.Id);
        Changed?.Invoke();
    }

    public void ShowButton(Extension x, bool on)
    {
        x.ShowButton = on;
        Save();
        Changed?.Invoke();
    }

    public async Task RemoveAsync(Extension x)
    {
        await StopHelpAsync(x.Id);
        if (await InEngineAsync(x.Id) is { } e) await e.RemoveAsync();
        _state.Items.Remove(x);
        if (Included.Any(i => i.Name == x.From) && !_state.Removed.Contains(x.From)) _state.Removed.Add(x.From);
        Save();
        RemoveOldFolders();
        Changed?.Invoke();
    }

    /// <summary>Puts back an included extension that was removed.</summary>
    public async Task RestoreIncludedAsync()
    {
        foreach (var (name, file, key, _) in Included)
            if (IsPacked(file) && _state.Removed.Remove(name)) await IncludeAsync(name, file, key);
        Save();
    }
    public bool CanRestore => Included.Any(i => IsPacked(i.File) && _state.Removed.Contains(i.Name));

    // ---- Talking to a running extension ----

    /// <summary>
    /// A page of the extension that is never shown. Through it NetSurfer reaches the extension and its background script.
    /// </summary>
    sealed class Helper(Form host, WebView2 view) : IDisposable
    {
        public WebView2 View => view;
        public void Dispose() { view.Dispose(); host.Dispose(); }
    }

    const string CookieToolName = "NetSurfer site cookies";
    Task<Helper>? _cookies;

    /// <summary>
    /// Changes at once whether the pages of a site may use the cookies of other sites. The engine lets only an extension do that while it runs,
    /// so NetSurfer adds one of its own, which has no scripts and is removed at the next start. See <see cref="CookieBlocking"/>.
    /// </summary>
    public async Task SetCookiesAsync(string pattern, bool allow)
    {
        if (_cookies is { IsFaulted: true }) _cookies = null;
        var h = await (_cookies ??= StartCookieToolAsync());
        var details = JsonSerializer.Serialize(new { primaryPattern = "<all_urls>", secondaryPattern = pattern, setting = allow ? "allow" : "block" });
        if (await EvaluateAsync(h.View.CoreWebView2, $"chrome.contentSettings.cookies.set({details}).then(() => 'ok')") != "ok") throw new InvalidOperationException("The engine refused the change.");
    }

    /// <summary>The shield also turns uBlock Origin Lite off or on for a site. It has its own list of sites, with 0 for no filtering.</summary>
    public async Task BlockAdsAsync(string host, bool on)
    {
        if (Items.FirstOrDefault(x => x.From == AdBlocker && x.Enabled) is not { } x || !_helpers.TryGetValue(x.Id, out var h) || h.View.CoreWebView2 is not { } core) return;
        var level = on ? "await chrome.runtime.sendMessage({ what: 'getDefaultFilteringMode' })" : "0";
        await EvaluateAsync(core, $"(async () => {{ await chrome.runtime.sendMessage({{ what: 'setFilteringMode', hostname: {JsonSerializer.Serialize(host)}, level: {level} }}); return 1 }})()");
    }

    async Task<Helper> StartCookieToolAsync()
    {
        var folder = Path.Combine(_folder, "..", "Engine tools", "Cookies");
        folder = Path.GetFullPath(folder);
        SafeFile.Write(Path.Combine(folder, "manifest.json"), JsonSerializer.Serialize(new { manifest_version = 3, name = CookieToolName, version = "1", permissions = new[] { "contentSettings" } }));
        SafeFile.Write(Path.Combine(folder, "page.html"), "<!DOCTYPE html><title></title>");
        var e = await Profile.AddBrowserExtensionAsync(folder);
        var view = new WebView2 { Size = new Size(200, 200) };
        var host = new Form { ShowInTaskbar = false };
        host.Controls.Add(view);
        var h = new Helper(host, view);
        _ = host.Handle;
        _ = view.Handle;
        try
        {
            await _app.InitViewAsync(view, false, true);
            var loaded = new TaskCompletionSource();
            view.CoreWebView2.NavigationCompleted += (_, _) => loaded.TrySetResult();
            view.CoreWebView2.Navigate($"chrome-extension://{e.Id}/page.html");
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(10));
            if (_disposed) throw new ObjectDisposedException(nameof(Extensions));
            return h;
        }
        catch { h.Dispose(); throw; }
    }

    async Task HelpAsync(Extension x)
    {
        if (_disposed || _helpers.ContainsKey(x.Id)) return;
        var view = new WebView2 { Size = new Size(200, 200) };
        var host = new Form { ShowInTaskbar = false };
        host.Controls.Add(view);
        var h = _helpers[x.Id] = new Helper(host, view);
        _ = host.Handle;
        _ = view.Handle;
        try
        {
            await _app.InitViewAsync(view, false, true);
            if (_disposed) return;
            var core = view.CoreWebView2;
            core.NewWindowRequested += (_, e) => { e.Handled = true; OpenTab(e.Uri); };
            var loaded = new TaskCompletionSource();
            core.NavigationCompleted += (_, _) => loaded.TrySetResult();
            core.Navigate(x.Page("manifest.json"));
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        catch (Exception e) when (IsEngineError(e) || e is TimeoutException) { if (_helpers.Remove(x.Id)) h.Dispose(); if (!_disposed) Failed(x.Name, e); }
    }

    Task StopHelpAsync(string id)
    {
        if (_helpers.Remove(id, out var h)) h.Dispose();
        foreach (var w in _app.Windows) w.ExtensionStopped(id);
        return Task.CompletedTask;
    }

    static async Task<string?> EvaluateAsync(CoreWebView2 core, string code, string? session = null)
    {
        var args = JsonSerializer.Serialize(new { expression = code, awaitPromise = true, returnByValue = true, userGesture = true });
        var json = await (session == null ? core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", args) : core.CallDevToolsProtocolMethodForSessionAsync(session, "Runtime.evaluate", args));
        using var d = JsonDocument.Parse(json);
        return d.RootElement.GetProperty("result").TryGetProperty("value", out var v) && !d.RootElement.TryGetProperty("exceptionDetails", out _) ? v.ToString() : null;
    }

    /// <summary>Runs code in the background script, which is where an extension listens for its button and its shortcuts.</summary>
    async Task<bool> InBackgroundAsync(Extension x, string code)
    {
        if (!_helpers.TryGetValue(x.Id, out var h) || h.View.CoreWebView2 is not { } core) return false;
        // The script may be asleep. A message to it starts it.
        await EvaluateAsync(core, "navigator.serviceWorker?.getRegistration('/').then(r => r?.active?.postMessage('netsurfer')).then(() => 1)");
        for (int i = 0; i < 20; i++)
        {
            using var d = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Target.getTargets", "{}"));
            foreach (var t in d.RootElement.GetProperty("targetInfos").EnumerateArray())
            {
                if (t.GetProperty("type").GetString() is not ("service_worker" or "background_page") || !t.GetProperty("url").GetString()!.StartsWith(x.Page(""), StringComparison.Ordinal)) continue;
                using var a = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Target.attachToTarget", JsonSerializer.Serialize(new { flatten = true, targetId = t.GetProperty("targetId").GetString() })));
                var session = a.RootElement.GetProperty("sessionId").GetString()!;
                try { if (await EvaluateAsync(core, code, session) != null) return true; }
                finally { await core.CallDevToolsProtocolMethodAsync("Target.detachFromTarget", JsonSerializer.Serialize(new { sessionId = session })); }
            }
            await Task.Delay(100);
        }
        return false;
    }

    /// <summary>What Chrome does when a toolbar button is clicked: a popup, the side panel, or an event for the extension.</summary>
    public async Task PressAsync(Extension x, MainForm window, Rectangle button)
    {
        try
        {
            if (!_helpers.TryGetValue(x.Id, out var h) || h.View.CoreWebView2 is not { } core) return;
            _app.LastWindow = window;
            var answer = await EvaluateAsync(core, "__netsurfer.button()");
            if (answer == null || window.IsDisposed) return;
            using var d = JsonDocument.Parse(answer);
            var (popup, panel) = (d.RootElement.GetProperty("popup").GetString()!, d.RootElement.GetProperty("panel").GetString()!);
            if (popup.Length > 0) new ExtensionPopup(_app, x, window, button, x.Page(popup)).Show(window);
            else if (panel.Length > 0) window.ShowExtensionPanel(x, x.Page(panel), true);
            else await InBackgroundAsync(x, $"__netsurfer.click({d.RootElement.GetProperty("tab").GetInt64()})");
        }
        catch (Exception e) when (IsEngineError(e)) { }
    }

    /// <summary>Runs the extension command that has this shortcut.</summary>
    public bool Shortcut(Keys k, MainForm window)
    {
        if (window.IsPrivate) return false;
        foreach (var x in Items.Where(x => x.Enabled))
            foreach (var (name, keys) in x.Shortcuts)
            {
                if (keys != k) continue;
                _app.LastWindow = window;
                if (name.StartsWith("_execute_", StringComparison.Ordinal)) _ = PressAsync(x, window, Rectangle.Empty);
                else _ = Command(x, name);
                return true;
            }
        return false;

        async Task Command(Extension x, string name)
        {
            try { await InBackgroundAsync(x, $"__netsurfer.command({JsonSerializer.Serialize(name)})"); }
            catch (Exception e) when (IsEngineError(e)) { }
        }
    }

    /// <summary>Opens a page that an extension asks for.</summary>
    public void OpenTab(string url)
    {
        if (!AddressResolver.IsWeb(url) && !url.StartsWith("chrome-extension://", StringComparison.Ordinal)) return;
        if (_app.LastWindow is { IsDisposed: false } w) w.OpenPage(url);
    }

    /// <summary>Answers a request from the script that NetSurfer adds to extensions. Null when it isn't from an installed extension.</summary>
    public string? Reply(string what, string origin, string body)
    {
        const string scheme = "chrome-extension://";
        if (!origin.StartsWith(scheme, StringComparison.Ordinal) || Items.FirstOrDefault(i => i.Id == origin[scheme.Length..] && i.Enabled) is not { } x) return null;
        JsonElement data;
        try { using var d = JsonDocument.Parse(body); data = d.RootElement.Clone(); }
        catch (JsonException) { return null; }
        if (data.ValueKind != JsonValueKind.Object) return null;
        string Get(string name) => data.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        List<string> Many(string name) => data.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToList() : [];
        var window = _app.LastWindow is { IsDisposed: false } w ? w : null;
        switch (what)
        {
            case "active": return JsonSerializer.Serialize(new { url = window?.ActiveTab?.Url ?? "" });
            case "panel":
                if (window == null) return null;
                window.BeginInvoke(async () =>
                {
                    if (!_helpers.TryGetValue(x.Id, out var h) || h.View.CoreWebView2 is not { } core) return;
                    var path = await EvaluateAsync(core, "chrome.sidePanel.getOptions({}).then(o => o.path || '')");
                    if (!string.IsNullOrEmpty(path) && !window.IsDisposed) window.ShowExtensionPanel(x, x.Page(path), false);
                });
                return "{}";
            case "badge":
                if (data.TryGetProperty("text", out _)) x.Badge = Get("text") is var t && t.Length > 5 ? t[..5] : Get("text");
                if (Rgb.Parse(Get("color")) is { } c) x.BadgeColor = Color.FromArgb(c.R, c.G, c.B);
                window?.BeginInvoke(() => Changed?.Invoke());
                return "{}";
            case "download":
                window?.BeginInvoke(() => OpenTab(Get("url")));
                return "{}";
            case "permission": return JsonSerializer.Serialize(new { ok = Permission(x, Get("what"), [.. Many("permissions"), .. Many("origins")]) });
            default: return null;
        }
    }

    bool Permission(Extension x, string what, List<string> wanted)
    {
        bool Has(string p) => x.Permissions.Contains(p) || x.Sites.Contains(p) || x.Sites.Contains("<all_urls>") && p.Contains("://", StringComparison.Ordinal) || x.Allowed.Contains(p);
        switch (what)
        {
            case "contains": return wanted.All(Has);
            case "remove":
                x.Allowed.RemoveAll(wanted.Contains);
                Save();
                return true;
            case "request":
                var ask = wanted.Where(p => !Has(p)).Distinct().ToList();
                if (ask.Count == 0) return true;
                // Only what its manifest announced.
                if (!ask.All(p => x.Later.Any(l => l == p || Covers(l, p)))) return false;
                if (!Ask(string.Format(_app.Lang["x.ext.more"], x.Name) + "\n\n" + string.Join("\n", ask.Take(12).Select(p => "\u2022 " + (p.Contains("://", StringComparison.Ordinal) ? HostOf(p) : p))))) return false;
                x.Allowed.AddRange(ask);
                Save();
                return true;
            default: return false;
        }
    }

    /// <summary>Whether a pattern such as https://*/* includes another one.</summary>
    internal static bool Covers(string wide, string narrow)
    {
        if (wide == "<all_urls>") return narrow.Contains("://", StringComparison.Ordinal);
        if (wide.Split("://") is not [var ws, var wr] || narrow.Split("://") is not [var ns, var nr]) return false;
        string wh = wr.Split('/')[0], nh = nr.Split('/')[0];
        return (ws == ns || ws == "*" && ns is "http" or "https" or "*") && wr.EndsWith("/*", StringComparison.Ordinal) && wr.IndexOf('/') == wr.Length - 2
            && (wh == "*" || wh == nh || wh.StartsWith("*.", StringComparison.Ordinal) && (nh == wh[2..] || nh.EndsWith(wh[1..], StringComparison.OrdinalIgnoreCase)));
    }

    public void Dispose()
    {
        _disposed = true;
        foreach (var h in _helpers.Values) h.Dispose();
        _helpers.Clear();
        if (_cookies is { IsCompletedSuccessfully: true }) _cookies.Result.Dispose();
    }
}

/// <summary>The small page under an extension's toolbar button. It takes the size of its content and closes when the user clicks elsewhere.</summary>
sealed class ExtensionPopup : Form
{
    readonly WebView2 _view = new() { Dock = DockStyle.Fill };
    readonly MainForm _window;
    readonly Rectangle _button;
    readonly System.Windows.Forms.Timer _fit = new() { Interval = 250 };
    bool _shown;

    public ExtensionPopup(NsApp app, Extension x, MainForm window, Rectangle button, string url)
    {
        (_window, _button) = (window, button);
        Text = x.Name;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = app.Skin.Surface;
        Padding = new Padding(1);
        // Out of sight until the size of the page is known.
        Bounds = new Rectangle(-30000, -30000, LogicalToDeviceUnits(360), LogicalToDeviceUnits(420));
        Controls.Add(_view);
        Load += async (_, _) =>
        {
            ModernRenderer.RoundWindow(Handle);
            try { await app.InitViewAsync(_view, false, true); }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException) { if (!IsDisposed) Close(); return; }
            if (IsDisposed) return;
            var core = _view.CoreWebView2;
            core.WindowCloseRequested += (_, _) => Close();
            core.NewWindowRequested += (_, e) => { e.Handled = true; app.Extensions.OpenTab(e.Uri); BeginInvoke(Close); };
            core.NavigationCompleted += (_, _) => { _ = FitAsync(); _fit.Start(); };
            core.Navigate(url);
        };
        _fit.Tick += async (_, _) => await FitAsync();
        _view.KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
    }

    internal WebView2 View => _view;

    async Task FitAsync()
    {
        if (IsDisposed || _view.CoreWebView2 is not { } core) return;
        try
        {
            // The widest the page wants to be, then the height it needs at that width. Chrome allows 800 by 600.
            var json = await core.ExecuteScriptAsync("""
                (() => { const d = document.documentElement, b = document.body; if (!b) return null;
                  const w = d.style.width; d.style.width = 'max-content'; const width = Math.ceil(d.getBoundingClientRect().width); d.style.width = w;
                  const h = d.style.height; d.style.height = 'max-content'; const height = Math.ceil(Math.max(d.getBoundingClientRect().height, b.getBoundingClientRect().height)); d.style.height = h;
                  return [Math.max(width, 25), Math.max(height, 25)]; })()
                """);
            if (IsDisposed) return;
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return;
            double scale = _view.ZoomFactor * DeviceDpi / 96.0;
            var size = new Size((int)Math.Ceiling(Math.Min(doc.RootElement[0].GetDouble(), 800) * scale) + 2, (int)Math.Ceiling(Math.Min(doc.RootElement[1].GetDouble(), 600) * scale) + 2);
            if (_shown && size == Size) return;
            var area = Screen.FromControl(_window).WorkingArea;
            var at = _button.IsEmpty ? new Point(_window.Right - size.Width - LogicalToDeviceUnits(20), _window.Top + LogicalToDeviceUnits(80)) : new Point(_button.Right - size.Width, _button.Bottom + LogicalToDeviceUnits(4));
            Bounds = new Rectangle(new Point(Math.Clamp(at.X, area.Left, Math.Max(area.Left, area.Right - size.Width)), Math.Clamp(at.Y, area.Top, Math.Max(area.Top, area.Bottom - size.Height))), size);
            if (_shown) return;
            _shown = true;
            Activate();
            _view.Focus();
        }
        catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException or JsonException) { }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        ControlPaint.DrawBorder(e.Graphics, ClientRectangle, Color.Gray, ButtonBorderStyle.Solid);
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (_shown && !KeepOpen) BeginInvoke(() => { if (!IsDisposed) Close(); });
    }

    /// <summary>For tests, which run while other windows have the focus.</summary>
    internal static bool KeepOpen { get; set; }

    protected override void Dispose(bool disposing) { if (disposing) { _fit.Dispose(); _view.Dispose(); } base.Dispose(disposing); }
}
