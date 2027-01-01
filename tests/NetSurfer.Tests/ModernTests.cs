using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;
using NetSurfer.Core;
using static NetSurfer.Tests.UiHost;

namespace NetSurfer.Tests;

public sealed class ModernHost() : UiHost("NetSurfer Light");

[Trait("Kind", "Window")]
public class ModernTests(ModernHost ui) : IClassFixture<ModernHost>
{
    static nint Pack(Point p) => (p.Y << 16) | (p.X & 0xFFFF);
    static int HitTest(MainForm w, Point p, Control? on = null) => (int)SendMessage((on ?? w).Handle, 0x84, 0, Pack(w.PointToScreen(p)));
    [System.Runtime.InteropServices.DllImport("user32")] static extern nint SendMessage(nint h, int m, nint a, nint b);
    [System.Runtime.InteropServices.DllImport("user32")] static extern bool PostMessage(nint h, int m, nint a, nint b);

    static ToolStripItem Tab(MainForm w, string name) => w.PanelBar.Items[name]!;

    [Fact]
    public Task ModernWindow() => ui.Run(async () =>
    {
        ui.App.SetLinks([new("Wikipedia", "https://www.wikipedia.org/", ""), new("ERT", "https://www.ert.gr/", "")]);
        var w = await ui.Open("");
        await ui.App.Extensions.Ready;
        var core = w.ActiveTab!.Core!;
        await ui.Shot(w, "modern-start");
        Assert.Equal("True", await Js(core, "[...document.images].every(i=>i.complete&&i.naturalWidth>0)&&document.images.length>0"));
        // The tabs start at the very top of the window.
        var bar = w.Controls.OfType<TabStrip>().Single();
        Assert.InRange(w.PointToScreen(Point.Empty).Y - w.Top, 0, 1);
        Assert.Equal(0, bar.Top);
        Assert.Equal(["Back", "Forward", "Reload", "Home"], w.NavBar.Items.Cast<ToolStripItem>().Where(i => i.Available).Select(i => i.Name!));
        Assert.All(w.NavBar.Items.Cast<ToolStripItem>().Where(i => i.Available), i => Assert.Equal(ToolStripItemPlacement.Main, i.Placement));
        Assert.True(w.Field.Width > w.Width / 2, $"address field {w.Field.Width} of {w.Width}");
        w.Navigate(ui.Site + "one");
        await Loaded(w, "/one");
        Assert.Equal(ui.Site + "one", w.AddressBox.Text);
        w.NewTab();
        await Loaded(w);
        Assert.Equal(2, bar.TabItems.Count());
        Assert.Equal(w.Tabs, bar.TabItems.Select(t => t.Tab));
        await ui.Shot(w, "modern-tabs");
        // The free part of the tab bar moves the window, its edges change the size, and Windows knows the maximize button.
        int right = w.ClientSize.Width, middle = bar.Height / 2, free = bar.TabItems.Last().Bounds.Right + 150;
        Assert.Equal((2, 12, 9), (HitTest(w, new(free, middle)), HitTest(w, new(free, 1)), HitTest(w, new(right - 60, middle), bar)));
        Assert.Equal(1, HitTest(w, bar.TabItems.First().Bounds.Location + new Size(20, 10), bar));
        PostMessage(w.Handle, 0xA5, 2, Pack(w.PointToScreen(new(free, middle))));
        await Until(() => w.Popup is { Visible: true }, "the menu of the free part", 3000);
        w.Popup!.Close();
        // The panel is at the left, next to its bar.
        Tab(w, "bookmarks").PerformClick();
        Assert.True(w.Info.Visible);
        Assert.Equal(w.PanelBar.Right, w.Info.Left);
        await Until(() => w.Info.Page == "bookmarks", "the bookmarks");
        await ui.Shot(w, "modern-panel");
        Tab(w, "bookmarks").PerformClick();
        Assert.False(w.Info.Visible);
        w.WindowState = FormWindowState.Maximized;
        await Task.Delay(300);
        Assert.InRange(w.PointToScreen(Point.Empty).Y - Screen.FromControl(w).WorkingArea.Top, 0, 1);
        w.WindowState = FormWindowState.Normal;
        w.HandleKey(Keys.F11);
        Assert.False(bar.Visible);
        w.HandleKey(Keys.F11);
        Assert.True(bar.Visible);
        w.HandleKey(Keys.F10);
        Assert.Equal(7, w.Popup!.Items.Count);
        await PictureOf(w.Popup, "modern-menu");
        foreach (ToolStripMenuItem m in w.Popup.Items) { m.ShowDropDown(); await Task.Delay(20); if (m == w.Popup.Items[2]) await PictureOf(m.DropDown, "modern-menu-view"); m.HideDropDown(); }
        w.Popup.Close();
    });

    /// <summary>Needs a second screen, and says most when that one has another scale.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task StartsOnEveryScreen(bool maximized) => ui.Run(async () =>
    {
        var s = ui.App.Settings;
        try
        {
            foreach (var theme in new[] { "NetSurfer Light", "Grey NS marble" })
                foreach (var screen in Screen.AllScreens)
                {
                    ui.App.UseTheme(theme);
                    var a = screen.WorkingArea;
                    (s.Window, s.Maximized) = ([a.X + 300, a.Y + 25, 803, 927], maximized);
                    var w = await ui.Open("");
                    await Task.Delay(300);
                    Assert.Equal(screen.DeviceName, Screen.FromControl(w).DeviceName);
                    Assert.True(w.AddressBox is { IsHandleCreated: true, Visible: true } && w.Field.Width > 200);
                    await ui.Shot(w, $"screen-{theme[0]}-{screen.DeviceName[^1]}-{maximized}");
                    Func<Form>[] dialogs = [() => new OptionsForm(ui.App, ""), () => new ThemeForm(ui.App), () => new ExtensionsForm(ui.App, w), () => new BookmarkEditor(ui.App), () => new ToolbarForm(ui.App)];
                    foreach (var make in dialogs)
                    {
                        using var d = make();
                        d.StartPosition = FormStartPosition.Manual;
                        d.Location = a.Location + new Size(100, 60);
                        d.Show(w);
                        await Task.Delay(50);
                    }
                    w.ShowInfo("history");
                    // From one screen to the next and back.
                    if (!maximized)
                        foreach (var other in Screen.AllScreens.Append(screen)) { w.Location = other.WorkingArea.Location + new Size(200, 20); await Task.Delay(200); }
                    w.Close();
                }
        }
        finally { (s.Window, s.Maximized) = ([], false); ui.App.UseTheme("NetSurfer Light"); }
    });

    [Fact]
    public Task WebPanels() => ui.Run(async () =>
    {
        var w = await ui.Open(ui.Site + "one");
        w.AddWebPanel();
        await Until(() => w.Info.Page == "web:" + ui.Site + "one", "the web panel");
        Assert.Contains(ui.Site + "one", ui.App.Settings.WebPanels);
        Assert.NotNull(w.PanelBar.Items["web:" + ui.Site + "one"]);
        await ui.Shot(w, "modern-webpanel");
    });

    [Fact]
    public Task ThemesChangeTheOpenWindow() => ui.Run(async () =>
    {
        var w = await ui.Open("");
        await ui.App.Extensions.Ready;
        try
        {
            foreach (var t in Theme.BuiltIn)
            {
                ui.App.UseTheme(t.Name);
                await Task.Delay(100);
                await Loaded(w);
                Assert.Equal(t, ui.App.Skin.Theme);
                Assert.Equal(t.Classic != null, w.Controls.OfType<TabStrip>().Single().Top > 0);
                Assert.True(w.Tabs.Count == 1 && w.AddressBox.Visible);
                await ui.Shot(w, "theme-" + t.Name.Replace(' ', '-'));
            }
            ui.App.UseTheme("NetSurfer Light");
            foreach (var lang in new[] { "en", "el" })
            {
                ui.App.Settings.Language = lang;
                ui.App.ApplySettings();
                Func<Form>[] forms = [() => new ThemeForm(ui.App), () => new ExtensionsForm(ui.App, w), () => new OptionsForm(ui.App, ""), () => new ToolbarForm(ui.App), () => new BookmarkEditor(ui.App)];
                foreach (var make in forms)
                {
                    using var f = make();
                    f.StartPosition = FormStartPosition.CenterScreen;
                    f.Show();
                    if (f is ThemeForm themes && lang == "en")
                    {
                        themes.List.SelectedIndex = 3;
                        themes.Copy();
                        await ui.Shot(f, "modern-ThemeForm-own");
                        themes.Save();
                        Assert.Equal("My theme", ui.App.Skin.Theme.Name);
                        Assert.Equal(Theme.BuiltIn[2].Back, ui.App.Skin.Theme.Back);
                    }
                    await ui.Shot(f, $"modern-{f.GetType().Name}-{lang}");
                    f.Close();
                }
            }
        }
        finally { ui.App.Settings.Language = "en"; ui.App.Settings.OwnThemes = []; ui.App.UseTheme("NetSurfer Light"); }
    });

    // ---- Extensions ----

    static string MakeExtension(string background)
    {
        var d = Directory.CreateTempSubdirectory("nsext").FullName;
        void Put(string name, string text) => File.WriteAllText(Path.Combine(d, name), text);
        Put("manifest.json", """
            { "manifest_version": 3, "name": "Test Ext", "version": "1.0", "description": "For the tests.",
              "action": { "default_popup": "popup.html" }, "options_page": "options.html", "side_panel": { "default_path": "panel.html" },
              "background": { "service_worker": "bg.js" }, "permissions": ["tabs", "storage", "sidePanel"], "optional_host_permissions": ["https://*/*"],
              "commands": { "go": { "description": "Go", "suggested_key": { "default": "Alt+Shift+G" } } },
              "content_scripts": [ { "matches": ["http://localhost/*"], "js": ["content.js"] } ] }
            """);
        Put("bg.js", background);
        Put("content.js", "document.documentElement.dataset.ext = 'on';");
        Put("popup.html", "<!doctype html><title>P</title><style>body{margin:0;width:260px;height:130px;background:#cde}</style><p id=t></p><a id=a href=/options.html target=_blank>options</a><script src=popup.js></script>");
        Put("popup.js", "chrome.tabs.query({active:true,currentWindow:true}).then(t=>document.getElementById('t').textContent=t[0]?.url)");
        Put("options.html", "<!doctype html><title>My Options</title>");
        Put("panel.html", "<!doctype html><title>My Panel</title><h1>panel</h1>");
        return d;
    }

    const string Background = """
        chrome.commands.onCommand.addListener((c, tab) => { chrome.action.setBadgeText({ text: c }); chrome.sidePanel.open({ windowId: tab?.windowId }); });
        """;

    /// <summary>The package of CipherSeal is not in the public repository.</summary>
    static bool HasCipherSeal => Extensions.IsPacked("cipherseal.zip");

    static WebView2? PopupOf(MainForm w) => w.OwnedForms.OfType<ExtensionPopup>().FirstOrDefault()?.View;

    [Fact]
    public Task ExtensionsWork() => ui.Run(async () =>
    {
        ExtensionPopup.KeepOpen = true;
        var w = await ui.Open(ui.Site + "one");
        var x = ui.App.Extensions;
        await x.Ready;
        Assert.Equal("", x.Problem);
        string[] included = ["Litewarden: Password Manager for Vaultwarden", "NetSurfer Bookmarks", .. HasCipherSeal ? ["NetSurfer CipherSeal"] : Array.Empty<string>(), "uBlock Origin Lite"];
        Assert.Equal(included, x.Items.Select(i => i.Name).Order());
        var folder = MakeExtension(Background);
        string? question = null;
        x.Answer = q => { question = q; return false; };
        Assert.Null(await x.InstallFolderAsync(folder));
        Assert.Contains("Test Ext", question);
        Assert.Equal(included.Length, x.Items.Count);
        x.Answer = q => { question = q; return true; };
        Assert.Equal("Test Ext", await x.InstallFolderAsync(folder));
        var e = x.Items.Single(i => i.Name == "Test Ext");

        w.Navigate(ui.Site + "two");
        await Loaded(w, "/two");
        await Until(() => w.ActiveTab!.Title == "Page Two", "the page");
        Assert.Equal("on", await Js(w.ActiveTab!.Core!, "document.documentElement.dataset.ext"));

        // The popup sees the tab of the window, and takes its own size.
        w.ExtensionBar.Items[e.Id]!.PerformClick();
        await Until(() => PopupOf(w)?.CoreWebView2 is { Source: var s } && s.EndsWith("popup.html"), "the popup");
        var popup = w.OwnedForms.OfType<ExtensionPopup>().Single();
        await Until(() => popup.Left > -10000, "the popup to show");
        string seen = "";
        for (int i = 0; i < 50 && seen == ""; i++) { await Task.Delay(50); seen = await Js(PopupOf(w)!.CoreWebView2, "document.getElementById('t').textContent"); }
        Assert.Equal(ui.Site + "two", seen);
        double scale = popup.DeviceDpi / 96.0;
        Assert.InRange(popup.Width, 260 * scale, 264 * scale);
        Assert.InRange(popup.Height, 130 * scale, 180 * scale);
        await ui.Shot(popup, "ext-popup");
        // A link in the popup opens a tab in the window, and the popup goes away.
        _ = Click(PopupOf(w)!.CoreWebView2, "#a"); // the popup closes before the engine can answer
        await Until(() => w.Tabs.Count == 2 && w.ActiveTab!.Title == "My Options", "the options page");
        await Until(() => PopupOf(w) == null, "the popup to close");

        // The shortcut reaches the background script, which sets a badge and opens the side panel.
        Assert.True(w.HandleKey(Keys.Alt | Keys.Shift | Keys.G));
        await Until(() => e.Badge == "go", "the badge");
        await Until(() => w.Info.Visible && w.Info.Page == "ext:" + e.Id, "the side panel");
        await ui.Shot(w, "ext-panel");

        // Permissions for later: only the announced ones, and only when the user agrees.
        string Permission(string what, string site) => x.Reply("permission", "chrome-extension://" + e.Id, JsonSerializer.Serialize(new { what, permissions = Array.Empty<string>(), origins = new[] { site } }))!;
        Assert.Contains("false", Permission("contains", "https://example.com/*"));
        x.Answer = _ => false;
        Assert.Contains("false", Permission("request", "https://example.com/*"));
        x.Answer = _ => true;
        Assert.Contains("false", Permission("request", "http://example.com/*"));
        Assert.Contains("true", Permission("request", "https://example.com/*"));
        Assert.Contains("true", Permission("contains", "https://example.com/*"));
        Assert.Null(x.Reply("active", "https://example.com", "{}"));

        await x.EnableAsync(e, false);
        Assert.False(w.Info.Visible);
        Assert.Null(w.ExtensionBar.Items[e.Id]);
        w.NewTab();
        await Loaded(w);
        w.Navigate(ui.Site + "one");
        await Loaded(w, "/one");
        Assert.Equal("", await Js(w.ActiveTab!.Core!, "document.documentElement.dataset.ext ?? ''"));

        // Private windows have no extensions.
        await x.EnableAsync(e, true);
        var p = await ui.Open(ui.Site + "one", true);
        Assert.Null(p.ExtensionBar.Items[e.Id]);
        Assert.Equal("", await Js(p.ActiveTab!.Core!, "document.documentElement.dataset.ext ?? ''"));

        await x.RemoveAsync(e);
        var bookmarks = x.Items.Single(i => i.Name == "NetSurfer Bookmarks");
        await x.RemoveAsync(bookmarks);
        Assert.Equal(included.Length - 1, x.Items.Count);
        Assert.True(x.CanRestore);
        await x.RestoreIncludedAsync();
        Assert.Contains(x.Items, i => i.Id == bookmarks.Id);
        Assert.Equal("", x.Problem);
        ExtensionPopup.KeepOpen = false;
    });

    [Fact]
    public Task IncludedExtensionsOpen() => ui.Run(async () =>
    {
        ExtensionPopup.KeepOpen = true;
        var w = await ui.Open(ui.Site + "one");
        await ui.App.Extensions.Ready;
        if (HasCipherSeal) await CipherSealOpens(w);
        var bookmarks = ui.App.Extensions.Items.Single(i => i.Name == "NetSurfer Bookmarks");
        w.ExtensionBar.Items[bookmarks.Id]!.PerformClick();
        await Until(() => w.OwnedForms.OfType<ExtensionPopup>().FirstOrDefault() is { Left: > -10000 }, "the Bookmarks popup");
        await Task.Delay(1000);
        await ui.Shot(w.OwnedForms.OfType<ExtensionPopup>().Single(), "ext-bookmarks");
        ExtensionPopup.KeepOpen = false;
    });

    async Task CipherSealOpens(MainForm w)
    {
        var seal = ui.App.Extensions.Items.Single(i => i.Name == "NetSurfer CipherSeal");
        w.ExtensionBar.Items[seal.Id]!.PerformClick();
        await Until(() => w.Info.Page == "ext:" + seal.Id, "the CipherSeal panel");
        await Task.Delay(1500);
        await ui.Shot(w, "ext-cipherseal");
        // The library for OpenPGP is a file of its own, and it loads.
        var page = w.Info.View.CoreWebView2;
        Assert.Contains("YOUR KEYS", await Js(page, "document.getElementById('root').innerText"));
        await Js(page, "import('/assets/openpgp.min.mjs').then(async o=>{const k=await o.generateKey({userIDs:[{name:'t'}],format:'object'});const m=await o.encrypt({message:await o.createMessage({text:'γεια'}),encryptionKeys:k.publicKey});window.back=m.slice(0,27)+(await o.decrypt({message:await o.readMessage({armoredMessage:m}),decryptionKeys:k.privateKey})).data}).catch(e=>window.back=''+e),0");
        string back = "";
        for (int i = 0; i < 100 && back == ""; i++) { await Task.Delay(50); back = await Js(page, "window.back ?? ''"); }
        Assert.Equal("-----BEGIN PGP MESSAGE-----γεια", back);
    }

    [Fact]
    public Task LitewardenIsIncluded() => ui.Run(async () =>
    {
        ExtensionPopup.KeepOpen = true;
        var w = await ui.Open(ui.Site + "one");
        var x = ui.App.Extensions;
        await x.Ready;
        Assert.Equal("", x.Problem);
        var lite = x.Items.Single(i => i.From == "litewarden");
        // The id of the Chrome Web Store, so that the store can update it.
        Assert.Equal(("ieaiaclmomgdnlelnfnhonjajpofjomn", true), (lite.Id, lite.Enabled));
        Assert.True(w.HandleKey(Keys.Control | Keys.Shift | Keys.L));
        await Until(() => w.OwnedForms.OfType<ExtensionPopup>().FirstOrDefault() is { Left: > -10000 }, "the Litewarden popup");
        await Task.Delay(1500);
        var popup = w.OwnedForms.OfType<ExtensionPopup>().Single();
        await ui.Shot(popup, "ext-litewarden");
        Assert.Contains("server", await Js(popup.View!.CoreWebView2, "document.body.innerText"), StringComparison.OrdinalIgnoreCase);
        popup.Close();
        ExtensionPopup.KeepOpen = false;
        await x.RemoveAsync(lite);
        Assert.True(x.CanRestore);
        await x.RestoreIncludedAsync();
        Assert.Contains(x.Items, i => i.Id == lite.Id);
        Assert.Equal("", x.Problem);
    });

    [Fact]
    public Task ChromeThemesBecomeNetSurferThemes() => ui.Run(async () =>
    {
        var w = await ui.Open("");
        await ui.App.Extensions.Ready;
        var d = Directory.CreateTempSubdirectory("nstheme").FullName;
        File.WriteAllText(Path.Combine(d, "manifest.json"), """{ "manifest_version": 3, "name": "Sea", "version": "1", "theme": { "colors": { "frame": [10, 40, 70], "toolbar": [20, 70, 110], "tab_text": [255, 255, 255] }, "images": { "theme_ntp_background": "bg.png" } } }""");
        using (var b = new Bitmap(40, 40)) { using (var g = Graphics.FromImage(b)) g.Clear(Color.SteelBlue); b.Save(Path.Combine(d, "bg.png")); }
        try
        {
            Assert.Equal("Sea", await ui.App.Extensions.InstallFolderAsync(d));
            Assert.Equal(("Sea", "#0a2846"), (ui.App.Skin.Theme.Name, ui.App.Skin.Theme.Back));
            Assert.Equal(HasCipherSeal ? 4 : 3, ui.App.Extensions.Items.Count);
            await Task.Delay(300);
            await Loaded(w);
            await Js(w.ActiveTab!.Core!, "window.pic=new Image(),pic.src='/theme-picture',0");
            string width = "0";
            for (int i = 0; i < 50 && width == "0"; i++) { await Task.Delay(50); width = await Js(w.ActiveTab!.Core!, "pic.naturalWidth"); }
            Assert.Equal("40", width);
            await ui.Shot(w, "theme-chrome");
        }
        finally { ui.App.Settings.OwnThemes = []; ui.App.UseTheme("NetSurfer Light"); }
    });

    [Fact]
    public Task StorePagesGetAnAddButton() => ui.Run(async () =>
    {
        var w = await ui.Open(ui.Site + "two");
        await ui.App.Extensions.Ready;
        Assert.False(w.ExtensionBar.Items["add"]!.Available);
        // A page of our own stands in for the store.
        const string page = "https://chromewebstore.google.com/detail/dark-reader/eimadpbcbfnmbkopoojfekhnkhdbieeh";
        var core = w.ActiveTab!.Core!;
        core.AddWebResourceRequestedFilter("https://chromewebstore.google.com/*", Microsoft.Web.WebView2.Core.CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, e) =>
        {
            if (e.Request.Uri.StartsWith("https://chromewebstore")) e.Response = core.Environment.CreateWebResourceResponse(new MemoryStream("<title>Store</title>"u8.ToArray()), 200, "OK", "Content-Type: text/html");
        };
        w.Navigate(page);
        await Until(() => w.ActiveTab!.Title == "Store", "the store page");
        await Until(() => w.ExtensionBar.Items["add"] is { Available: true, Placement: ToolStripItemPlacement.Main }, "the Add to NetSurfer button");
        await ui.Shot(w, "store-page");
        w.Navigate(ui.Site + "one");
        await Loaded(w, "/one");
        await Until(() => !w.ExtensionBar.Items["add"]!.Available, "the button to go");
    });

    /// <summary>Uses the real Chrome Web Store and downloads uBlock Origin Lite, so it runs only when asked: NETSURFER_STORE=1.</summary>
    [Fact]
    public Task StoreExtensionBlocksAds() => ui.Run(async () =>
    {
        if (Environment.GetEnvironmentVariable("NETSURFER_STORE") != "1") return;
        ExtensionPopup.KeepOpen = true;
        const string id = "ddkjiahejlhfcafbddmgiahcphecmpfh", ad = "https://static.ads-twitter.com/uwt.js";
        var w = await ui.Open(ui.Site + "two");
        await ui.App.Extensions.Ready;
        await ui.App.Extensions.RemoveAsync(ui.App.Extensions.Items.Single(i => i.Id == id));
        string question = "";
        ui.App.Extensions.Answer = q => { question = q; return true; };

        async Task<string> Load()
        {
            w.Navigate(ui.Site + "one");
            await Loaded(w, "/one");
            await Js(w.ActiveTab!.Core!, $"(()=>{{const s=document.createElement('script');s.onload=()=>document.title='loaded';s.onerror=()=>document.title='blocked';s.src='{ad}';document.head.append(s)}})()");
            await Until(() => w.ActiveTab!.Title is "loaded" or "blocked", "the ad script");
            return w.ActiveTab!.Title;
        }
        Assert.Equal("loaded", await Load());
        Assert.Contains("uBlock", await ui.App.Extensions.InstallFromStoreAsync(id));
        Console.WriteLine(question);
        await Task.Delay(3000);
        Assert.Equal("blocked", await Load());
        w.ExtensionBar.Items[id]!.PerformClick();
        await Until(() => w.OwnedForms.OfType<ExtensionPopup>().FirstOrDefault() is { Left: > -10000 }, "the uBlock popup");
        await Task.Delay(1500);
        await ui.Shot(w.OwnedForms.OfType<ExtensionPopup>().Single(), "store-popup");
        await ui.Shot(w, "store-window");
        Assert.Equal([], await ui.App.Extensions.UpdateAsync());
        var x = ui.App.Extensions.Items.Single(i => i.Id == id);
        w.OpenPage(x.Page(x.Options));
        await Until(() => w.ActiveTab!.Url.StartsWith("chrome-extension:") && !w.ActiveTab.Busy, "the options");
        await Task.Delay(1500);
        await ui.Shot(w, "store-options");
        await ui.App.Extensions.RemoveAsync(x);
        ExtensionPopup.KeepOpen = false;
    });
}
