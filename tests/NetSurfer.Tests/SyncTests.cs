using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using NetSurfer.Core;
using static NetSurfer.Tests.UiHost;

namespace NetSurfer.Tests;

/// <summary>What changes on which side, without a window or a site.</summary>
public class SyncPlanTests
{
    const string A = "https://a.example/", B = "https://b.example/", C = "https://c.example/";
    static Bookmark Page(string url, string title = "", int level = 1, string note = "") => new() { Url = url, Title = title.Length > 0 ? title : url, Level = level, Comment = note };
    static Bookmark Folder(string name, int level = 1) => new() { Url = Bookmark.FolderUrl, Title = name, Level = level };
    static OnlineBookmark On(long id, string url, string title = "", string path = "", string note = "") => new(id, url, title.Length > 0 ? title : url, note, path.Length > 0 ? [new("c-" + path, path)] : []);
    static SyncPlan Make(List<Bookmark> here, List<OnlineBookmark> there, SyncState? last = null, string account = "me", params string[] shared) => SyncPlan.Make(here, there, last ?? new(), account, shared.ToHashSet());
    static SyncState Same(List<Bookmark> here, List<OnlineBookmark> there) => Make(here, there).State;

    [Fact]
    public void TheFirstTimeTheListsAreJoined()
    {
        var p = Make([Folder("News"), Page(A, "Mine", 2), Page(B)], [On(1, A, "Theirs"), On(2, C, "C", "Work / Tools")]);
        Assert.Equal([new SyncPlan.Upload(B, B, "", "")], p.Uploads);
        Assert.Empty(p.OnlineDeletes); Assert.Empty(p.Edits); Assert.Empty(p.Moves);
        Assert.Equal(0, p.LocalDeletes);
        Assert.Equal(["News", "Mine", B, "Work", "Tools", "C"], p.Local.Select(b => b.Title));
        Assert.Equal([1, 2, 1, 1, 2, 3], p.Local.Select(b => b.Level));
    }

    [Fact]
    public void DeletionsPassBothWays()
    {
        List<Bookmark> here = [Page(A), Page(B), Page(C)];
        List<OnlineBookmark> there = [On(1, A), On(2, B), On(3, C)];
        var last = Same(here, there);
        var p = Make([Page(B), Page(C)], [On(1, A), On(2, B)], last);
        Assert.Equal(A, Assert.Single(p.OnlineDeletes).Url);
        Assert.Equal([B], p.Local.Select(b => b.Url));
        Assert.True(p.State.Items.ContainsKey(A)); // tried again if the site does not answer
        p.Sent([On(2, B)], new HashSet<string> { A });
        Assert.Equal([B], p.State.Items.Keys);
    }

    [Fact]
    public void AnotherAccountDeletesNothing()
    {
        List<Bookmark> here = [Page(A), Page(B)];
        var p = Make(here, [], Same(here, [On(1, A), On(2, B)]), "someone else");
        Assert.Equal(2, p.Uploads.Count);
        Assert.Equal(2, p.Local.Count);
        Assert.False(p.LocalChanged);
    }

    [Fact]
    public void AnEmptiedListIsNotBelieved()
    {
        List<Bookmark> here = [Page(A), Page(B), Page(C)];
        List<OnlineBookmark> there = [On(1, A), On(2, B), On(3, C)];
        Assert.True(Make([], there, Same(here, there)).DeletesMuch);
        Assert.True(Make(here, [], Same(here, there)).DeletesMuch);
        Assert.False(Make([Page(A), Page(B)], there, Same(here, there)).DeletesMuch);
    }

    [Fact]
    public void NamesAndFoldersPassBothWays()
    {
        List<Bookmark> here = [Page(A, "A"), Page(B, "B")];
        List<OnlineBookmark> there = [On(1, A, "A"), On(2, B, "B")];
        var last = Same(here, there);
        var p = Make([Folder("New"), Page(A, "A2", 2), Page(B, "B")], [On(1, A, "A"), On(2, B, "B2", "Other", "note")], last);
        Assert.Equal([new SyncPlan.Edit(1, A, "A2", "")], p.Edits);
        Assert.Equal([new SyncPlan.Move(1, A, null, "New", "A2")], p.Moves);
        var b = p.Local.Single(x => x.Url == B);
        Assert.Equal(("B2", "note", 2), (b.Title, b.Comment, b.Level));
        Assert.Equal("Other", p.Local[p.Local.IndexOf(b) - 1].Title);
        // Nothing happens the next time.
        p.Sent([On(1, A, "A2", "New"), On(2, B, "B2", "Other", "note")], new HashSet<string> { A });
        var again = Make(p.Local, [On(1, A, "A2", "New"), On(2, B, "B2", "Other", "note")], p.State);
        Assert.False(again.SendsSomething); Assert.False(again.LocalChanged);
    }

    [Fact]
    public void NothingLandsInACollectionThatOthersSee()
    {
        var p = Make([Folder("Team"), Folder("Inner", 2), Page(A, "A", 3)], [], null, "me", "Team");
        Assert.Equal("NetSurfer Browser / Team / Inner", Assert.Single(p.Uploads).Path);
        p = Make([Folder("Team"), Page(A, "A", 2)], [], null, "me", "Team", "NetSurfer Browser");
        Assert.Equal("", Assert.Single(p.Uploads).Path);
    }

    [Fact]
    public void OnlyWebPagesAreSent()
    {
        var p = Make([Page("nic:surf.home"), Page("file:///C:/x.html"), Page("javascript:alert(1)"), Page(AddressResolver.Start), Page(A)], []);
        Assert.Equal([A], p.Uploads.Select(u => u.Url));
        Assert.Equal(5, p.Local.Count);
    }

    [Fact]
    public void ARestartIsNotAChange()
    {
        List<OnlineBookmark> there = [On(1, A, "Two\nlines ", "X / Y", "a\r\nb"), On(2, B, " B = b ")];
        var p = Make([], there);
        var again = Make(CsrFile.ParseBookmarks(CsrFile.WriteBookmarks(p.Local, "me")), there, p.State);
        Assert.False(again.SendsSomething); Assert.False(again.LocalChanged);
    }
}

/// <summary>Behaves like the site's own API, as its code has it.</summary>
sealed class FakeSite : IDisposable
{
    public sealed record Item(long Id, string Url) { public string Title = "", Note = ""; public bool Public; public HashSet<string> In = []; }
    readonly HttpListener _http = new();
    public string Address { get; }
    public List<Item> Items { get; } = [];
    /// <summary>Paths of collections; true when others can see it.</summary>
    public SortedDictionary<string, bool> Collections { get; } = new(StringComparer.Ordinal);
    public List<string> Log { get; } = [];
    public bool Broken, Refuses;
    long _id;

    public FakeSite() { int port = FreePort(); Address = $"http://localhost:{port}"; _http.Prefixes.Add(Address + "/"); _http.Start(); _ = Serve(); }
    public Item Add(string url, string title, string path = "") { var i = new Item(++_id, url) { Title = title }; if (path.Length > 0) File(i, path); Items.Add(i); return i; }
    void File(Item i, string path) { var parts = path.Split(" / "); for (int n = 1; n <= parts.Length; n++) Collections.TryAdd(string.Join(" / ", parts.Take(n)), false); i.In.Add(path); }

    JsonNode Tree(string path) => new JsonObject
    {
        ["id"] = Convert.ToHexString(Encoding.UTF8.GetBytes(path)), ["name"] = path.Split(" / ")[^1], ["ownerId"] = "u1", ["parentId"] = path.Contains(" / ") ? "x" : null, ["isPublic"] = Collections[path], ["members"] = new JsonArray(),
        ["bookmarks"] = new JsonArray(Items.Where(i => i.In.Contains(path)).Select(i => (JsonNode)new JsonObject { ["bookmarkId"] = i.Id }).ToArray()),
        ["children"] = new JsonArray(Collections.Keys.Where(k => k.StartsWith(path + " / ") && !k[(path.Length + 3)..].Contains(" / ")).Select(Tree).ToArray()),
    };

    async Task Serve()
    {
        while (_http.IsListening)
        {
            HttpListenerContext c;
            try { c = await _http.GetContextAsync().ConfigureAwait(false); } catch (Exception) { return; }
            var path = c.Request.Url!.AbsolutePath; var method = c.Request.HttpMethod;
            var body = c.Request.HasEntityBody ? JsonNode.Parse(await new StreamReader(c.Request.InputStream).ReadToEndAsync().ConfigureAwait(false)) : null;
            bool api = path.StartsWith("/api/"), signedIn = c.Request.Headers["Cookie"]?.Contains("next-auth.session-token=secret") == true;
            object? answer = new { ok = true };
            lock (Log)
            {
                if (api) Log.Add($"{method} {path} {c.Request.UserAgent}");
                long id = long.TryParse(c.Request.QueryString["id"], out var n) ? n : 0;
                if (!api) answer = null;
                else if (path == "/api/auth/session") answer = signedIn ? new { user = new { id = "u1" } } : new { };
                else if (!signedIn) c.Response.StatusCode = 401;
                else if (Refuses) { c.Response.StatusCode = 403; answer = new { code = "org_access_denied" }; }
                else if (Broken) c.Response.StatusCode = 500;
                else if (path == "/api/collections") answer = new JsonArray(Collections.Keys.Where(k => !k.Contains(" / ")).Select(Tree).ToArray());
                else if (path == "/api/bookmarks" && method == "GET") answer = Items.Select(i => new { id = i.Id, url = i.Url, title = i.Title, description = i.Note, isPublic = i.Public }).ToList();
                else if (path == "/api/bookmarks" && method == "PUT") { var i = Items.First(i => i.Id == id); i.Title = (string)body!["title"]!; i.Note = (string)body["description"]!; }
                else if (path == "/api/bookmarks" && method == "DELETE") Items.RemoveAll(i => i.Id == id);
                else if (path == "/api/bookmarks/import")
                    foreach (var b in body!["bookmarks"]!.AsArray())
                    {
                        var url = (string)b!["url"]!;
                        var i = Items.FirstOrDefault(i => i.Url == url);
                        if (i == null) { i = Add(url, (string)b["title"]!); i.Note = (string?)b["description"] ?? ""; i.Public = (bool)body["isPublic"]!; }
                        if ((string?)b["collection"] is { Length: > 0 } at) File(i, at);
                    }
                else if (method == "DELETE" && path.StartsWith("/api/collections/"))
                    Items.First(i => i.Id == (long)body!["bookmarkId"]!).In.Remove(Encoding.UTF8.GetString(Convert.FromHexString(path.Split('/')[3])));
                else c.Response.StatusCode = 404;
            }
            var bytes = answer == null ? "<title>Fake</title>"u8.ToArray() : JsonSerializer.SerializeToUtf8Bytes(answer);
            c.Response.ContentType = answer == null ? "text/html" : "application/json";
            try { await c.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false); c.Response.Close(); } catch (Exception) { }
        }
    }
    public void Dispose() => _http.Close();
}

/// <summary>The whole way: cookies of the engine, the site, the list and its file.</summary>
public class SyncTests(BugHost ui) : IClassFixture<BugHost>
{
    [Fact]
    public Task SyncsWithTheSite() => ui.Run(async () =>
    {
        using var site = new FakeSite();
        var app = ui.App; var sync = app.Sync;
        sync.Site = site.Address;
        var w = await ui.Open(ui.Site + "one");
        site.Add("https://online.example/", "Online one", "Reading / Later");
        app.SetBookmarks([new() { Title = "Mine", Url = "https://mine.example/" }]);

        // Off: not a word to the site.
        Assert.Equal(OnlineSync.Result.Off, await sync.SyncAsync(true));
        app.Settings.SyncBookmarks = true;
        Assert.Equal(OnlineSync.Result.NotSignedIn, await sync.SyncAsync(true));
        Assert.Empty(site.Log);

        var cookies = w.ActiveTab!.Core!.CookieManager;
        // An old sign-in is tried once, not every ten seconds.
        cookies.AddOrUpdateCookie(cookies.CreateCookie("next-auth.session-token", "old", "localhost", "/"));
        Assert.Equal(OnlineSync.Result.NotSignedIn, await sync.SyncAsync(true));
        Assert.Single(site.Log);
        sync.Soon(TimeSpan.Zero);
        await Task.Delay(4500);
        Assert.Single(site.Log);
        cookies.AddOrUpdateCookie(cookies.CreateCookie("next-auth.session-token", "secret", "localhost", "/"));
        Assert.Equal(OnlineSync.Result.Done, await sync.SyncAsync(true));
        Assert.Equal(["Mine", "Reading", "Later", "Online one"], app.Bookmarks.Select(b => b.Title));
        Assert.Contains("Online one", File.ReadAllText(app.BookmarkFile));
        var mine = site.Items.Single(i => i.Url == "https://mine.example/");
        Assert.False(mine.Public);
        Assert.All(site.Log, l => Assert.Contains(" NSBR/", l));
        Assert.Single(Directory.GetFiles(Path.Combine(ui.Folder, "Bookmark backups")));

        // Nothing changed, so nothing is sent.
        site.Log.Clear();
        Assert.Equal(OnlineSync.Result.Done, await sync.SyncAsync(false));
        Assert.All(site.Log, l => Assert.StartsWith("GET ", l));

        // A new name and folder here, a deletion there.
        site.Items.RemoveAll(i => i.Url == "https://online.example/");
        app.SetBookmarks([new() { Title = "Box", Url = Bookmark.FolderUrl }, new() { Title = "Mine 2", Url = "https://mine.example/", Level = 2 }, .. app.Bookmarks.Skip(1).Select(b => b.Clone())]);
        Assert.Equal(OnlineSync.Result.Done, await sync.SyncAsync(false));
        Assert.Equal(("Mine 2", "Box"), (mine.Title, string.Join("|", mine.In)));
        Assert.DoesNotContain(app.Bookmarks, b => b.Title == "Online one");

        // An error loses nothing, and the change goes the next time.
        site.Broken = true;
        app.SetBookmarks([.. app.Bookmarks.Select(b => b.Clone()), new() { Title = "Late", Url = "https://late.example/" }]);
        Assert.Equal(OnlineSync.Result.Failed, await sync.SyncAsync(false));
        site.Broken = false; site.Refuses = true;
        Assert.Equal(OnlineSync.Result.NoAccess, await sync.SyncAsync(false));
        site.Refuses = false;
        Assert.Equal(OnlineSync.Result.Done, await sync.SyncAsync(false));
        Assert.Contains(site.Items, i => i.Title == "Late");

        // Emptied online: asks, and "No" brings everything back.
        site.Add("https://more.example/", "More");
        await sync.SyncAsync(false);
        site.Items.Clear();
        Assert.Equal(OnlineSync.Result.ManyDeletes, await sync.SyncAsync(false));
        Assert.Contains(app.Bookmarks, b => b.Title == "Late");
        sync.Answer = _ => DialogResult.No;
        Assert.Equal(OnlineSync.Result.Done, await sync.SyncAsync(true));
        Assert.Equal(3, site.Items.Count);

        // By itself, soon after a change.
        app.SetBookmarks([.. app.Bookmarks.Select(b => b.Clone()), new() { Title = "Auto", Url = "https://auto.example/" }]);
        await Until(() => { lock (site.Log) return site.Items.Any(i => i.Title == "Auto"); }, "the sync after a change", 14000);
        sync.Turn(false);
        Assert.False(File.Exists(Path.Combine(ui.Folder, "bookmark-sync.json")));
    });

    static IEnumerable<ToolStripMenuItem> Items(ToolStripItemCollection c) => c.OfType<ToolStripMenuItem>().SelectMany(i => Items(i.DropDownItems).Prepend(i));

    [Fact]
    public Task OnlyAYesTurnsSyncOn() => ui.Run(async () =>
    {
        using var site = new FakeSite();
        ui.App.Sync.Site = site.Address;
        ui.App.Settings.SyncBookmarks = false;
        ui.App.Settings.ShowWebInfo = false;
        var w = await ui.Open(ui.Site + "one");
        await ui.App.Extensions.Ready;
        w.ActiveTab!.Core!.CookieManager.DeleteAllCookies();
        ToolStripMenuItem Switch() => All(w).OfType<ToolStrip>().SelectMany(m => Items(m.Items)).First(i => i.Text == ui.App.Lang["x.sync.on"]);
        w.BeginInvoke(() => Switch().PerformClick());
        Assert.Contains("NerdID", await AnswerBox(7));
        Assert.False(ui.App.Sync.On);
        w.BeginInvoke(() => Switch().PerformClick());
        await AnswerBox(6);
        // Not signed in, so the site opens in the panel.
        await Until(() => w.Info.Visible && w.Info.Page.StartsWith("ext:"), "the sign-in in the panel");
        Assert.True(ui.App.Sync.On);
        Assert.Empty(site.Log);
        Switch().PerformClick();
        Assert.False(ui.App.Sync.On);
    });
    static IEnumerable<Control> All(Control c) => c.Controls.Cast<Control>().SelectMany(x => All(x).Prepend(x));
}
