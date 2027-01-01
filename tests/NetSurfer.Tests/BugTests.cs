using System.Drawing;
using System.Reflection;
using System.Text.Json;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using NetSurfer.Core;
using static NetSurfer.Tests.UiHost;

namespace NetSurfer.Tests;

public class BugHost : UiHost { public BugHost() : base("NetSurfer Light") { } }

/// <summary>Things that were reported about version 4.3.0.</summary>
public class BugTests(BugHost ui) : IClassFixture<BugHost>
{
    static IEnumerable<Control> All(Control c) => c.Controls.Cast<Control>().SelectMany(x => All(x).Prepend(x));

    /// <summary>A drop through the engine, so the real mouse does not move.</summary>
    static async Task DropOn(CoreWebView2 core, string data)
    {
        foreach (var type in new[] { "dragEnter", "dragOver", "drop" })
        {
            await core.CallDevToolsProtocolMethodAsync("Input.dispatchDragEvent", $$"""{"type":"{{type}}","x":60,"y":60,"data":{{data}}}""");
            await Task.Delay(60);
        }
    }

    static string Link(string url) => $$"""{"items":[{"mimeType":"text/uri-list","data":"{{url}}"}],"dragOperationsMask":7}""";

    /// <summary>A second page reaches the shared worker of the first one, in the same tab and in another.</summary>
    [Fact]
    public Task SharedWorkersAnswerEveryPage() => ui.Run(async () =>
    {
        var w = await ui.Open(ui.Site + "together");
        await Until(() => w.ActiveTab!.Title.StartsWith("page "), "the first answer");
        for (int i = 0; i < 2; i++)
        {
            await Js(w.ActiveTab!.Core!, "document.title='old'");
            await Until(() => w.ActiveTab.Title == "old", "the old page");
            w.Navigate(ui.Site + "together?" + i);
            await Until(() => w.ActiveTab.Title.StartsWith("page "), "the answer after opening the site again");
        }
        var second = await ui.Open(ui.Site + "together");
        await Until(() => second.ActiveTab!.Title.StartsWith("page "), "the answer in another window");
    });

    [Fact]
    public Task DropsStayInTheMiniBrowser() => ui.Run(async () =>
    {
        var w = await ui.Open(ui.Site + "one");
        w.PressButton("MiniBrowser");
        await Until(() => w.Mini.View.CoreWebView2?.DocumentTitle == "Page One", "the MiniBrowser");
        var mini = w.Mini.View.CoreWebView2!;
        await DropOn(mini, Link(ui.Site + "two"));
        await Until(() => mini.DocumentTitle == "Page Two", "the dropped link");
        var file = Path.Combine(ui.Folder, "dropped.html");
        File.WriteAllText(file, "<title>Dropped</title>x");
        await DropOn(mini, $$"""{"items":[],"files":[{{JsonSerializer.Serialize(file)}}],"dragOperationsMask":1}""");
        await Until(() => mini.DocumentTitle == "Dropped", "the dropped file");
        Assert.Equal([ui.Site + "one"], w.Tabs.Select(t => t.Url));

        // A page that takes the drop itself gets it, and nothing opens.
        mini.Navigate(ui.Site + "one");
        await Until(() => mini.DocumentTitle == "Page One", "the page again");
        await Js(mini, "addEventListener('dragover',e=>e.preventDefault());addEventListener('drop',e=>{e.preventDefault();document.title='Took '+e.dataTransfer.getData('text/uri-list')});1");
        await DropOn(mini, Link(ui.Site + "two"));
        await Until(() => mini.DocumentTitle == "Took " + ui.Site + "two", "the page to take the drop");

        // A link that asks for a new window still opens in the main window, also right after a drop.
        await Js(mini, "document.body.innerHTML='<a id=n target=_blank href=/two>new</a>';1");
        await Click(mini, "#n");
        await Until(() => w.Tabs.Count == 2, "the new tab");
        await Loaded(w, "/two");
        Assert.EndsWith("/one", mini.Source);
        w.PressButton("MiniBrowser");
    });

    [Fact]
    public Task TheLockShowsTheSiteSettings() => ui.Run(async () =>
    {
        ui.App.Settings.ShowWebInfo = false; // the lock would close a panel that is open from another test
        var w = await ui.Open(ui.Site + "one");
        var origin = ui.Site.TrimEnd('/');
        var field = All(w).OfType<AddressField>().First();
        ClickField(field, 8);
        var info = w.Info.View;
        await Until(() => info.CoreWebView2?.Source.EndsWith("/info") == true, "the panel");
        async Task<string> Now(string name) => await Js(info.CoreWebView2!, $"[...document.querySelectorAll('.site tr')].find(r=>r.cells[0].innerText=={JsonSerializer.Serialize(name)})?.querySelector('b')?.innerText??''");
        async Task Shows(string name, string state)
        {
            for (int i = 0; i < 100 && await Now(name) != state; i++) await Task.Delay(50);
            Assert.True(state == await Now(name), $"{name} is not {state}: panel {info.CoreWebView2!.Source} {await Js(info.CoreWebView2, "document.visibilityState+innerWidth+document.body.innerText")}, saved {string.Join(",", await Saved())}, tabs {string.Join(",", w.Tabs.Select(t => t.Url))}, site {w.ActiveTab!.Site}");
        }
        await Shows("Camera", "Ask");
        await Task.Delay(500); // the panel loads once more when the page has finished
        async Task<List<string>> Saved() => (await w.ActiveTab!.Core!.Profile.GetNonDefaultPermissionSettingsAsync()).Select(p => $"{p.PermissionKind} {p.PermissionState} {p.PermissionOrigin.TrimEnd('/')}").ToList();
        string Choice(string what) => $"a[href*='{what}']";

        await Click(info.CoreWebView2!, Choice("Camera%7Cblock"));
        await Shows("Camera", "Block");
        Assert.Contains($"Camera Deny {origin}", await Saved());
        await Click(info.CoreWebView2!, Choice("Geolocation%7Callow"));
        await Shows("Location", "Allow");
        Assert.Equal("granted", await State(w.ActiveTab!.Core!, "geolocation"));
        await ui.Shot(w, "site-settings");

        await Js(info.CoreWebView2!, "document.querySelector(\"a[href^='nic:site.reset']\").scrollIntoView();1");
        await Click(info.CoreWebView2!, "a[href^='nic:site.reset']");
        await Shows("Camera", "Ask");
        await Shows("Location", "Ask");
        Assert.DoesNotContain(await Saved(), s => s.EndsWith(origin));

        // Every kind can be set, and no web page can do it.
        foreach (var name in SiteSettings.Names) { await w.ActiveTab.SetSiteAsync(name, false); }
        Assert.Equal(SiteSettings.Names.Length, (await Saved()).Count(s => s.Contains(" Deny ") && s.EndsWith(origin)));
        foreach (var name in SiteSettings.Names) await w.ActiveTab.SetSiteAsync(name, null);
        foreach (var c in new[] { "site.set", "site.reset", "site.clear" }) Assert.False(new Nic(c, "x").AllowedFor(NicSource.WebPage));

        // A command for another site than the one in the tab does nothing.
        w.RunNic(new Nic("site.set", "Camera|allow|https://example.com"), NicSource.InternalPage);
        await Task.Delay(300);
        Assert.Empty(await Saved());

        await Js(w.ActiveTab.Core!, "document.cookie='a=1';localStorage.b='2';1");
        await w.ActiveTab.ClearSiteAsync();
        w.ActiveTab.Reload(false);
        await Task.Delay(200);
        await Loaded(w, "/one");
        Assert.Equal("|", await Js(w.ActiveTab.Core!, "document.cookie+'|'+(localStorage.b??'')"));
        w.ShowInfo("bookmarks");
    });

    static async Task<string> State(CoreWebView2 core, string name)
    {
        await Js(core, $"navigator.permissions.query({{name:'{name}'}}).then(r=>window.st=r.state);1");
        await Task.Delay(200);
        return await Js(core, "window.st");
    }

    static void ClickField(Control field, int x) => typeof(Control).GetMethod("OnMouseClick", BindingFlags.Instance | BindingFlags.NonPublic)!
        .Invoke(field, [new MouseEventArgs(MouseButtons.Left, 1, x, field.Height / 2, 0)]);

    [Theory]
    [InlineData("el", "NetSurfer Dark")]
    [InlineData("el", "Grey NS marble")]
    public Task SiteSettingsFitThePanel(string lang, string theme) => ui.Run(async () =>
    {
        var (oldLang, oldTheme) = (ui.App.Settings.Language, ui.App.Settings.Theme);
        ui.App.Settings.Language = lang;
        ui.App.UseTheme(theme);
        ui.App.ApplySettings();
        try
        {
            var w = await ui.Open(ui.Site + "one");
            w.ShowInfo("info");
            await Until(() => w.Info.View.CoreWebView2?.DocumentTitle.Length > 0, "the panel");
            await Task.Delay(500);
            Assert.Equal("true", (await Js(w.Info.View.CoreWebView2!, "!!document.querySelector('.site') && document.documentElement.scrollWidth <= innerWidth")).ToLowerInvariant());
            await ui.Shot(w, "site-settings-" + theme.Split(' ')[^1]);
            w.ShowInfo("bookmarks");
        }
        finally { ui.App.Settings.Language = oldLang; ui.App.UseTheme(oldTheme); ui.App.ApplySettings(); }
    });

    [Fact]
    public Task TheStarSavesAndSaysSo() => ui.Run(async () =>
    {
        var w = await ui.Open(ui.Site + "one");
        var field = All(w).OfType<AddressField>().First();
        w.ShowInfo("bookmarks");
        await Until(() => w.Info.View.CoreWebView2?.DocumentTitle.Length > 0, "the panel");
        int before = ui.App.Bookmarks.Count;
        ClickField(field, field.Width - field.Height / 2);
        Assert.Equal(ui.Site + "one", ui.App.Bookmarks[^1].Url);
        Assert.Contains("Page One", w.StatusText);
        await Task.Delay(1000);
        Assert.Contains("Page One", w.StatusText); // it used to be replaced at once
        Assert.Contains("url=" + ui.Site + "one", File.ReadAllText(Path.Combine(ui.Folder, "bookmarks.csr")));
        Assert.Contains("Page One", await Js(w.Info.View.CoreWebView2!, "document.body.innerText"));
        await ui.Shot(w, "star-saved");
        // A second click offers a menu. It used to delete the bookmark without a word.
        ClickField(field, field.Width - field.Height / 2);
        Assert.Equal(before + 1, ui.App.Bookmarks.Count);
        await Until(() => w.Popup is { Visible: true }, $"the menu of the star ({ui.App.Bookmarks.Count(b => b.Url == w.ActiveTab!.Url)})", 3000);
        var menu = w.Popup!;
        await PictureOf(menu, "star-menu");
        menu.Items.Cast<ToolStripItem>().Last().PerformClick();
        menu.Close();
        await Until(() => ui.App.Bookmarks.Count == before, "the bookmark to go");
        await Until(() => w.StatusText == "NetSurfer Browser", "the message to go", 7000);
    });

    [Fact]
    public Task TheMenuButtonHasTheNsIcon() => ui.Run(async () =>
    {
        var old = ui.App.Settings.Theme;
        var w = await ui.Open(ui.Site + "one");
        try
        {
            foreach (var theme in Theme.BuiltIn.Where(t => t.Classic == null).Select(t => t.Name))
            {
                ui.App.UseTheme(theme);
                var bar = All(w).OfType<TabStrip>().First();
                Assert.Equal(w.LogicalToDeviceUnits(20), bar.MenuButton.Image!.Width);
                await PictureOf(bar, "menu-icon-" + theme);
            }
        }
        finally { ui.App.UseTheme(old); }
    });

    [Fact]
    public Task OnlineBookmarksOpenInThePanel() => ui.Run(async () =>
    {
        ui.App.Settings.ShowWebInfo = false;
        var w = await ui.Open(ui.Site + "one");
        var button = w.PanelBar.Items["online"]!;
        // The panel of the included extension, as from the extension itself.
        await ui.App.Extensions.Ready;
        var x = ui.App.Extensions.Items.Single(i => i.From == "netsurfer-bookmarks");
        button.PerformClick();
        Assert.Equal("ext:" + x.Id, w.Info.Page);
        await Until(() => w.Info.View.CoreWebView2?.Source.EndsWith("/sidepanel.html") == true, "the panel of the extension");
        await Task.Delay(2500);
        Assert.Equal("false", (await Js(w.Info.View.CoreWebView2, "document.getElementById('login').hidden")).ToLowerInvariant());
        Assert.True(((ToolStripButton)button).Checked);
        await ui.Shot(w, "online-bookmarks");
        button.PerformClick();
        Assert.False(w.Info.Visible);
        // Without the extension, the site.
        await ui.App.Extensions.EnableAsync(x, false);
        button = w.PanelBar.Items["online"]!;
        button.PerformClick();
        Assert.True(w.Info.Visible);
        Assert.Equal("web:" + MainForm.OnlineBookmarks, w.Info.Page);
        // Signed out, the site shows its own sign-in page.
        await Until(() => w.Info.View.CoreWebView2 is { DocumentTitle.Length: > 0 } c && c.Source.StartsWith("https://bookmarks.netsurferbrowser.com/"), "the site");
        Assert.True(((ToolStripButton)button).Checked);
        button.PerformClick();
        Assert.False(w.Info.Visible);
        await ui.App.Extensions.EnableAsync(x, true);
    });

    /// <summary>NetSurfer Mail is in the CyberStar menu as long as its program is on this computer.</summary>
    [Fact]
    public Task TheMailAppIsInTheMenu() => ui.Run(async () =>
    {
        var (key, was) = (@"Software\NetSurferTests-" + Guid.NewGuid().ToString("N"), MailApp.Key);
        MailApp.Key = key;
        try
        {
            var w = await ui.Open(ui.Site + "one");
            var menu = w.MainMenuStrip!.Items.OfType<ToolStripMenuItem>().Single(m => m.Text == "&CyberStar");
            ToolStripItem? Entry()
            {
                menu.ShowDropDown();
                var found = menu.DropDownItems.OfType<ToolStripMenuItem>().SingleOrDefault(i => i.Text == "NetSurfer &Mail");
                menu.HideDropDown();
                return found;
            }
            Assert.Null(Entry());

            // A program that leaves a file in its working folder when it starts.
            var folder = Directory.CreateDirectory(Path.Combine(ui.Folder, "mail app")).FullName;
            var program = Path.Combine(folder, "NetSurfer Mail.exe");
            var code = Path.Combine(ui.Folder, "mail.cs");
            File.WriteAllText(code, "class P { static void Main() { System.IO.File.WriteAllText(\"started\", \"\"); } }");
            using (var c = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Microsoft.NET\Framework64\v4.0.30319\csc.exe"),
                ["/nologo", "/target:winexe", "/out:" + program, code]) { CreateNoWindow = true })!) await c.WaitForExitAsync();
            using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(key);
            foreach (var bad in new[] { "", "NetSurfer Mail.exe", Path.Combine(folder, "gone.exe"), Path.Combine(ui.Folder, "mail app"), @"\\server\share\mail.exe" })
            {
                k.SetValue("ExePath", bad);
                Assert.Null(Entry());
            }
            k.SetValue("ExePath", 5);
            Assert.Null(Entry());
            k.SetValue("ExePath", program);
            Assert.NotNull(Entry());
            Assert.Equal(program, MailApp.Find());

            menu.ShowDropDown();
            await Task.Delay(300);
            await PictureOf(menu.DropDown, "mail-menu");
            menu.HideDropDown();
            Entry()!.PerformClick();
            await Until(() => File.Exists(Path.Combine(folder, "started")), "the mail app to start");

            for (int i = 0; File.Exists(program) && i < 40; i++) try { File.Delete(program); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await Task.Delay(100); }
            MailApp.Open(program); // gone since the menu opened: nothing happens
            Assert.Null(Entry());
        }
        finally
        {
            MailApp.Key = was;
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(key, false);
        }
    });
}
