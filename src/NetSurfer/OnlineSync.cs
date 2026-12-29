using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using NetSurfer.Core;

namespace NetSurfer;

/// <summary>
/// Keeps the bookmarks here and those on bookmarks.netsurferbrowser.com the same. Off until the user turns it on.
/// It uses the sign-in that the user has made on the site, and sends it to that site only.
/// </summary>
sealed class OnlineSync : IDisposable
{
    public enum Result { Off, Never, Waiting, NotSignedIn, NoAccess, Failed, ManyDeletes, Done }

    static readonly TimeSpan Often = TimeSpan.FromMinutes(10), AfterChange = TimeSpan.FromSeconds(5);
    static readonly HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(60) };

    readonly NsApp _app;
    readonly string _state, _backups;
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 2000 };
    DateTime _next = DateTime.UtcNow.AddSeconds(15);
    bool _busy, _applying, _disposed;
    string? _refused;

    /// <summary>For tests.</summary>
    internal string Site = "https://bookmarks.netsurferbrowser.com";
    internal Func<int, DialogResult>? Answer;

    public OnlineSync(NsApp app, string stateFile, string backupFolder)
    {
        (_app, _state, _backups) = (app, stateFile, backupFolder);
        app.BookmarksChanged += () => { if (!_applying) Soon(AfterChange); };
        _timer.Tick += async (_, _) =>
        {
            if (!On || _busy || DateTime.UtcNow < _next) return;
            // Signed out: only looks at the cookies here, and asks the site nothing until there is a new one.
            if (Last == Result.NotSignedIn && (await CookieAsync() is not { } c || c == _refused)) { Soon(TimeSpan.FromSeconds(10)); return; }
            await SyncAsync(false);
        };
        _timer.Start();
    }

    public bool On => _app.Settings.SyncBookmarks;
    public Result Last { get; private set; } = Result.Never;
    public DateTime LastTime { get; private set; }
    /// <summary>A sync has ended. True when something online has changed.</summary>
    public event Action<bool>? Finished;

    public void Soon(TimeSpan wait) { var at = DateTime.UtcNow + wait; if (at < _next || Last == Result.NotSignedIn) _next = at; }

    public void Turn(bool on)
    {
        _app.Settings.SyncBookmarks = on;
        _app.SaveSettings();
        Last = Result.Never;
        // Turned on again later, the lists are joined again. An old record would take what changed in between for deletions.
        if (!on) try { File.Delete(_state); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public string Status => !On ? _app.Lang["x.sync.off"] : _busy ? _app.Lang["x.sync.busy"] : Last switch
    {
        Result.NotSignedIn => _app.Lang["x.sync.signIn"],
        Result.NoAccess => _app.Lang["x.sync.noAccess"],
        Result.Failed => _app.Lang["x.sync.failed"],
        Result.ManyDeletes => _app.Lang["x.sync.many"],
        Result.Done => string.Format(_app.Lang["x.sync.done"], LastTime.ToString("t")),
        _ => _app.Lang["x.sync.wait"],
    };

    sealed class SiteException(Result result) : Exception { public Result Result { get; } = result; }

    /// <param name="asked">The user is waiting for it, so it may ask a question.</param>
    public async Task<Result> SyncAsync(bool asked)
    {
        if (!On) return Result.Off;
        if (_busy) return Last;
        _busy = true;
        bool sent = false;
        try
        {
            Last = await RunAsync(asked, () => sent = true);
            if (Last == Result.Done) LastTime = DateTime.Now;
        }
        catch (SiteException e) { Last = e.Result; }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException or JsonException or FormatException
            or InvalidOperationException or KeyNotFoundException or System.Runtime.InteropServices.COMException) { Last = Result.Failed; }
        finally { _busy = false; _next = DateTime.UtcNow + (Last is Result.NotSignedIn or Result.Waiting ? TimeSpan.FromSeconds(10) : Often); }
        if (!_disposed) Finished?.Invoke(sent);
        return Last;
    }

    async Task<Result> RunAsync(bool asked, Action sending)
    {
        var cookie = await CookieAsync() ?? throw new SiteException(Result.NotSignedIn);
        _refused = cookie; // until the site knows it
        var me = await GetAsync("/api/auth/session", cookie);
        if (me.ValueKind != JsonValueKind.Object || !me.TryGetProperty("user", out var user) || Text(user, "id") is not { Length: > 0 } account) throw new SiteException(Result.NotSignedIn);
        var (online, shared) = await ReadAsync(cookie, account);
        _refused = null;

        // From here to the end of the changes here nothing waits, so the user can't change the list in between.
        // An open editor would later save its older list over the new one.
        if (_disposed || !On) return Result.Off;
        if (Application.OpenForms.OfType<BookmarkEditor>().Any()) return Result.Waiting;
        var last = _app.BookmarksWereRead ? SyncState.Load(_state) : new SyncState();
        var plan = SyncPlan.Make(_app.Bookmarks, online, last, account, shared);
        if (plan.DeletesMuch)
        {
            if (!asked) return Result.ManyDeletes;
            var before = _app.Bookmarks;
            var answer = Answer?.Invoke(plan.LocalDeletes + plan.OnlineDeletes.Count)
                ?? MessageBox.Show(_app.LastWindow, string.Format(_app.Lang["x.sync.manyAsk"], plan.LocalDeletes + plan.OnlineDeletes.Count), "NetSurfer Online Bookmarks", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (answer == DialogResult.Cancel || !ReferenceEquals(before, _app.Bookmarks)) return Result.ManyDeletes;
            // "No" joins the lists, so everything that is missing on one side comes back.
            if (answer == DialogResult.No) plan = SyncPlan.Make(_app.Bookmarks, online, new SyncState(), account, shared);
        }
        if (plan.LocalChanged)
        {
            Backup();
            _applying = true;
            try { if (!_app.SetBookmarks(plan.Local)) return Result.Failed; } // not saved, so it must not be recorded either
            finally { _applying = false; }
        }
        plan.State.Save(_state);
        _app.BookmarksWereRead = true;
        if (!plan.SendsSomething) return Result.Done;

        sending();
        var done = new HashSet<string>();
        try
        {
            foreach (var part in Parts(plan.Uploads))
            {
                await SendAsync(HttpMethod.Post, "/api/bookmarks/import", cookie, new { isPublic = false, bookmarks = part.Select(u => new { url = u.Url, title = u.Title, description = u.Note, collection = u.Path }) });
                done.UnionWith(part.Select(u => u.Url));
            }
            var failed = new HashSet<string>();
            foreach (var e in plan.Edits)
                await TryAsync(e.Url, () => SendAsync(HttpMethod.Put, $"/api/bookmarks?id={e.Id}", cookie, new { title = e.Title, description = e.Note }));
            foreach (var m in plan.Moves)
                await TryAsync(m.Url, async () =>
                {
                    // An address that is there already is only put into the collection.
                    if (m.Path.Length > 0) await SendAsync(HttpMethod.Post, "/api/bookmarks/import", cookie, new { isPublic = false, bookmarks = new[] { new { url = m.Url, title = m.Title, collection = m.Path } } });
                    if (m.FromCollection != null) await SendAsync(HttpMethod.Delete, $"/api/collections/{Uri.EscapeDataString(m.FromCollection)}/bookmarks", cookie, new { bookmarkId = m.Id });
                });
            foreach (var (url, ids) in plan.OnlineDeletes)
                await TryAsync(url, async () => { foreach (var id in ids) await SendAsync(HttpMethod.Delete, $"/api/bookmarks?id={id}", cookie, null); });
            done.ExceptWith(failed);

            // One bookmark that the site refuses must not stop the others.
            async Task TryAsync(string url, Func<Task> send)
            {
                try { await send(); done.Add(url); }
                catch (HttpRequestException e) when (e.StatusCode is { } c && (int)c is >= 400 and < 500) { failed.Add(url); }
            }
        }
        finally
        {
            if (done.Count > 0)
            {
                plan.Sent((await ReadAsync(cookie, account)).Items, done);
                if (On) plan.State.Save(_state);
            }
        }
        return Result.Done;
    }

    /// <summary>The site takes at most 1 MB at a time.</summary>
    static IEnumerable<List<SyncPlan.Upload>> Parts(IEnumerable<SyncPlan.Upload> all)
    {
        var part = new List<SyncPlan.Upload>();
        int size = 0;
        foreach (var u in all)
        {
            int n = 100 + 6 * (u.Url.Length + u.Title.Length + u.Note.Length + u.Path.Length); // a letter can become \u1234
            if (part.Count > 0 && (part.Count == 200 || size + n > 900_000)) { yield return part; (part, size) = ([], 0); }
            part.Add(u);
            size += n;
        }
        if (part.Count > 0) yield return part;
    }

    /// <summary>The last ten lists from before a sync that changed something here.</summary>
    void Backup()
    {
        var file = _app.BookmarkFile;
        if (!File.Exists(file)) return;
        Directory.CreateDirectory(_backups);
        File.Copy(file, Path.Combine(_backups, $"bookmarks-{DateTime.Now:yyyyMMdd-HHmmss}.csr"), true);
        foreach (var old in Directory.GetFiles(_backups, "bookmarks-*.csr").OrderDescending().Skip(10)) File.Delete(old);
    }

    // ---- The site ----

    CoreWebView2? Core => _app.Windows.Where(w => !w.IsPrivate && !w.IsDisposed).SelectMany(w => w.Tabs).Select(t => t.Core).FirstOrDefault(c => c != null);

    /// <summary>The session cookie of the site, or null when the user is not signed in.</summary>
    async Task<string?> CookieAsync()
    {
        try
        {
            if (Core is not { } core) return null;
            var found = (await core.CookieManager.GetCookiesAsync(Site + "/")).Where(c => c.Name.Contains("next-auth.session-token", StringComparison.Ordinal)).ToList();
            return found.Count == 0 ? null : string.Join("; ", found.Select(c => $"{c.Name}={c.Value}"));
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException) { return null; }
    }

    /// <summary>The site makes the sign-in last longer each time it is used, as in a page.</summary>
    async Task KeepSessionAsync(HttpResponseMessage r)
    {
        if (!r.Headers.TryGetValues("Set-Cookie", out var lines) || Core is not { } core) return;
        foreach (var line in lines)
        {
            var c = new CookieContainer();
            try { c.SetCookies(new Uri(Site), line); } catch (CookieException) { continue; }
            foreach (Cookie n in c.GetCookies(new Uri(Site)))
                foreach (var old in await core.CookieManager.GetCookiesAsync(Site + "/"))
                    if (old.Name == n.Name && old.Value == n.Value && n.Expires.ToUniversalTime() > old.Expires.ToUniversalTime()) { old.Expires = n.Expires.ToUniversalTime(); core.CookieManager.AddOrUpdateCookie(old); }
        }
    }

    async Task<JsonElement> SendAsync(HttpMethod method, string path, string cookie, object? body)
    {
        using var q = new HttpRequestMessage(method, Site + path);
        q.Headers.UserAgent.ParseAdd($"NSBR/{NsApp.Version}");
        q.Headers.Add("Cookie", cookie);
        if (body != null) q.Content = JsonContent.Create(body);
        using var r = await Http.SendAsync(q);
        if (r.StatusCode == HttpStatusCode.Unauthorized) throw new SiteException(Result.NotSignedIn);
        var text = await r.Content.ReadAsStringAsync();
        if (r.StatusCode == HttpStatusCode.Forbidden && text.Contains("org_access_denied", StringComparison.Ordinal)) throw new SiteException(Result.NoAccess);
        r.EnsureSuccessStatusCode();
        if (path == "/api/auth/session") await KeepSessionAsync(r);
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement;
    }

    Task<JsonElement> GetAsync(string path, string cookie) => SendAsync(HttpMethod.Get, path, cookie, null);

    static string Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    /// <summary>The user's own bookmarks with the collections that are entirely the user's, and the paths of those that others can see.</summary>
    async Task<(List<OnlineBookmark> Items, HashSet<string> Shared)> ReadAsync(string cookie, string account)
    {
        var tree = await GetAsync("/api/collections", cookie);
        var list = await GetAsync("/api/bookmarks", cookie);
        // Anything else than two lists is not an empty list: it would look as if everything had been deleted.
        if (tree.ValueKind != JsonValueKind.Array || list.ValueKind != JsonValueKind.Array) throw new FormatException();
        var places = new Dictionary<long, List<OnlinePlace>>();
        var shared = new HashSet<string>();
        void Walk(JsonElement c, string above, int depth)
        {
            if (depth > 20 || Text(c, "ownerId") != account) return;
            if (depth == 0 && Text(c, "parentId").Length > 0) return; // inside a collection of someone else
            var path = above + SyncPlan.FolderName(Text(c, "name"));
            if (c.TryGetProperty("isPublic", out var p) && p.ValueKind == JsonValueKind.True || c.TryGetProperty("members", out var m) && m.ValueKind == JsonValueKind.Array && m.GetArrayLength() > 0) shared.Add(path);
            if (c.TryGetProperty("bookmarks", out var bs) && bs.ValueKind == JsonValueKind.Array)
                foreach (var b in bs.EnumerateArray())
                {
                    long id = b.GetProperty("bookmarkId").GetInt64();
                    if (!places.TryGetValue(id, out var at)) places[id] = at = [];
                    at.Add(new(Text(c, "id"), path));
                }
            if (c.TryGetProperty("children", out var cs) && cs.ValueKind == JsonValueKind.Array)
                foreach (var x in cs.EnumerateArray()) Walk(x, path + SyncPlan.Separator, depth + 1);
        }
        foreach (var c in tree.EnumerateArray()) Walk(c, "", 0);
        var items = list.EnumerateArray().Select(b => new OnlineBookmark(b.GetProperty("id").GetInt64(), Text(b, "url"), Text(b, "title"), Text(b, "description"),
            places.TryGetValue(b.GetProperty("id").GetInt64(), out var at) ? at : [])).ToList();
        return (items, shared);
    }

    public void Dispose() { _disposed = true; _timer.Dispose(); }
}
