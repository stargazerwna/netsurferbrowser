using System.Drawing;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using NetSurfer.Core;
using static NetSurfer.Tests.UiHost;

namespace NetSurfer.Tests;

[Trait("Kind", "Window")]
public class WindowTests(UiHost ui) : IClassFixture<UiHost>
{
    [Fact]
    public Task StartPageAndSearchBox() => ui.Run(async () =>
    {
        var w = await ui.Open("");
        var core = w.ActiveTab!.Core!;
        Assert.Equal(AddressResolver.Start, core.Source);
        Assert.Equal("", w.AddressBox.Text);
        Assert.Equal("True", await Js(core, "[...document.images].every(i=>i.complete&&i.naturalWidth>0)&&document.images.length>0"));
        await ui.Shot(w, "start");
        var status = w.Controls.OfType<StatusStrip>().Single();
        foreach (ToolStripItem i in status.Items) if (i.Available) Assert.True(i.Placement == ToolStripItemPlacement.Main && status.DisplayRectangle.Contains(i.Bounds), $"{i.Text}: {i.Placement} {i.Bounds} in {status.DisplayRectangle}");
        await Js(core, "document.querySelector('input[name=q]').value='nic:test'");
        // The search form is answered by the program, not by a web address.
        await core.ExecuteScriptAsync("document.querySelector('form').requestSubmit()");
        Assert.Contains("test ok", await AnswerBox());
    });

    [Fact]
    public Task BrowsingHistoryBackAndForward() => ui.Run(async () =>
    {
        var w = await ui.Open(ui.Site + "one");
        var core = w.ActiveTab!.Core!;
        Assert.Equal("Page One - NetSurfer Browser", w.Text);
        Assert.Equal(ui.Site + "one", w.AddressBox.Text);
        await Click(core, "#a");
        await Loaded(w, "/two");
        Assert.True(core.CanGoBack);
        w.PressButton("Back");
        await Loaded(w, "/one");
        w.PressButton("Forward");
        await Loaded(w, "/two");
        Assert.Equal("Page Two", ui.App.History.Find(ui.Site + "two")!.Title);
        await Until(() => w.ActiveTab!.Icon != null, "the page icon");
        w.HandleKey(Keys.Control | Keys.Oemplus);
        Assert.Equal(1.1, w.ActiveTab!.View.ZoomFactor, 2);
        w.HandleKey(Keys.Control | Keys.D0);
        w.HandleKey(Keys.Control | Keys.U);
        await Until(() => w.Tabs.Count == 2 && w.ActiveTab!.Url.StartsWith("view-source:"), "the source view");
    });

    [Fact]
    public Task CommandsFromPages() => ui.Run(async () =>
    {
        var w = await ui.Open(ui.Site + "nic");
        await Click(w.ActiveTab!.Core!, "#shell");
        Assert.Contains("surf.shell", await AnswerBox());
        await Click(w.ActiveTab!.Core!, "#to");
        await Loaded(w, "/two");
        // Without a click the command must do nothing.
        w.Navigate(ui.Site + "nicauto");
        await Loaded(w, "/nicauto");
        await Task.Delay(1200);
        Assert.EndsWith("/nicauto", w.ActiveTab!.Url);
    });

    [Fact]
    public Task Popups() => ui.Run(async () =>
    {
        var w = await ui.Open(ui.Site + "popup");
        await Until(() => w.StatusText.Contains("/two"), "the blocked window note");
        Assert.Single(w.Tabs);
        var first = w.ActiveTab!;
        await ui.Shot(w, "popup-blocked");
        await Click(first.Core!, "#p");
        await Until(() => w.Tabs.Count == 2 && w.ActiveTab!.Title == "Child", "the new tab");
        await Until(() => first.Title == "Child was here", "the child page to reach its opener");
        w.CloseTab(w.ActiveTab!);
        Assert.Same(first, w.ActiveTab);
        w.HandleKey(Keys.Control | Keys.Shift | Keys.T);
        await Loaded(w, "/child");
    });

    /// <summary>A private window says so in its title, next to the Location box and on its start page, in every look and language.</summary>
    [Theory]
    [InlineData("NetSurfer Light", "en", "Private window")]
    [InlineData("NetSurfer Dark", "el", "Ιδιωτικό παράθυρο")]
    [InlineData("Grey NS marble", "en", "Private window")]
    [InlineData("Grey NS marble", "el", "Ιδιωτικό παράθυρο")]
    public Task PrivateWindowsSaySo(string theme, string lang, string label) => ui.Run(async () =>
    {
        var old = ui.App.Settings.Theme;
        try
        {
            ui.App.Settings.Language = lang;
            ui.App.Settings.ProtectionSeen = true;
            ui.App.UseTheme(theme);
            ui.App.ApplySettings();
            ui.App.History.Visit("https://seen-before.test/", "Seen before", DateTime.Now);
            var normal = await ui.Open("netsurfer:start");
            Assert.Empty(normal.ExtensionBar.Items.OfType<PrivateBadge>());
            const string Body = "document.body.innerText";
            Assert.DoesNotContain(lang == "en" ? "private window" : "ιδιωτικό", await Js(normal.ActiveTab!.Core!, Body));
            Assert.Contains("Seen before", await Js(normal.ActiveTab.Core!, Body));

            var w = await ui.Open("netsurfer:start", true);
            await Task.Delay(300);
            Assert.EndsWith($"({label})", w.Text);
            var text = await Js(w.ActiveTab!.Core!, Body);
            Assert.Contains(lang == "en" ? "This is a private window" : "Αυτό είναι ένα ιδιωτικό παράθυρο", text);
            Assert.Equal(label, w.ExtensionBar.Items.OfType<PrivateBadge>().Single().Text);
            Assert.Contains("uBlock Origin Lite", text);
            Assert.DoesNotContain("Seen before", text);
            await ui.Shot(w, $"private-{theme[^4..]}-{lang}");
            // The label stays on every page, and in the smallest window.
            w.Navigate(ui.Site + "one");
            await Loaded(w, "/one");
            w.Size = w.MinimumSize;
            await Task.Delay(300);
            await ui.Shot(w, $"private-small-{theme[^4..]}-{lang}");
            var badge = w.ExtensionBar.Items.OfType<PrivateBadge>().Single();
            Assert.Equal((label.Split(' ')[0], true, false), (badge.Text, badge.Visible, badge.IsOnOverflow));
            Assert.True(w.ClientRectangle.Contains(w.RectangleToClient(w.ExtensionBar.RectangleToScreen(badge.Bounds))));
        }
        finally { ui.App.Settings.Language = "en"; ui.App.UseTheme(old); ui.App.ApplySettings(); }
    });

    /// <summary>What the start page of a private window promises: cookies are gone when all private windows are closed.</summary>
    [Fact]
    public Task PrivateCookiesEndWithTheWindows() => ui.Run(async () =>
    {
        var normal = await ui.Open(ui.Site + "one");
        var a = await ui.Open(ui.Site + "one", true);
        await Js(a.ActiveTab!.Core!, "document.cookie = 'secret=1; max-age=9999', localStorage.secret = '1'");
        var b = await ui.Open(ui.Site + "one", true);
        const string What = "(document.cookie.includes('secret') ? 'cookie ' : '') + (localStorage.secret ? 'storage' : '')";
        Assert.Equal("cookie storage", await Js(b.ActiveTab!.Core!, What));
        Assert.Equal("", await Js(normal.ActiveTab!.Core!, What));
        a.Close();
        b.Close();
        await Task.Delay(1500);
        var c = await ui.Open(ui.Site + "one", true);
        Assert.Equal("", await Js(c.ActiveTab!.Core!, What));
    });

    [Fact]
    public Task PrivateWindowLeavesNoHistory() => ui.Run(async () =>
    {
        var w = await ui.Open(ui.Site + "script?private", true);
        Assert.True(w.ActiveTab!.Core!.Profile.IsInPrivateModeEnabled);
        Assert.Null(ui.App.History.Find(ui.Site + "script?private"));
        Assert.DoesNotContain(ui.App.Settings.LastTabs, u => u.Contains("private"));
        await ui.Shot(w, "private");
    });

    [Fact]
    public Task UserAgentHasTheNsbrMark() => ui.Run(async () =>
    {
        var s = ui.App.Settings;
        try
        {
            var w = await ui.Open(ui.Site + "one");
            Assert.Matches(@"^Mozilla/5\.0 \(Windows NT .*Chrome/\d+.* NSBR/4\.4$", ui.LastAgent);
            Assert.Equal(ui.LastAgent, await Js(w.ActiveTab!.Core!, "navigator.userAgent"));
            s.UserAgent = "Mozilla/4.0 (compatible; NetsurferIII; Win32; NSBR 3.0)";
            ui.App.ApplySettings();
            w.Navigate(ui.Site + "two");
            await Loaded(w, "/two");
            Assert.Equal(s.UserAgent, ui.LastAgent);
            s.UserAgent = "";
            ui.App.ApplySettings();
            w.Navigate(ui.Site + "one");
            await Loaded(w, "/one");
            Assert.EndsWith(" NSBR/4.4", ui.LastAgent);
        }
        finally { s.UserAgent = ""; ui.App.ApplySettings(); }
    });

    [Fact]
    public Task EveryViewSendsTheNsbrMark() => ui.Run(async () =>
    {
        lock (ui.Agents) ui.Agents.Clear();
        lock (ui.Requests) ui.Requests.Clear();
        var w = await ui.Open(ui.Site + "popup");
        await Click(w.ActiveTab!.Core!, "#p");
        await Until(() => w.Tabs.Count == 2 && w.ActiveTab!.Title == "Child", "the new tab");
        Assert.EndsWith(" NSBR/4.4", await Js(w.ActiveTab!.Core!, "navigator.userAgent"));
        w.PressButton("MiniBrowser");
        await Until(() => w.Mini.View.CoreWebView2?.DocumentTitle == "Child", "the MiniBrowser");
        w.ShowCompare(ui.Site + "two", true);
        await Until(() => w.Info.View.CoreWebView2?.DocumentTitle == "Page Two", "the compared page");
        w.PressButton("MiniBrowser");
        w.PressButton("WebInfo");
        await ui.Open(ui.Site + "one", true);
        w.Navigate(ui.Site + "workers");
        await Until(() => { lock (ui.Requests) return ui.Requests.Count(r => r.StartsWith("/seen-")) == 2; }, "both workers");
        lock (ui.Agents) Assert.Equal([], ui.Agents.Where(a => !a.Agent.EndsWith(" NSBR/4.4")));
        lock (ui.Requests) Assert.Equal([], ui.Requests.Where(r => r.StartsWith("/seen-") && !r.EndsWith(" NSBR/4.4")));
    });

    static void Press(ToolStrip bar, ToolStripItem item, MouseButtons button)
    {
        var p = item.Bounds.Location + new Size(12, item.Height / 2);
        if (button == MouseButtons.Right) RightClick(bar.Handle, p.X, p.Y); else MiddleClick(bar.Handle, p.X, p.Y);
    }

    static async Task<ContextMenuStrip> PopupOf(MainForm w, Action open)
    {
        var old = w.Popup;
        open();
        await Until(() => w.Popup != old && w.Popup!.Visible, "a right-click menu", 4000);
        return w.Popup!;
    }

    static void Choose(ContextMenuStrip m, string text)
    {
        var item = Named(m, text);
        Assert.True(item.Enabled, text);
        item.PerformClick();
        m.Close();
    }

    static ToolStripItem Named(ContextMenuStrip m, string text) => m.Items.Cast<ToolStripItem>().Single(i => i.Text!.Replace("&", "") == text);

    [Fact]
    public Task UpdatesAreCheckedAndAskedFor() => ui.Run(async () =>
    {
        await ui.Open(ui.Site + "one");
        var u = ui.App.Updates;
        var asked = new List<string>();
        string? run = null;
        u.Address = ui.Site + "update.js";
        u.LinksAddress = ui.Site + "links.js";
        UiHost.Site_["/links.js"] = """{"links":[{"en":"Something <new>","url":"https://netsurferbrowser.com/new/"}]}""";
        ui.App.Settings.CheckForUpdates = false;
        await u.CheckAsync(false);
        Assert.Same(StartLinks.BuiltIn, ui.App.OwnLinks);
        ui.App.Settings.CheckForUpdates = true;
        u.Run = f => run = f;
        async Task Offer(string version, byte[] file, bool yes)
        {
            UiHost.Site_["/update.js"] = $$"""{"version":"{{version}}","url":"SITEfile","sha256":"{{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file))}}"}""";
            u.Answer = i => { asked.Add(i.Version.ToString()); return yes; };
            await u.CheckAsync(false);
        }
        await Offer(Updates.Current.ToString(), [1, 2, 3], true);
        Assert.Empty(asked);
        // The links of the start page came along, and a bad file does not take them away.
        string Start() => ui.App.Pages.Render(AddressResolver.InternalBase + "start")!;
        Assert.Contains("<a href=\"https://netsurferbrowser.com/new/\">Something &lt;new&gt;</a>", Start());
        UiHost.Site_["/links.js"] = "<html>not found</html>";
        Assert.InRange(ui.App.Settings.NextUpdateCheck, DateTime.UtcNow.AddHours(23), DateTime.UtcNow.AddHours(25));
        await Offer("99.0.0", [1, 2, 3], false);
        Assert.Equal((1, null), (asked.Count, run));
        Assert.True(ui.App.Settings.NextUpdateCheck > DateTime.UtcNow.AddDays(6));
        // A file that is not the one that was announced must not run.
        await Offer("99.0.0", [9], true);
        Assert.Null(run);
        await Offer("99.0.0", [1, 2, 3], true);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(run!));
        Assert.Contains("https://netsurferbrowser.com/new/", Start());
        Directory.Delete(Path.GetDirectoryName(run!)!, true);
    });

    [Fact]
    public Task BarsTabsAndLinksHaveRightClickMenus() => ui.Run(async () =>
    {
        ui.App.SetLinks([new Link("Two", ui.Site + "two", ""), new Link("Child", ui.Site + "script", "")]);
        var w = await ui.Open(ui.Site + "one");
        var bars = w.Controls.OfType<ToolStrip>().ToList();
        var links = bars.Single(b => b.Items.Cast<ToolStripItem>().Any(i => i.Tag is Link));
        var tabs = bars.OfType<TabStrip>().Single();
        ToolStripItem First() => links.Items.Cast<ToolStripItem>().First(i => i.Tag is Link);

        // A right-click on a link must open its menu and nothing else.
        var m = await PopupOf(w, () => Press(links, First(), MouseButtons.Right));
        await ui.Shot(w, "rightclick-link");
        await Task.Delay(300);
        Assert.EndsWith("/one", w.ActiveTab!.Url);
        // Right-clicking something else while a menu is open must open the other menu.
        m = await PopupOf(w, () => Press(tabs, tabs.TabItems.First(), MouseButtons.Right));
        m = await PopupOf(w, () => Press(links, First(), MouseButtons.Right));
        Choose(m, "Open in New Tab");
        await Until(() => w.Tabs.Count == 2 && w.ActiveTab!.Title == "Page Two", "the link in a new tab");
        m = await PopupOf(w, () => Press(links, links.Items.Cast<ToolStripItem>().Where(i => i.Tag is Link).ElementAt(1), MouseButtons.Right));
        Choose(m, "Delete");
        Assert.Equal("Two", ui.App.Links.Single().Name);
        // A middle click opens one background tab and leaves this page alone.
        Press(links, First(), MouseButtons.Middle);
        await Until(() => w.Tabs.Count == 3, "the background tab");
        await Task.Delay(300);
        Assert.Equal((3, w.Tabs[1]), (w.Tabs.Count, w.ActiveTab));

        // Tabs: the menu is for the tab under the mouse, not the active one.
        m = await PopupOf(w, () => Press(tabs, tabs.TabItems.First(), MouseButtons.Right));
        Assert.Same(w.Tabs[1], w.ActiveTab);
        await PictureOf(m, "rightclick-tab");
        Choose(m, "Close Other Tabs");
        Assert.EndsWith("/one", w.Tabs.Single().Url);
        m = await PopupOf(w, () => Press(tabs, tabs.TabItems.First(), MouseButtons.Right));
        Choose(m, "Duplicate Tab");
        await Until(() => w.Tabs.Count == 2 && w.ActiveTab!.Title == "Page One", "the copy of the tab");

        // Every bar offers the list of toolbars, also on its empty parts.
        foreach (var bar in bars.Where(b => b.Visible))
        {
            m = await PopupOf(w, () => RightClick(bar.Handle, bar.Width - 3, bar.Height / 2));
            Assert.Contains(m.Items.Cast<ToolStripItem>(), i => i.Text == "Customize Toolbar...");
            m.Close();
        }
        // Buttons and menu titles are part of their bar, also a button that is greyed out.
        var back = bars.Concat(w.Controls.Cast<Control>().SelectMany(c => c.Controls.OfType<ToolStrip>())).SelectMany(b => b.Items.Cast<ToolStripItem>()).First(i => i.Name == "Back");
        Assert.False(back.Enabled);
        foreach (var item in new[] { back, w.MainMenuStrip!.Items[0] })
        {
            m = await PopupOf(w, () => Press(item.Owner!, item, MouseButtons.Right));
            Assert.Contains(m.Items.Cast<ToolStripItem>(), i => i.Text == "Customize Toolbar...");
            m.Close();
        }
        m = await PopupOf(w, () => RightClick(w.MainMenuStrip!.Handle, w.MainMenuStrip.Width - 3, 8));
        Assert.True(((ToolStripMenuItem)Named(m, "Links Toolbar")).Checked);
        Choose(m, "Links Toolbar");
        Assert.False(links.Visible);
        w.ToggleBar(nameof(Settings.ShowLinks));
    });

    [Fact]
    public Task BookmarksAndTheLocationBoxHaveRightClickMenus() => ui.Run(async () =>
    {
        ui.App.SetBookmarks([new() { Title = "Two", Url = ui.Site + "two" }, new() { Title = "One", Url = ui.Site + "one" }]);
        var w = await ui.Open(ui.Site + "one");
        var menu = w.MainMenuStrip!.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == "&Bookmarks");
        menu.ShowDropDown();
        var item = menu.DropDownItems.Cast<ToolStripItem>().Single(i => i.Text == "Two");
        var m = await PopupOf(w, () => Press(menu.DropDown, item, MouseButtons.Right));
        await Task.Delay(300);
        Assert.EndsWith("/one", w.ActiveTab!.Url);
        Assert.True(m.Visible);
        Choose(m, "Delete");
        Assert.Equal("One", ui.App.Bookmarks.Single().Title);

        w.HandleKey(Keys.Alt | Keys.D);
        RightClick(EditBoxOf(w.AddressBox), 20, 8);
        await Until(() => SystemMenuOpen(), "the Location box's menu", 4000);
        CloseSystemMenu();
    });

    [Fact]
    public Task EditorsHaveRightClickMenus() => ui.Run(async () =>
    {
        ui.App.SetBookmarks([new() { Title = "F", Url = Bookmark.FolderUrl }, new() { Level = 2, Title = "In", Url = "https://in.com/" }, new() { Title = "B", Url = "https://b.com/" }]);
        using var f = new BookmarkEditor(ui.App);
        f.Show();
        async Task Pick(TreeNode n, string text)
        {
            // The tree reads the real mouse for its own part of a right-click, so the menu is asked for as the menu key does.
            f.Tree.SelectedNode = null;
            RightButtonDown(f.Tree, n.Bounds.X + 4, n.Bounds.Y + 5);
            Assert.Same(n, f.Tree.SelectedNode);
            AskForMenu(f.Tree.Handle);
            await Until(() => f.Tree.ContextMenuStrip!.Visible && f.Tree.SelectedNode == n, "the bookmark menu", 4000);
            if (text == "Paste") await PictureOf(f.Tree.ContextMenuStrip!, "rightclick-editor");
            Named(f.Tree.ContextMenuStrip!, text).PerformClick();
            f.Tree.ContextMenuStrip!.Close();
        }
        await Pick(f.Tree.Nodes[0], "Copy");
        await Pick(f.Tree.Nodes[1], "Paste");
        Assert.Equal(["F", "In", "B", "F", "In"], f.Collect().Select(b => b.Title));
        await Pick(f.Tree.Nodes[1], "Cut");
        await Pick(f.Tree.Nodes[0], "Paste");
        Assert.Equal([("F", 1), ("In", 2), ("B", 2), ("F", 1), ("In", 2)], f.Collect().Select(b => (b.Title, b.Level)));
        await Pick(f.Tree.Nodes[1], "Delete");
        Assert.Equal(3, f.Collect().Count);
        f.Close();

        using var g = new LinkEditor(ui.App);
        g.Show();
        var cell = g.Grid.GetCellDisplayRectangle(0, 0, false);
        RightClick(g.Grid.Handle, cell.X + 5, cell.Y + 5);
        await Until(() => g.Grid.ContextMenuStrip!.Visible, "the link menu", 4000);
        g.Close();
    });

    [Fact]
    public Task PagesHaveARightClickMenu() => ui.Run(async () =>
    {
        foreach (var url in new[] { ui.Site + "one", "" })
        {
            var w = await ui.Open(url);
            var core = w.ActiveTab!.Core!;
            Assert.True(core.Settings.AreDefaultContextMenusEnabled);
            List<string>? items = null;
            core.ContextMenuRequested += (_, e) => { items = e.MenuItems.Select(i => i.Name).ToList(); };
            nint page = 0;
            await Until(() => (page = PageWindow(w.ActiveTab.View)) != 0, "the page's window");
            RightClick(page, 300, 300);
            await Until(() => items != null, "the page menu on " + core.Source, 4000);
            Assert.True(items!.Count > 3, string.Join(",", items));
            await Until(() => PopupsOf(core.BrowserProcessId).Count > 0, "the page menu to show", 4000);
            Console.WriteLine("MENU " + string.Join(" ", PopupsOf(core.BrowserProcessId)));
            await core.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", """{"type":"keyDown","key":"Escape","windowsVirtualKeyCode":27}""");
        }
    });

    [Fact]
    public Task OriginalHomePage() => ui.Run(async () =>
    {
        var w = await ui.Open(ui.Site + "one");
        w.AddressBox.Text = "res://ns30plus.dll/gohome.htm";
        w.GoFromBox();
        await Loaded(w, "/gohome");
        var core = w.ActiveTab!.Core!;
        Assert.Equal("Welcome to NetSurfer III", w.ActiveTab.Title);
        Assert.Equal("2", await Js(core, "[...document.images].filter(i=>i.complete&&i.naturalWidth>0).length"));
        await ui.Shot(w, "gohome");
        await Click(core, "a[href='nic:browser_ver.history']");
        await Loaded(w, "/releases");
    });

    /// <summary>Needs the Internet.</summary>
    [Fact]
    public Task KeyIconOnSecurePages() => ui.Run(async () =>
    {
        var w = await ui.Open(ui.Site + "one");
        Assert.False(w.KeyShown);
        w.Navigate("https://example.com/");
        await Loaded(w, "example.com/");
        await Until(() => w.KeyShown, "the key icon");
        await ui.Shot(w, "secure");
        w.Navigate(ui.Site + "one");
        await Loaded(w, "/one");
        await Until(() => !w.KeyShown, "the key icon to go away");
    });

    [Fact]
    public Task FallsBackToHttp() => ui.Run(async () =>
    {
        var w = await ui.Open(ui.Site + "one");
        var target = $"localhost:{FreePort()}/x";
        w.ActiveTab!.Navigate(new Address(AddressKind.Navigate, "https://" + target, true));
        await Until(() => w.ActiveTab!.Url == "http://" + target && !w.ActiveTab.Busy, "the http address");
    });

    [Fact]
    public Task PicturesAndScriptsCanBeTurnedOff() => ui.Run(async () =>
    {
        var s = ui.App.Settings;
        try
        {
            s.ShowPictures = s.RunScripts = false;
            ui.App.ApplySettings();
            lock (ui.Requests) ui.Requests.Clear();
            var w = await ui.Open(ui.Site + "one");
            await Task.Delay(300);
            lock (ui.Requests) Assert.DoesNotContain("/pic.png", ui.Requests);
            w.Navigate(ui.Site + "script");
            await Loaded(w, "/script");
            Assert.Equal("Off", w.ActiveTab!.Title);
            s.ShowPictures = s.RunScripts = true;
            ui.App.ApplySettings();
            w.HandleKey(Keys.F5);
            await Until(() => w.ActiveTab!.Title == "On", "scripts to run again");
            w.Navigate(ui.Site + "one");
            await Until(() => { lock (ui.Requests) return ui.Requests.Contains("/pic.png"); }, "the picture");
        }
        finally { s.ShowPictures = s.RunScripts = true; ui.App.ApplySettings(); }
    });

    [Fact]
    public Task WebInfoAndMiniBrowser() => ui.Run(async () =>
    {
        var w = await ui.Open(ui.Site + "one");
        w.PressButton("WebInfo");
        await Until(() => w.Info.View.CoreWebView2?.DocumentTitle.Length > 0, "WebInfo");
        await Until(() => w.Info.View.CoreWebView2.Source.EndsWith("/info"), "page info");
        await Task.Delay(400);
        Assert.Contains("Page One", await Js(w.Info.View.CoreWebView2, "document.body.innerText"));
        w.PressButton("MiniBrowser");
        await Until(() => w.Mini.View.CoreWebView2?.DocumentTitle == "Page One", "the MiniBrowser");
        await ui.Shot(w, "webinfo-mini");
        w.ShowInfo("history");
        await Until(() => w.Info.View.CoreWebView2.Source.EndsWith("/history"), "history");
        await Task.Delay(400);
        // A page in the WebInfo history opens in the main window.
        w.Navigate(ui.Site + "two");
        await Loaded(w, "/two");
        await Task.Delay(600);
        await Click(w.Info.View.CoreWebView2, $"a[href='{ui.Site}one']");
        await Loaded(w, "/one");
        w.ShowCompare(ui.Site + "two", true);
        await Until(() => w.Info.View.CoreWebView2.DocumentTitle == "Page Two", "the compared page");
        await ui.Shot(w, "compare");
        w.PressButton("WebInfo");
        w.PressButton("MiniBrowser");
        Assert.False(w.Info.Visible || w.Mini.Visible);
    });

    [Fact]
    public Task ScreenModes() => ui.Run(async () =>
    {
        var w = await ui.Open(ui.Site + "one");
        var before = w.Bounds;
        w.HandleKey(Keys.F11);
        Assert.Equal((ScreenMode.FullScreen, Screen.FromControl(w).Bounds), (w.Screen_, w.Bounds));
        await ui.Shot(w, "fullscreen");
        w.HandleKey(Keys.F12);
        Assert.Equal(ScreenMode.Theater, w.Screen_);
        Assert.Equal(w.ClientSize, w.ActiveTab!.View.Size);
        w.HandleKey(Keys.Escape);
        Assert.Equal((ScreenMode.Normal, before), (w.Screen_, w.Bounds));
        await ui.Shot(w, "after-fullscreen");
    });

    [Fact]
    public Task SearchModeInTheLocationBox() => ui.Run(async () =>
    {
        var w = await ui.Open(ui.Site + "one");
        w.AddressBox.Text = "?";
        w.GoFromBox();
        Assert.Equal((1, ""), (w.ModeBox.SelectedIndex, w.AddressBox.Text));
        w.GoFromBox();
        Assert.Equal(0, w.ModeBox.SelectedIndex);
        // Suggestions must survive focus changes and new pages.
        w.HandleKey(Keys.Alt | Keys.D);
        w.Navigate(ui.Site + "two");
        await Loaded(w, "/two");
        w.ActiveTab!.View.Focus();
        w.HandleKey(Keys.F5);
        await Until(() => w.AddressBox.AutoCompleteCustomSource.Contains(ui.Site["http://".Length..] + "two"), "the suggestions");
        w.HandleKey(Keys.Alt | Keys.D);
    });

    [Fact]
    public Task EditMenuActsOnThePage() => ui.Run(async () =>
    {
        var w = await ui.Open(ui.Site + "edit");
        var core = w.ActiveTab!.Core!;
        await Click(core, "#t");
        w.EditCommand("selectAll");
        await Task.Delay(300);
        w.EditCommand("delete");
        await Task.Delay(300);
        Assert.Equal("", await Js(core, "document.querySelector('#t').value"));
    });

    [Fact]
    public Task Downloads() => ui.Run(async () =>
    {
        var w = await ui.Open(ui.Site + "one");
        var core = w.ActiveTab!.Core!;
        string? state = null;
        core.DownloadStarting += (_, e) =>
        {
            e.ResultFilePath = Path.Combine(ui.Folder, "nstest.bin");
            e.DownloadOperation.StateChanged += (_, _) => state = e.DownloadOperation.State.ToString();
        };
        w.Navigate(ui.Site + "file");
        await Until(() => state == "Completed", "the download");
        await Until(() => !w.ActiveTab!.Busy, "the page to be idle");
        Assert.Equal(ui.Site + "one", w.ActiveTab!.Url);
        Assert.Equal(3, new FileInfo(Path.Combine(ui.Folder, "nstest.bin")).Length);
    });

    [Theory]
    [InlineData("en", "Grey NS marble")]
    [InlineData("el", "Blue-sea NS marble")]
    [InlineData("en", "Classic without marble")]
    public Task LanguagesSkinsAndDialogs(string lang, string skin) => ui.Run(async () =>
    {
        var s = ui.App.Settings;
        ui.App.SetBookmarks([new() { Title = "Wikipedia", Url = "https://www.wikipedia.org/", Comment = "The free encyclopedia" },
            new() { Title = "Greece", Url = Bookmark.FolderUrl }, new() { Level = 2, Title = "ERT", Url = "https://www.ert.gr/" }, new() { Url = Bookmark.SeparatorUrl }, new() { Title = "GitHub", Url = "https://github.com/" }]);
        try
        {
            s.Language = lang;
            s.Theme = skin;
            ui.App.ApplySettings();
            var w = await ui.Open("");
            await ui.Shot(w, $"main-{lang}-{skin}");
            foreach (var page in new[] { "help", "about", "license", "bookmarks", "releases", "history" })
            {
                w.Navigate("netsurfer:" + page);
                await Loaded(w, "/" + page);
                await ui.Shot(w, $"page-{page}-{lang}-{skin}");
            }
            Form[] forms = [new OptionsForm(ui.App, ui.Site), new ToolbarForm(ui.App), new BookmarkEditor(ui.App), new LinkEditor(ui.App)];
            foreach (var f in forms)
            {
                f.StartPosition = FormStartPosition.CenterScreen;
                f.Show();
                await ui.Shot(f, $"{f.GetType().Name}-{lang}-{skin}");
                f.Close();
                f.Dispose();
            }
            foreach (ToolStripMenuItem m in w.MainMenuStrip!.Items) { m.ShowDropDown(); await Task.Delay(20); m.HideDropDown(); }
        }
        finally { s.Language = "en"; s.Theme = "Grey NS marble"; ui.App.ApplySettings(); }
    });
}
