using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using NetSurfer.Core;
using static NetSurfer.Tests.UiHost;

namespace NetSurfer.Tests;


[Trait("Kind", "Window")]
public class ErrorPageTests(UiHost ui) : IClassFixture<UiHost>
{
    /// <summary>A secure site whose certificate nobody trusts.</summary>
    static TcpListener BadCertificateSite()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var made = request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(1));
        var cert = X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null);
        var site = new TcpListener(IPAddress.Loopback, 0);
        site.Start();
        _ = Task.Run(async () =>
        {
            while (true)
            {
                TcpClient c;
                try { c = await site.AcceptTcpClientAsync(); } catch (Exception) { return; }
                _ = Task.Run(async () =>
                {
                    try
                    {
                        using var s = new SslStream(c.GetStream());
                        await s.AuthenticateAsServerAsync(cert);
                        _ = await s.ReadAsync(new byte[4096]);
                        await s.WriteAsync("HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nContent-Length: 27\r\nConnection: close\r\n\r\n<title>Unsafe</title>hello!"u8.ToArray());
                    }
                    catch (Exception) { }
                    finally { c.Dispose(); }
                });
            }
        });
        return site;
    }

    static Task<string> Text(MainForm w) => Js(w.ActiveTab!.Core!, "document.body.innerText + ' ' + getComputedStyle(document.body).visibility + [...document.images].filter(i => i.naturalWidth === 650).length + ' logo'");

    async Task<string> Fail(MainForm w, string url, string title)
    {
        w.Navigate(url);
        await Until(() => w.ActiveTab is { Busy: false } t && t.Title == title, $"'{title}' for {url} (is '{w.ActiveTab!.Title}')");
        var text = await Text(w);
        Assert.DoesNotContain("Microsoft", text);
        Assert.Contains("NetSurfer Browser", text);
        for (int i = 0; i < 20 && !text.EndsWith("visible1 logo"); i++) { await Task.Delay(50); text = await Text(w); }
        Assert.EndsWith("visible1 logo", text);
        return text;
    }

    [Theory]
    [InlineData("en", "NetSurfer Light")]
    [InlineData("en", "NetSurfer Dark")]
    [InlineData("el", "Grey NS marble")]
    public Task OwnErrorPages(string lang, string theme) => ui.Run(async () =>
    {
        var s = ui.App.Settings;
        var old = s.Language;
        try
        {
            s.Language = lang;
            ui.App.UseTheme(theme);
            ui.App.ApplySettings();
            string T(string key) => ui.App.Lang[$"x.err.{key}.t"];
            var w = await ui.Open(ui.Site + "one");

            Assert.Contains("netsurfer:dns", await Fail(w, "netsurfer:dns", T("internal")));
            await ui.Shot(w, $"error-internal-{lang}-{theme[^4..]}");
            Assert.Contains("HTTP 404", await Fail(w, ui.Site + "nothing", T("notFound")));
            await ui.Shot(w, $"error-404-{lang}-{theme[^4..]}");
            await Fail(w, "https://nosuch.invalid/", T("site"));
            await Fail(w, "file:///C:/nosuch-netsurfer.htm", T("file"));
            await Fail(w, $"http://127.0.0.1:{FreePort()}/", T("connect"));
            Assert.DoesNotContain(ui.App.History.Newest, e => e.Url.Contains("nothing"));
        }
        finally { s.Language = old; ui.App.UseTheme("Grey NS marble"); ui.App.ApplySettings(); }
    });

    [Fact]
    public Task TryAgainAndBackWork() => ui.Run(async () =>
    {
        var notFound = ui.App.Lang["x.err.notFound.t"];
        var w = await ui.Open(ui.Site + "one");
        await Fail(w, ui.Site + "nothing", notFound);
        lock (ui.Requests) ui.Requests.Clear();
        await Click(w.ActiveTab!.Core!, ".again");
        await Until(() => { lock (ui.Requests) return ui.Requests.Contains("/nothing"); }, "a second try");
        await Until(() => w.ActiveTab is { Busy: false } t && t.Title == notFound, "the error page again");
        w.ActiveTab.Core!.GoBack();
        await Loaded(w, "/one");
        Assert.Equal("Page One", w.ActiveTab.Title);

        // The same with scripts turned off.
        try
        {
            ui.App.Settings.RunScripts = false;
            ui.App.ApplySettings();
            await Fail(w, ui.Site + "nothing2", notFound);
            await Fail(w, "netsurfer:dns", ui.App.Lang["x.err.internal.t"]);
        }
        finally { ui.App.Settings.RunScripts = true; ui.App.ApplySettings(); }

        // A download from an error page leaves it as it is.
        await Fail(w, ui.Site + "nothing", notFound);
        w.Navigate(ui.Site + "file");
        await Task.Delay(1000);
        Assert.Equal(notFound, w.ActiveTab.Title);
    });

    /// <summary>https gives up at once and http lets one wait. The engine's own page must not appear meanwhile.</summary>
    [Theory]
    [InlineData("stop")]
    [InlineData("fail")]
    [InlineData("answer")]
    public Task NoEnginePageWhileHttpIsTried(string then) => ui.Run(async () =>
    {
        var site = new TcpListener(IPAddress.Loopback, 0);
        site.Start();
        static void Reset(TcpClient c) { try { c.Client.LingerState = new LingerOption(true, 0); c.Dispose(); } catch (Exception) { } }
        var held = new List<TcpClient>();
        bool waiting = false;
        TcpClient? http = null;
        _ = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    var c = await site.AcceptTcpClientAsync();
                    lock (held) held.Add(c);
                    _ = Task.Run(async () =>
                    {
                        var first = new byte[1];
                        // 0x16 begins a TLS connection. Anything else is http, which is kept waiting.
                        try { if (await c.GetStream().ReadAsync(first) == 0 || first[0] == 0x16) Reset(c); else (http, waiting) = (c, true); }
                        catch (Exception) { }
                    });
                }
            }
            catch (Exception) { }
        });
        try
        {
            var w = await ui.Open(ui.Site + "one");
            var tab = w.ActiveTab!;
            // The engine answers no questions about a page while the next one is on its way, so the page itself reports what it shows.
            var seen = new List<string>();
            tab.Core!.WebMessageReceived += (_, e) => seen.Add(e.TryGetWebMessageAsString());
            await tab.Core.AddScriptToExecuteOnDocumentCreatedAsync("setInterval(() => chrome.webview.postMessage(getComputedStyle(document.documentElement).visibility + ' ' + document.body?.innerText), 100)");
            tab.Navigate(new Address(AddressKind.Navigate, $"https://127.0.0.1:{((IPEndPoint)site.LocalEndpoint).Port}/", true));
            await Until(() => waiting, "the try over http");
            // Longer than the 2 seconds after which the engine's page used to appear.
            await Task.Delay(3200);
            Assert.True(seen.Count > 15, $"{seen.Count} reports");
            Assert.StartsWith("visible ", seen[^1]);
            Assert.Contains(ui.App.Lang["x.err.wait.t"], seen[^1]);
            Assert.True(tab.Busy);
            await ui.Shot(w, "error-waiting");
            if (then == "answer")
            {
                await http!.GetStream().WriteAsync("HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nContent-Length: 26\r\nConnection: close\r\n\r\n<title>Plain</title>hello!"u8.ToArray());
                await Until(() => tab is { Busy: false, Title: "Plain" }, "the page over http");
                Assert.DoesNotContain(seen, s => s.StartsWith("visible") && s.Contains("Microsoft"));
                return;
            }
            if (then == "stop") tab.Stop();
            else
            {
                site.Stop(); // first, so that the engine's own second try finds nothing
                lock (held) held.ForEach(Reset);
            }
            try { await Until(() => tab is { Busy: false } && tab.Title == ui.App.Lang["x.err.connect.t"], "the error page"); }
            catch (TimeoutException) { Assert.Fail($"busy {tab.Busy}, title {tab.Title}, url {tab.Url}, held {held.Count}, shows {seen[^1]}"); }
            Assert.DoesNotContain("Microsoft", await Text(w));
            Assert.DoesNotContain(seen, s => s.StartsWith("visible") && s.Contains("Microsoft"));
        }
        finally { site.Stop(); lock (held) foreach (var c in held) c.Dispose(); }
    });

    /// <summary>The engine's own page must not be drawn even for one frame, and the timing differs each time.</summary>
    [Fact]
    public Task TheEnginePageNeverFlashes() => ui.Run(async () =>
    {
        var w = await ui.Open(ui.Site + "one");
        var core = w.ActiveTab!.Core!;
        var seen = new List<string>();
        core.WebMessageReceived += (_, e) => seen.Add(e.TryGetWebMessageAsString());
        await core.AddScriptToExecuteOnDocumentCreatedAsync("""
            if (location.protocol === 'chrome-error:') {
                const start = document.readyState + ' root ' + !!document.documentElement;
                const look = () => {
                    const text = document.body?.innerText ?? '';
                    if (text.includes('Microsoft') && getComputedStyle(document.body).visibility === 'visible')
                        chrome.webview.postMessage('drawn; at the start: ' + start + '; now ' + document.readyState + ', content ' + !!document.getElementById('content') + ', id ' + document.body.id);
                    requestAnimationFrame(look);
                };
                requestAnimationFrame(look);
            }
            """);
        for (int i = 0; i < 25; i++)
        {
            await Fail(w, $"http://127.0.0.1:{FreePort()}/", ui.App.Lang["x.err.connect.t"]);
            w.Navigate(ui.Site + "one");
            await Loaded(w, "/one");
        }
        Assert.True(seen.Count == 0, $"{seen.Count}: " + string.Join("\n", seen.Distinct()));
    });

    /// <summary>The engine's warning stays, with its way to go on.</summary>
    [Fact]
    public Task BadCertificatesStillWarn() => ui.Run(async () =>
    {
        var site = BadCertificateSite();
        try
        {
            var url = $"https://localhost:{((IPEndPoint)site.LocalEndpoint).Port}/";
            var w = await ui.Open(ui.Site + "one");
            w.Navigate(url);
            await Until(() => w.ActiveTab is { Busy: false } t && t.Url == url, "the warning");
            var core = w.ActiveTab!.Core!;
            var text = await Js(core, "document.body.innerText");
            Assert.Equal("ssl", await Js(core, "document.body.className"));
            Assert.DoesNotContain("Microsoft", text);
            await ui.Shot(w, "error-certificate");
            Assert.Equal("visible", await Js(core, "getComputedStyle(document.body).visibility"));
            await Click(core, "#details-button");
            await Task.Delay(300);
            await Click(core, "#proceed-link");
            await Until(() => w.ActiveTab.Title == "Unsafe", "the page behind the warning");
            await Fail(w, ui.Site + "nothing", ui.App.Lang["x.err.notFound.t"]);
        }
        finally { site.Stop(); }
    });

    /// <summary>Microsoft's own harmless page for trying the warning about dangerous sites. Needs the Internet.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task DangerousSitesStillWarn(bool scripts) => ui.Run(async () =>
    {
        try
        {
            ui.App.Settings.RunScripts = scripts;
            ui.App.ApplySettings();
            var w = await ui.Open(ui.Site + "one");
            w.Navigate("https://nav.smartscreen.msft.net/phishingdemo.html");
            await Until(() => w.ActiveTab is { Busy: false } t && t.Title.Length > 0 && t.Url.EndsWith("phishingdemo.html"), "the warning", 20000);
            await Task.Delay(300);
            Assert.Equal("visible background", await Js(w.ActiveTab!.Core!, "getComputedStyle(document.body).visibility + ' ' + document.body.id"));
            Assert.Equal("true", await Js(w.ActiveTab.Core!, "String(!!document.getElementById('closePageButton'))"));
        }
        finally { ui.App.Settings.RunScripts = true; ui.App.ApplySettings(); }
    });

    [Theory]
    [InlineData("NetSurfer Light")]
    [InlineData("NetSurfer Dark")]
    [InlineData("Grey NS marble")]
    public Task StartPageHasTheNewLogo(string theme) => ui.Run(async () =>
    {
        try
        {
            ui.App.UseTheme(theme);
            var w = await ui.Open("netsurfer:start");
            await Task.Delay(300);
            Assert.Equal(theme == "Grey NS marble" ? "650 230" : "650 150", await Js(w.ActiveTab!.Core!, "(i => i.naturalWidth + ' ' + i.width)(document.querySelector('main img[src*=netsurfer]'))"));
            await ui.Shot(w, $"start-{theme[^4..]}");
            w.Navigate("netsurfer:about");
            await Loaded(w, "/about");
            Assert.Equal("NetSurfer Browser " + typeof(MainForm).Assembly.GetName().Version!.ToString(3), await Js(w.ActiveTab.Core!, "document.querySelector('h1').innerText"));
            await Task.Delay(300);
            Assert.Equal("650 170", await Js(w.ActiveTab.Core!, "(i => i.naturalWidth + ' ' + i.width)(document.querySelector('main img'))"));
            await ui.Shot(w, $"about-{theme[^4..]}");
            static IEnumerable<Control> All(Control c) => c.Controls.Cast<Control>().SelectMany(x => All(x).Prepend(x));
            if (All(w).OfType<LogoBox>().FirstOrDefault(b => b.Visible) is { } box)
            {
                box.Busy = true;
                await Task.Delay(1000);
                await ui.Shot(w, $"busy-{theme[^4..]}");
            }
        }
        finally { ui.App.UseTheme("Grey NS marble"); }
    });

    /// <summary>However they are opened, the developer tools have no "Welcome to Microsoft Edge DevTools" tab.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task DevToolsHaveNoWelcome(bool isPrivate) => ui.Run(async () =>
    {
        var w = await ui.Open(ui.Site + "one", isPrivate);
        var core = w.ActiveTab!.Core!;
        core.OpenDevToolsWindow();
        string tabs = "";
        await Task.Delay(1000);
        for (int i = 0; i < 40 && !(tabs.Contains("tab-elements") && !tabs.Contains("tab-welcome")); i++) { await Task.Delay(300); tabs = await ToolTabs(core); }
        await Task.Delay(2500);
        tabs = await ToolTabs(core);
        Assert.Contains("tab-elements", tabs);
        Assert.DoesNotContain("tab-welcome", tabs);
        Assert.DoesNotContain("Microsoft Edge", tabs);
    });

    /// <summary>The ids of the tabs in the developer tools, and all text in them.</summary>
    static async Task<string> ToolTabs(CoreWebView2 core)
    {
        using var all = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Target.getTargets", "{}"));
        var tools = all.RootElement.GetProperty("targetInfos").EnumerateArray().FirstOrDefault(t => t.GetProperty("url").GetString()!.StartsWith("devtools:"));
        if (tools.ValueKind == JsonValueKind.Undefined) return "";
        using var a = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Target.attachToTarget", JsonSerializer.Serialize(new { flatten = true, targetId = tools.GetProperty("targetId").GetString() })));
        return await core.CallDevToolsProtocolMethodForSessionAsync(a.RootElement.GetProperty("sessionId").GetString()!, "Runtime.evaluate", JsonSerializer.Serialize(new
        {
            expression = "(()=>{let o='';const f=r=>{for(const n of r.querySelectorAll('*')){if(/^tab-/.test(n.id))o+=n.id+' ';for(const c of n.childNodes)if(c.nodeType===3&&!/STYLE|SCRIPT/.test(n.tagName))o+=c.data+' ';if(n.shadowRoot)f(n.shadowRoot)}};f(document);return o})()",
        }));
    }
}
