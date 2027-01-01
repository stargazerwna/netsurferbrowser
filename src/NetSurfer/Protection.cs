using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using NetSurfer.Core;

namespace NetSurfer;

/// <summary>
/// Blocks the cookies of other sites than the one in the address bar. WebView2 has no setting for it, but the engine reads the one
/// that Chromium keeps in the profile, so it is written there before the engine starts. Private windows always block them.
/// </summary>
static class CookieBlocking
{
    /// <summary>Writes the choices of the user into the profile of the engine. Only works while the engine is not running.</summary>
    public static async Task PrepareAsync(string engineFolder, Settings settings)
    {
        var data = Path.Combine(engineFolder, "EBWebView");
        // The engine of the last run, for example before an update, can need a moment to end. It would write its own settings over these.
        for (int i = 0; i < 50 && InUse(Path.Combine(data, "lockfile")); i++) await Task.Delay(100);
        try
        {
            var file = Path.Combine(data, "Default", "Preferences");
            var old = File.Exists(file) ? File.ReadAllText(file) : "{}";
            if (Change(old, settings.BlockThirdPartyCookies, settings.OpenSites) is { } now) SafeFile.Write(file, now);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // the engine starts with what it had
    }

    static bool InUse(string file)
    {
        try { using var f = File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None); return false; }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    /// <summary>Returns the new text of the file, or null when it already is as wanted or can't be read.</summary>
    internal static string? Change(string json, bool block, IEnumerable<string> sites)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject root) return null;
            var before = root.ToJsonString();
            var profile = Part(root, "profile");
            profile["block_third_party_cookies"] = block;
            profile["cookie_controls_mode"] = block ? 1 : 0;
            var cookies = Part(Part(Part(profile, "content_settings"), "exceptions"), "cookies");
            // "*,site" means cookies of every site, on the pages of this one. Nothing but NetSurfer writes these.
            foreach (var key in cookies.Select(c => c.Key).Where(k => k.StartsWith("*,", StringComparison.Ordinal)).ToList()) cookies.Remove(key);
            // Cookies of a company on its own pages. Without them, Google Drive can't download files and the Microsoft sign-in starts over and over.
            foreach (var key in Sisters)
                if (block) cookies[key] = new JsonObject { ["setting"] = 1 }; else cookies.Remove(key);
            foreach (var host in sites) cookies["*," + (IsIp(host) ? "" : "[*.]") + host] = new JsonObject { ["setting"] = 1 };
            var after = root.ToJsonString();
            return after == before ? null : after;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException) { return null; }
    }

    /// <summary>First whose cookies, then on whose pages. Both always belong to the same company.</summary>
    internal static readonly string[] Sisters =
    [
        .. Pairs(["googleusercontent.com"], ["google.com"]),
        .. Pairs(["microsoftonline.com", "live.com", "microsoft.com", "office.com", "office365.com", "teams.skype.com"],
            ["live.com", "microsoft.com", "office.com", "office365.com", "outlook.com", "sharepoint.com"]),
    ];

    static IEnumerable<string> Pairs(string[] cookies, string[] pages) => from c in cookies from p in pages where c != p select $"[*.]{c},[*.]{p}";

    static JsonObject Part(JsonObject o, string name)
    {
        if (o[name] is not JsonObject part) o[name] = part = [];
        return part;
    }

    static bool IsIp(string host) => Uri.CheckHostName(host) is UriHostNameType.IPv4 or UriHostNameType.IPv6;

    /// <summary>The same as a pattern for chrome.contentSettings.</summary>
    internal static string Pattern(string host) => $"*://{(IsIp(host) ? "" : "*.")}{host}/*";
}

/// <summary>
/// Protects one view. It opens web addresses over https, and asks before it opens a site without; addresses in the local network are left alone,
/// because they seldom have a certificate. It also cleans addresses, blocks requests to trackers and tells sites not to sell data.
/// </summary>
sealed class Guard
{
    /// <summary>How long a site may take to answer over https when nobody has asked for https.</summary>
    internal static TimeSpan Patience { get; set; } = TimeSpan.FromSeconds(10);

    readonly NsApp _app;
    readonly CoreWebView2 _core;
    readonly bool _private;
    readonly HashSet<ulong> _replaced = [];
    readonly HashSet<string> _tried = [];
    readonly List<(string Url, long At)> _times = [];
    /// <summary>The http address that is being tried over https now.</summary>
    string? _instead;
    /// <summary>
    /// What NetSurfer opened itself, with the http address that an https one stands for. The engine reports a start a moment later,
    /// and when addresses follow each other quickly, the start of an older one can come after the next was opened.
    /// </summary>
    readonly List<(string Url, string? Http, long At)> _expected = [];
    /// <summary>What to do when the navigation that was stopped has ended.</summary>
    Action? _then;
    ulong _current;

    public Guard(NsApp app, WebView2 view, bool isPrivate)
    {
        (_app, _core, _private) = (app, view.CoreWebView2, isPrivate);
        _core.ContentLoading += (_, e) =>
        {
            if (!e.IsErrorPage) _instead = null;
            _page = _core.Source;
            Blocked = 0;
            // The page before this one may have been a site without protection.
            if (_app.IsProtected(_page, _private)) SetOpen(false);
            BlockedChanged?.Invoke();
        };
        _core.DownloadStarting += (_, _) => _instead = null; // a download also ends its navigation with an error

        foreach (var host in Trackers.Hosts)
            foreach (var filter in new[] { $"*://{host}/*", $"*://*.{host}/*" })
                _core.AddWebResourceRequestedFilter(filter, CoreWebView2WebResourceContext.All, NsApp.ExceptSharedWorkers);
        _core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Document, CoreWebView2WebResourceRequestSourceKinds.Document);
        _core.WebResourceRequested += OnRequest;
        _app.SettingsChanged += Signal;
        view.Disposed += (_, _) => { _app.SettingsChanged -= Signal; _app.HasOpenSite(this, _private, false); };
        Signal();
        Watch();
    }

    /// <summary>Counts what the engine and blocking extensions stop, which never gets as far as <see cref="OnRequest"/>.</summary>
    async void Watch()
    {
        try
        {
            _core.GetDevToolsProtocolEventReceiver("Log.entryAdded").DevToolsProtocolEventReceived += (_, e) =>
            {
                if (!e.ParameterObjectAsJson.Contains("ERR_BLOCKED_BY_CLIENT", StringComparison.Ordinal)) return;
                using var d = JsonDocument.Parse(e.ParameterObjectAsJson);
                var entry = d.RootElement.GetProperty("entry");
                if (entry.GetProperty("source").GetString() == "network" && AddressResolver.IsWeb(_page)) Count();
            };
            await _core.CallDevToolsProtocolMethodAsync("Log.enable", "{}");
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException) { } // the view was closed
    }

    void Count()
    {
        Blocked++;
        BlockedChanged?.Invoke();
    }

    string _page = "", _main = "";
    /// <summary>The address of a navigation that was stopped. The engine still sends its request, unless it gets an answer here.</summary>
    readonly List<(string Url, long At)> _stopped = [];
    string? _signal;
    bool _signalling;

    /// <summary>How many requests to trackers were blocked since the page was opened.</summary>
    public int Blocked { get; private set; }
    public event Action? BlockedChanged;

    void OnRequest(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var url = e.Request.Uri;
        bool page = e.ResourceContext == CoreWebView2WebResourceContext.Document;
        if (page && _stopped.Any(s => Same(url, s.Url)))
        {
            e.Response = _core.Environment.CreateWebResourceResponse(null, 204, "No Content", "");
            return;
        }
        if (page && _signalling && AddressResolver.IsWeb(url) && !AddressResolver.IsInternal(url)) e.Request.Headers.SetHeader("Sec-GPC", "1");
        // A page that the user opens is no request of another page.
        if (!_app.Settings.StrictTracking || page && Same(url, _main) || !_app.IsProtected(_page, _private) || !AddressResolver.IsWeb(_page) || !Trackers.Blocks(url, _page)) return;
        e.Response = _core.Environment.CreateWebResourceResponse(null, 403, "Blocked by NetSurfer", "");
        Count();
    }

    /// <summary>Global Privacy Control, as a header for pages and as a value that their scripts can read.</summary>
    async void Signal()
    {
        bool on = _app.Settings.PrivacySignal;
        if (on == _signalling) return;
        _signalling = on;
        try
        {
            if (on)
            {
                _signal = await _core.AddScriptToExecuteOnDocumentCreatedAsync("if (/^https?:$/.test(location.protocol) && !navigator.globalPrivacyControl) Object.defineProperty(Navigator.prototype, 'globalPrivacyControl', { get: () => true, enumerable: true, configurable: true });");
            }
            else if (_signal != null) _core.RemoveScriptToExecuteOnDocumentCreated(_signal);
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException) { } // the view was closed
    }

    void SetOpen(bool open)
    {
        _app.HasOpenSite(this, _private, open);
        var level = _app.TrackingLevel(_private);
        if (_core.Profile.PreferredTrackingPreventionLevel != level) _core.Profile.PreferredTrackingPreventionLevel = level;
    }

    /// <summary>The user typed an address without http or https, and this is the one that is opened next.</summary>
    public void Assumed(string https) => Expect(https, "http" + https["https".Length..]);

    public void Forget() => _instead = null;

    void Expect(string url, string? http = null)
    {
        if (http != null) _instead = http;
        _expected.Add((url, http, Environment.TickCount64));
    }

    /// <summary>Call first when a navigation starts. True when another address is opened in its place.</summary>
    public bool Starting(CoreWebView2NavigationStartingEventArgs e)
    {
        _current = e.NavigationId;
        if (!e.IsRedirected)
        {
            _expected.RemoveAll(x => Environment.TickCount64 - x.At > 10000);
            int i = _expected.FindLastIndex(x => Same(x.Url, e.Uri));
            _instead = i < 0 ? null : _expected[i].Http;
            if (i < 0) _tried.Clear(); else _expected.RemoveAt(i);
        }
        _main = e.Uri;
        // More than one can be on its way when addresses follow each other quickly.
        _stopped.RemoveAll(s => Same(s.Url, e.Uri) || Environment.TickCount64 - s.At > 10000);
        _then = null;
        if (!AddressResolver.IsWeb(e.Uri) || AddressResolver.IsInternal(e.Uri)) return false;
        if (!_app.IsProtected(e.Uri, _private)) SetOpen(true);
        // What is sent with a form would be lost. Like other browsers, leave it as it is.
        if (e.RequestHeaders.Contains("Content-Type")) return false;
        var (wanted, upgrade) = Wanted(e.Uri);
        // A site can put its codes back each time.
        if (wanted != e.Uri && TooOften(wanted)) (wanted, upgrade) = (e.Uri, NeedsUpgrade(e.Uri));
        if (!upgrade && wanted == e.Uri) return false;
        _stopped.Add((e.Uri, Environment.TickCount64));
        e.Cancel = true;
        _replaced.Add(e.NavigationId);
        if (!upgrade)
        {
            _then = () => { Expect(wanted); _core.Navigate(wanted); };
            return true;
        }
        var uri = new Uri(wanted);
        var https = "https" + uri.AbsoluteUri["http".Length..];
        // A site can send every https visit back to http.
        bool again = e.IsRedirected && _tried.Contains(https) || TooOften(https);
        _tried.Add(https);
        _then = () => { if (again) Ask(uri.AbsoluteUri, false); else Try(uri.AbsoluteUri, https); };
        return true;
    }

    bool NeedsUpgrade(string url) => _app.Settings.HttpsFirst && AddressResolver.NeedsHttps(url) && !_app.MayUseHttp(new Uri(url).Host, _private);

    /// <summary>The address to open in place of another one, and whether to try it over https.</summary>
    (string Url, bool Upgrade) Wanted(string url)
    {
        var clean = _app.Settings.CleanLinks && _app.IsProtected(url, _private) ? CleanLinks.Clean(url) : url;
        return (clean, NeedsUpgrade(clean));
    }

    static bool Same(string a, string b) => a == b || Uri.TryCreate(a, UriKind.Absolute, out var x) && Uri.TryCreate(b, UriKind.Absolute, out var y) && x.AbsoluteUri == y.AbsoluteUri;

    /// <summary>A script can send back to http too, which looks like a new visit each time.</summary>
    bool TooOften(string url)
    {
        long now = Environment.TickCount64;
        _times.RemoveAll(t => now - t.At > 10000);
        _times.Add((url, now));
        return _times.Count(t => t.Url == url) > 3;
    }

    /// <summary>Does something a moment later, unless another address was opened by then.</summary>
    void Later(Action a)
    {
        ulong before = _current;
        _app.UiPost(() => { if (_current == before) Do(a); });
    }

    static void Do(Action a)
    {
        try { a(); }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException or ArgumentException) { } // the view was closed
    }

    async void Try(string http, string https)
    {
        ulong before = _current;
        bool local = await _app.IsLocalNameAsync(new Uri(http).Host);
        if (_current != before) return; // something else was opened meanwhile
        if (local) { Later(() => { Expect(http); _core.Navigate(http); }); return; }
        Later(() => { Expect(https, http); _core.Navigate(https); });
        await Task.Delay(Patience);
        Later(() => { if (_instead == http) Ask(http, false); });
    }

    async void Ask(string http, bool badCertificate)
    {
        _instead = null;
        _replaced.Add(_current);
        ulong before = _current;
        bool local = await _app.IsLocalNameAsync(new Uri(http).Host);
        if (_current == before) Later(() => _core.Navigate(local ? http : AddressResolver.InsecurePage(http, badCertificate)));
    }

    /// <summary>Call when a navigation has ended. True when another address is opened in its place. Gives an address to open without asking, if there is one.</summary>
    public bool Completed(CoreWebView2NavigationCompletedEventArgs e, out string? open)
    {
        open = null;
        if (_replaced.Remove(e.NavigationId))
        {
            // Only now, because the engine ignores a request for the address that it is still busy with.
            if (e.NavigationId == _current && _then is { } then) { _then = null; Later(then); }
            return true;
        }
        if (e.IsSuccess || _instead is not { } http || e.NavigationId != _current) return false;
        _instead = null;
        if (e.HttpStatusCode != 0 || !_core.Source.StartsWith("https:", StringComparison.Ordinal) || new Uri(_core.Source).Host != new Uri(http).Host
            || e.WebErrorStatus is CoreWebView2WebErrorStatus.HostNameNotResolved or CoreWebView2WebErrorStatus.Disconnected or CoreWebView2WebErrorStatus.OperationCanceled) return false;
        bool silent = !_app.Settings.HttpsFirst || !AddressResolver.NeedsHttps(http) || _app.MayUseHttp(new Uri(http).Host, _private);
        if (!silent)
        {
            bool bad = e.WebErrorStatus is CoreWebView2WebErrorStatus.CertificateCommonNameIsIncorrect or CoreWebView2WebErrorStatus.CertificateExpired or CoreWebView2WebErrorStatus.CertificateIsInvalid
                or CoreWebView2WebErrorStatus.CertificateRevoked or CoreWebView2WebErrorStatus.ClientCertificateContainsErrors;
            Later(() => Ask(http, bad));
            return true;
        }
        // Without asking only when there was no answer. A wrong certificate can mean that someone is in between.
        if (e.WebErrorStatus is not (CoreWebView2WebErrorStatus.Unknown or CoreWebView2WebErrorStatus.CannotConnect or CoreWebView2WebErrorStatus.ConnectionAborted
            or CoreWebView2WebErrorStatus.ConnectionReset or CoreWebView2WebErrorStatus.ServerUnreachable or CoreWebView2WebErrorStatus.Timeout)) return false;
        open = http;
        return false;
    }

    /// <summary>The button on the page that asks.</summary>
    public bool Run(Nic nic, NicSource source)
    {
        if (source != NicSource.InternalPage || nic.Command != "http.allow" || !AddressResolver.NeedsHttps(nic.Target)) return false;
        _app.AllowHttp(new Uri(nic.Target).Host, _private);
        Later(() => _core.Navigate(nic.Target));
        return true;
    }
}
