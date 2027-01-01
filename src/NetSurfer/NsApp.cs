using System.Reflection;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using NetSurfer.Core;

namespace NetSurfer;

/// <summary>Everything the windows of one profile share.</summary>
sealed class NsApp : ApplicationContext
{
    public static readonly string Version = Assembly.GetExecutingAssembly().GetName().Version!.ToString(2);
    /// <summary>With the third number, for people to read.</summary>
    public static readonly string FullVersion = Assembly.GetExecutingAssembly().GetName().Version!.ToString(3);

    readonly string _folder;
    readonly List<MainForm> _windows = [];
    readonly System.Windows.Forms.Timer _saveTimer = new() { Interval = 5000 };
    Task<CoreWebView2Environment>? _environment;
    bool _historyDirty;

    public NsApp(string folder, string profile)
    {
        _folder = folder;
        Directory.CreateDirectory(folder);
        UserName = profile == "Default" ? Environment.UserName : profile;
        Settings = Settings.Load(PathOf("settings.json"));
        Lang = new Lang(Settings.Language);
        History = new History(PathOf("history.json"));
        History.Expire(Settings.HistoryDays, DateTime.Now);
        var read = LoadCsr("bookmarks.csr", CsrFile.ParseBookmarks);
        BookmarksWereRead = read != null;
        Bookmarks = read ?? DefaultBookmarks();
        Links = LoadCsr("links.csr", CsrFile.ParseLinks) ?? DefaultLinks();
        Icons = new SiteIcons(PathOf("Icons"), () => Settings.HistoryDays > 0);
        Extensions = new Extensions(this, PathOf("Extensions"), PathOf("extensions.json"));
        Updates = new Updates(this);
        OwnLinks = LoadOwnLinks();
        Sync = new OnlineSync(this, PathOf("bookmark-sync.json"), PathOf("Bookmark backups"));
        Skin = MakeSkin();
        Pages = MakePages();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += WindowsChanged;
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveHistory(); };
    }

    public string UserName { get; }
    public Settings Settings { get; }
    public Lang Lang { get; private set; }
    public History History { get; }
    public List<Bookmark> Bookmarks { get; private set; }
    public List<Link> Links { get; private set; }
    public SkinSet Skin { get; private set; }
    public SiteIcons Icons { get; }
    public Extensions Extensions { get; }
    public Updates Updates { get; }
    public OnlineSync Sync { get; }
    public string BookmarkFile => PathOf("bookmarks.csr");
    /// <summary>False when the file was missing or damaged. Then nothing that is missing here was deleted by the user.</summary>
    public bool BookmarksWereRead { get; set; }
    public void UiPost(Action a) => _ui?.Post(_ => a(), null);
    readonly SynchronizationContext? _ui;
    /// <summary>The window that extensions mean by "the current window". Private windows have no extensions.</summary>
    public MainForm? LastWindow { get => _last is { IsDisposed: false } ? _last : _windows.LastOrDefault(w => !w.IsPrivate); set => _last = value; }
    MainForm? _last;
    public Pages Pages { get; private set; }
    public IReadOnlyList<MainForm> Windows => _windows;
    public SearchEngine Search => SearchEngine.ByName(Settings.SearchEngine);

    public event Action? BookmarksChanged, LinksChanged, SettingsChanged;

    string PathOf(string name) => Path.Combine(_folder, name);
    Pages MakePages() => new(Lang, Settings, History, () => Bookmarks, UserName, FullVersion, Skin.Theme, () => Links, () => OwnLinks);

    /// <summary>NetSurfer's own links on the start page.</summary>
    public IReadOnlyList<StartLink> OwnLinks { get; private set; }

    IReadOnlyList<StartLink> LoadOwnLinks()
    {
        try { return StartLinks.Parse(File.ReadAllText(PathOf("start-links.json"))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { return StartLinks.BuiltIn; }
    }

    /// <summary>Takes the file from the web site and keeps it for the next start. A bad file changes nothing.</summary>
    public void SetOwnLinks(string json)
    {
        OwnLinks = StartLinks.Parse(json);
        SafeFile.Write(PathOf("start-links.json"), json);
    }

    // ---- Themes ----

    public string ThemeFolder => PathOf("Themes");

    static bool WindowsIsDark => Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;

    public bool WindowsUsesDark => WindowsIsDark;

    SkinSet MakeSkin()
    {
        var theme = SystemInformation.HighContrast ? Theme.BuiltIn.First(t => t.Classic == Core.Skin.Plain) : Theme.Find(Settings.Theme, Settings.OwnThemes, WindowsIsDark);
        var mode = theme.IsDark ? SystemColorMode.Dark : SystemColorMode.Classic;
        if (Application.ColorMode != mode) Application.SetColorMode(mode);
        NsDialog.Dark = theme.IsDark;
        NsDialog.ModernFont = theme.Classic == null;
        return new SkinSet(theme);
    }

    void WindowsChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (e.Category is not (Microsoft.Win32.UserPreferenceCategory.General or Microsoft.Win32.UserPreferenceCategory.Accessibility)) return;
        _ui?.Post(_ => { if (_windows.Count > 0 && (Settings.Theme == Theme.Automatic || SystemInformation.HighContrast) && Theme.Find(Settings.Theme, Settings.OwnThemes, WindowsIsDark) != Skin.Theme) ApplySettings(); }, null);
    }

    public void UseTheme(string name)
    {
        Settings.Theme = name;
        ApplySettings();
    }

    /// <summary>Makes a NetSurfer theme of a theme from the Chrome Web Store.</summary>
    public void AddChromeTheme(string name, System.Text.Json.JsonElement chrome, string folder)
    {
        var t = Theme.FromChrome(name, chrome);
        if (chrome.TryGetProperty("images", out var images) && images.ValueKind == System.Text.Json.JsonValueKind.Object && images.TryGetProperty("theme_ntp_background", out var p) && p.ValueKind == System.Text.Json.JsonValueKind.String)
        {
            var full = Path.GetFullPath(Path.Combine(folder, p.GetString()!.TrimStart('/', '\\')));
            if (full.StartsWith(Path.GetFullPath(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && File.Exists(full)) t = t with { Picture = KeepPicture(full) };
        }
        Settings.OwnThemes.RemoveAll(x => x.Name == t.Name);
        Settings.OwnThemes.Add(t);
        UseTheme(t.Name);
    }

    static readonly string[] PictureTypes = [".jpg", ".jpeg", ".png", ".webp", ".gif"];

    /// <summary>Copies a start page picture into the profile and returns its new name.</summary>
    public string KeepPicture(string file)
    {
        var type = Path.GetExtension(file).ToLowerInvariant();
        if (!PictureTypes.Contains(type)) return "";
        Directory.CreateDirectory(ThemeFolder);
        var name = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file)))[..16] + type;
        File.Copy(file, Path.Combine(ThemeFolder, name), true);
        return name;
    }

    static List<Bookmark> DefaultBookmarks() =>
    [
        new() { Title = "NetSurfer Browser", Url = "https://netsurferbrowser.com/", Comment = "NetSurfer Browser Official site" },
        new() { Title = "NetSurfer Bookmarks", Url = "https://bookmarks.netsurferbrowser.com/", Comment = "NetSurfer Bookmarks on the web" },
    ];

    static List<Link> DefaultLinks() =>
    [
        new("NetSurfer", "https://netsurferbrowser.com/", "NetSurfer Browser Official site"),
        new("Bookmarks", "https://bookmarks.netsurferbrowser.com/", "NetSurfer Bookmarks on the web"),
        new("Wikipedia", "https://www.wikipedia.org/", "The free encyclopedia"),
        new("Translate", "https://translate.google.com/", "Google Translate"),
    ];

    List<T>? LoadCsr<T>(string name, Func<string, List<T>> parse)
    {
        var path = PathOf(name);
        if (!File.Exists(path)) return null;
        try { return parse(CsrFile.Decode(File.ReadAllBytes(path))); }
        catch (FormatException) { SafeFile.KeepBad(path); return null; }
    }

    // ---- Windows ----

    public void OpenFirstWindow(CommandLine cmd)
    {
        if (cmd.Url != null || cmd.Private) { NewWindow(cmd.Private, cmd.Url); return; }
        var s = Settings;
        switch (s.StartWith)
        {
            case StartWith.LastTabs when s.Session.Tabs.Count > 0:
                if (s.Session.Active < 0) s.Session.Active = 0;
                NewWindow(false, s.Session.Tabs[s.Session.Active].Url, true);
                break;
            case StartWith.LastPage when s.LastTabs.Count > 0: NewWindow(false, s.LastTabs[^1]); break;
            case StartWith.BlankPage: NewWindow(false, AddressResolver.InternalBase + "blank"); break;
            default: NewWindow(); break;
        }
    }

    public void OpenFromOutside(string? url, bool isPrivate)
    {
        var w = _windows.LastOrDefault(x => x.IsPrivate == isPrivate);
        if (w == null || string.IsNullOrEmpty(url)) w = NewWindow(isPrivate, url);
        else w.OpenTab(url, true, false);
        if (w.WindowState == FormWindowState.Minimized) w.WindowState = FormWindowState.Normal;
        w.Activate();
    }

    /// <summary>All windows are closing, because NetSurfer ends.</summary>
    public bool Exiting { get; private set; }

    /// <param name="allTabs">The tabs of the last time come back. Tab groups always do, with the first window that isn't private.</param>
    public MainForm NewWindow(bool isPrivate = false, string? url = null, bool allTabs = false)
    {
        bool restore = !isPrivate && _windows.All(x => x.IsPrivate) && Settings.Session.Tabs.Count > 0;
        var w = new MainForm(this, isPrivate, string.IsNullOrWhiteSpace(url) ? isPrivate ? AddressResolver.Start : Settings.HomePage : url);
        _windows.Add(w);
        w.FormClosed += (_, _) =>
        {
            _windows.Remove(w);
            if (_windows.Count == 0) ExitThread();
        };
        w.Activated += (_, _) => { if (!w.IsPrivate) LastWindow = w; };
        if (restore)
        {
            var s = Settings.Session;
            w.Restore(s, allTabs, allTabs || (s.Active >= 0 && s.Tabs[s.Active].Url == url));
        }
        w.Show();
        return w;
    }

    public void ExitAll()
    {
        Exiting = true;
        if (_windows.Any(w => !w.IsPrivate)) Settings.Session = new(); // each window adds its own
        foreach (var w in _windows.ToList()) w.Close();
        Exiting = false;
    }

    // ---- Shared data ----

    public void Visited(string url, string title)
    {
        if (Settings.HistoryDays <= 0) return;
        History.Visit(url, title, DateTime.Now);
        TouchHistory();
    }

    public void TouchHistory()
    {
        _historyDirty = true;
        _saveTimer.Start();
    }

    /// <summary>Adds a version 3 history file and returns how many entries it had.</summary>
    public int ImportHistory(byte[] file)
    {
        var items = History.ParseLegacy(file);
        History.Merge(items);
        TouchHistory();
        return items.Count;
    }

    void SaveHistory()
    {
        if (!_historyDirty) return;
        _historyDirty = false;
        TrySave(History.Save);
    }

    /// <summary>Returns false when the list could not be written to its file.</summary>
    public bool SetBookmarks(List<Bookmark> items)
    {
        CsrFile.Normalize(items);
        Bookmarks = items;
        bool saved = TrySave(() => SafeFile.Write(BookmarkFile, CsrFile.WriteBookmarks(items, UserName)));
        BookmarksChanged?.Invoke();
        return saved;
    }

    public void SetLinks(List<Link> items)
    {
        Links = items;
        TrySave(() => SafeFile.Write(PathOf("links.csr"), CsrFile.WriteLinks(items, UserName)));
        LinksChanged?.Invoke();
    }

    public void SaveSettings() => TrySave(() => Settings.Save(PathOf("settings.json")));

    public void ApplySettings()
    {
        SaveSettings();
        Lang = new Lang(Settings.Language);
        Skin = MakeSkin();
        Pages = MakePages();
        History.Expire(Settings.HistoryDays, DateTime.Now);
        TouchHistory();
        SettingsChanged?.Invoke();
    }

    public void SaveAll()
    {
        SaveHistory();
        SaveSettings();
    }

    internal static bool TrySave(Action save)
    {
        try { save(); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(e.Message, "NetSurfer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
    }

    // ---- Engine ----

    /// <summary>
    /// Chromium's own text, which sites need, with the NetSurfer mark after it. Version 3 was
    /// "Mozilla/4.0 (compatible; NetsurferIII; Win32; NSBR 3.0)".
    /// </summary>
    static readonly string NormalAgent = MakeAgent(CoreWebView2Environment.GetAvailableBrowserVersionString());

    internal static string MakeAgent(string engine)
    {
        var major = engine.Split('.')[0];
        return $"Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/{major}.0.0.0 Safari/537.36 Edg/{major}.0.0.0 NSBR/{Version}";
    }

    async Task<CoreWebView2Environment> StartEngineAsync()
    {
        await CookieBlocking.PrepareAsync(PathOf("Engine"), Settings);
        return await CoreWebView2Environment.CreateAsync(null, PathOf("Engine"), new CoreWebView2EnvironmentOptions
        {
            AreBrowserExtensionsEnabled = true,
            // Crash reports of the engine stay on this computer. Otherwise Windows sends them to Microsoft.
            IsCustomCrashReportingEnabled = true,
            Language = Lang.Code == "el" ? "el-GR" : "en-US",
            // Given to the whole engine. A setting on one view comes too late for pages that open in a new window, and never reaches shared workers.
            AdditionalBrowserArguments = $"--user-agent=\"{(Settings.UserAgent.Length > 0 ? Settings.UserAgent : NormalAgent).Replace("\"", "")}\"",
        });
    }

    // ---- Protection ----

    /// <summary>Sites that were opened without https in a private window. Forgotten when NetSurfer ends.</summary>
    readonly HashSet<string> _privateHttp = [];

    public bool MayUseHttp(string host, bool isPrivate) => _localNames.Contains(host) || (isPrivate ? _privateHttp.Contains(host) : Settings.HttpSites.Contains(host));

    public void AllowHttp(string host, bool isPrivate)
    {
        if (MayUseHttp(host, isPrivate)) return;
        if (isPrivate) { _privateHttp.Add(host); return; }
        Settings.HttpSites.Add(host);
        SaveSettings();
    }

    /// <summary>Sites that the protection is off for in private windows, until NetSurfer ends.</summary>
    readonly List<string> _privateOpen = [];
    List<string> OpenSites(bool isPrivate) => isPrivate ? _privateOpen : Settings.OpenSites;

    /// <summary>Whether the user has left the protection on for the site of a page.</summary>
    public bool IsProtected(string url, bool isPrivate) => !Uri.TryCreate(url, UriKind.Absolute, out var u) || AddressResolver.ParentIn(u.IdnHost, OpenSites(isPrivate)) == null;

    public async Task ProtectAsync(string url, bool isPrivate, bool on)
    {
        var host = new Uri(url).IdnHost;
        if (host.StartsWith("www.", StringComparison.Ordinal)) host = host[4..];
        var sites = OpenSites(isPrivate);
        List<string> changed = [host];
        if (on) while (AddressResolver.ParentIn(host, sites) is { } open) { sites.Remove(open); changed.Add(open); }
        else if (!sites.Contains(host)) sites.Add(host);
        if (isPrivate) return; // the engine has no exceptions for cookies there
        SaveSettings();
        foreach (var h in changed.Distinct()) await Extensions.BlockAdsAsync(h, on);
        if (Settings.BlockThirdPartyCookies) foreach (var h in changed.Distinct()) await Extensions.SetCookiesAsync(CookieBlocking.Pattern(h), !on);
    }

    /// <summary>Names that the local network gives to its own devices, such as the page of a router. Filled while NetSurfer runs.</summary>
    readonly HashSet<string> _localNames = [];
    internal static Func<string, CancellationToken, Task<System.Net.IPAddress[]>> Lookup { get; set; } = System.Net.Dns.GetHostAddressesAsync;

    public async Task<bool> IsLocalNameAsync(string host)
    {
        if (_localNames.Contains(host)) return true;
        try
        {
            using var stop = new CancellationTokenSource(1500);
            var all = await Lookup(host, stop.Token).WaitAsync(stop.Token);
            if (all.Length == 0 || !all.All(AddressResolver.IsLocal)) return false;
        }
        catch (Exception e) when (e is System.Net.Sockets.SocketException or OperationCanceledException or ArgumentException) { return false; }
        _localNames.Add(host);
        return true;
    }

    readonly HashSet<Guard>[] _open = [[], []];

    /// <summary>
    /// The engine has one level for all tabs, and no exceptions. So while a page is open that the protection is off for, it is the engine's normal
    /// level. NetSurfer's own list and the blocking of cookies still hold in the other tabs.
    /// </summary>
    public CoreWebView2TrackingPreventionLevel TrackingLevel(bool isPrivate) =>
        Settings.StrictTracking && _open[isPrivate ? 1 : 0].Count == 0 ? CoreWebView2TrackingPreventionLevel.Strict : CoreWebView2TrackingPreventionLevel.Balanced;

    public void HasOpenSite(Guard view, bool isPrivate, bool open)
    {
        if (open) _open[isPrivate ? 1 : 0].Add(view); else _open[isPrivate ? 1 : 0].Remove(view);
    }

    /// <summary>Prepares a Chromium view: shared engine process, settings and the built-in pages.</summary>
    public async Task<ErrorPages> InitViewAsync(WebView2 view, bool isPrivate, bool hosted = false)
    {
        _environment ??= StartEngineAsync();
        var env = await _environment;
        var options = env.CreateCoreWebView2ControllerOptions();
        options.IsInPrivateModeEnabled = isPrivate;
        await view.EnsureCoreWebView2Async(env, options);

        var core = view.CoreWebView2;
        core.AddWebResourceRequestedFilter(AddressResolver.InternalBase + "*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.Document);
        // The engine hands a request from an extension's background script to one view of its own choice, so every view listens.
        if (!isPrivate) core.AddWebResourceRequestedFilter(AddressResolver.InternalBase + "ext/*", CoreWebView2WebResourceContext.All, ExceptSharedWorkers);
        bool blockingPictures = false;
        core.WebResourceRequested += (_, e) =>
        {
            if (e.Request.Uri.StartsWith(AddressResolver.InternalBase + "ext/", StringComparison.Ordinal)) ExtensionRequest(env, e);
            else if (AddressResolver.IsInternal(e.Request.Uri)) e.Response = InternalResponse(env, e.Request.Uri, isPrivate);
            else if (blockingPictures && e.ResourceContext == CoreWebView2WebResourceContext.Image)
                e.Response = env.CreateWebResourceResponse(null, 403, "Pictures are off", "");
        };

        if (!isPrivate) await core.AddScriptToExecuteOnDocumentCreatedAsync(hosted ? Extensions.HostedScript : Extensions.PageScript);

        void Apply()
        {
            var s = core.Settings;
            s.IsStatusBarEnabled = false;
            s.IsScriptEnabled = Settings.RunScripts;
            s.IsReputationCheckingRequired = Settings.SmartScreen;
            s.IsGeneralAutofillEnabled = Settings.AutoComplete && !isPrivate;
            s.IsPasswordAutosaveEnabled = Settings.AutoComplete && !isPrivate;
            // The engine already started with this name. Setting it again on a view has the same effect on shared workers as a filter for them,
            // so only do it when the user has just changed it. From the next start it is the name of the whole engine.
            var agent = Settings.UserAgent.Length > 0 ? Settings.UserAgent : NormalAgent;
            if (s.UserAgent != agent) s.UserAgent = agent;
            core.Profile.PreferredColorScheme = Skin.Theme.IsDark ? CoreWebView2PreferredColorScheme.Dark : Skin.Modern ? CoreWebView2PreferredColorScheme.Light : CoreWebView2PreferredColorScheme.Auto;
            core.IsMuted = !Settings.PlaySounds;
            core.Profile.PreferredTrackingPreventionLevel = TrackingLevel(isPrivate);
            if (blockingPictures == Settings.ShowPictures)
            {
                blockingPictures = !Settings.ShowPictures;
                if (blockingPictures) core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Image, CoreWebView2WebResourceRequestSourceKinds.Document);
                else core.RemoveWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Image, CoreWebView2WebResourceRequestSourceKinds.Document);
            }
        }
        Apply();
        SettingsChanged += Apply;
        view.Disposed += (_, _) => SettingsChanged -= Apply;

        var errors = await ErrorPages.StartAsync(this, core);
        // A tab first tries http itself, so it calls Handle on its own.
        if (hosted) core.NavigationCompleted += (_, e) => errors.Handle(e);
        return errors;
    }

    /// <summary>
    /// With a filter for shared workers, the engine leaves each new page waiting for a shared worker that an earlier page has started.
    /// Large web applications then open only in part, so no filter of NetSurfer may include them.
    /// </summary>
    internal const CoreWebView2WebResourceRequestSourceKinds ExceptSharedWorkers = CoreWebView2WebResourceRequestSourceKinds.Document | CoreWebView2WebResourceRequestSourceKinds.ServiceWorker;

    /// <summary>A question from an installed extension. The engine sets the Origin header, so a web page can't pretend to be one.</summary>
    void ExtensionRequest(CoreWebView2Environment env, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var headers = e.Request.Headers;
        var origin = headers.Contains("Origin") ? headers.GetHeader("Origin") : "";
        string body = "";
        if (e.Request.Method == "POST" && e.Request.Content is { } content) { using var r = new StreamReader(content); body = r.ReadToEnd(); }
        var what = new Uri(e.Request.Uri).AbsolutePath["/ext/".Length..];
        void Send(string? json) => e.Response = json == null ? env.CreateWebResourceResponse(null, 403, "Forbidden", "")
            : env.CreateWebResourceResponse(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)), 200, "OK", $"Content-Type: application/json\r\nCache-Control: no-store\r\nAccess-Control-Allow-Origin: {origin}");
        if (what != "permission" || _ui == null) { Send(Extensions.Reply(what, origin, body)); return; }
        // This one can ask the user, and the engine must not wait inside its own event.
        var wait = e.GetDeferral();
        _ui.Post(_ => { try { Send(Extensions.Reply(what, origin, body)); } finally { wait.Complete(); } }, null);
    }

    CoreWebView2WebResourceResponse InternalResponse(CoreWebView2Environment env, string url, bool isPrivate)
    {
        var path = new Uri(url).AbsolutePath;
        const string common = "Cross-Origin-Resource-Policy: same-origin\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\n";
        if (path.StartsWith("/asset/", StringComparison.Ordinal))
        {
            var png = Skin.PageAsset(path[7..]);
            return png == null ? env.CreateWebResourceResponse(null, 404, "Not Found", "")
                : env.CreateWebResourceResponse(new MemoryStream(png), 200, "OK", common + $"Content-Type: image/{Path.GetExtension(path) switch { ".jpg" => "jpeg", ".gif" => "gif", ".webp" => "webp", _ => "png" }}\r\nCache-Control: max-age=3600");
        }
        if (path.StartsWith("/icon/", StringComparison.Ordinal))
            return env.CreateWebResourceResponse(new MemoryStream(Icons.Png(Uri.UnescapeDataString(path[6..]))), 200, "OK", common + "Content-Type: image/png\r\nCache-Control: no-store");
        if (path == "/theme-picture")
        {
            var file = Path.Combine(ThemeFolder, Skin.Theme.Picture);
            return Skin.Theme.Picture.Length == 0 || !File.Exists(file) ? env.CreateWebResourceResponse(null, 404, "Not Found", "")
                : env.CreateWebResourceResponse(new MemoryStream(File.ReadAllBytes(file)), 200, "OK", common + $"Content-Type: image/{Path.GetExtension(file).TrimStart('.').Replace("jpg", "jpeg")}\r\nCache-Control: no-store");
        }
        var html = Pages.Render(url, isPrivate);
        bool found = html != null;
        html ??= Pages.ErrorPage(url, LoadError.NoSuchPage, 404);
        return env.CreateWebResourceResponse(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(html)), found ? 200 : 404, found ? "OK" : "Not Found",
            common + "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nContent-Security-Policy: " + Pages.ContentSecurityPolicy);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Microsoft.Win32.SystemEvents.UserPreferenceChanged -= WindowsChanged;
            Extensions.Dispose();
            Sync.Dispose();
            _saveTimer.Dispose();
        }
        base.Dispose(disposing);
    }
}
