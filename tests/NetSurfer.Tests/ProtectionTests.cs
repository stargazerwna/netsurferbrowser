using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using NetSurfer.Core;
using static NetSurfer.Tests.UiHost;

namespace NetSurfer.Tests;

/// <summary>A small web server for many names, with and without https. The engine is told to find them here, so nothing goes to the internet.</summary>
public class ProtectionHost : UiHost
{
    static readonly TcpListener Plain = Listen(), Tls = Listen(), Bad = Listen(), Silent = Listen();
    static readonly X509Certificate2 Certificate = MakeCertificate(), Wrong = MakeCertificate();
    public static readonly List<string> Seen = [];

    static ProtectionHost()
    {
        int plain = Port(Plain), tls = Port(Tls), silent = Port(Silent);
        string[] secure = ["secure.test", "other.test", "loop.test", "www.site.test", "ad.doubleclick.net", "l.facebook.com", "back.test", "router.test", "c1.popads.net", "mail.google.com", "a.googleusercontent.com"];
        var rules = string.Join(",", secure.Select(h => $"MAP {h}:443 127.0.0.1:{tls}")
            .Append($"MAP slow.test:443 127.0.0.1:{silent}").Append($"MAP bad.test:443 127.0.0.1:{Port(Bad)}").Append($"MAP *.test:80 127.0.0.1:{plain}").Append($"MAP *.test 127.0.0.1:{plain}"));
        var key = Convert.ToBase64String(SHA256.HashData(Certificate.PublicKey.ExportSubjectPublicKeyInfo()));
        Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", $"--host-resolver-rules=\"{rules}\" --ignore-certificate-errors-spki-list={key}");
        _ = ServeAsync(Plain, null);
        _ = ServeAsync(Tls, Certificate);
        _ = ServeAsync(Bad, Wrong);
        Guard.Patience = TimeSpan.FromSeconds(2);
    }

    public ProtectionHost() : base("NetSurfer Light") { }

    static TcpListener Listen() { var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); return l; }
    static int Port(TcpListener l) => ((IPEndPoint)l.LocalEndpoint).Port;

    static X509Certificate2 MakeCertificate()
    {
        using var rsa = RSA.Create(2048);
        var r = new CertificateRequest("CN=test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("test");
        r.CertificateExtensions.Add(names.Build());
        using var c = r.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(30));
        return X509CertificateLoader.LoadPkcs12(c.Export(X509ContentType.Pkcs12), null);
    }

    static async Task ServeAsync(TcpListener l, X509Certificate2? certificate)
    {
        while (true) _ = OneAsync(await l.AcceptTcpClientAsync().ConfigureAwait(false), certificate);
    }

    static async Task OneAsync(TcpClient c, X509Certificate2? certificate)
    {
        bool tls = certificate != null;
        try
        {
            using var _ = c;
            Stream s = c.GetStream();
            if (tls) { var t = new SslStream(s); await t.AuthenticateAsServerAsync(certificate!).ConfigureAwait(false); s = t; }
            var head = new StringBuilder();
            var b = new byte[1];
            while (!head.ToString().EndsWith("\r\n\r\n")) { if (await s.ReadAsync(b).ConfigureAwait(false) == 0) return; head.Append((char)b[0]); if (!tls && head[0] < 32) return; }
            var lines = head.ToString().Split("\r\n");
            string Header(string n) => lines.FirstOrDefault(x => x.StartsWith(n + ":", StringComparison.OrdinalIgnoreCase))?[(n.Length + 1)..].Trim() ?? "";
            var (path, host) = (lines[0].Split(' ')[1], Header("Host"));
            var scheme = tls ? "https" : "http";
            lock (Seen) Seen.Add($"{lines[0].Split(' ')[0]} {scheme}://{host}{path} gpc={Header("Sec-GPC")} cookie={Header("Cookie")}");
            string extra = "", status = "200 OK", body = $"<!doctype html><title>{scheme} {host}</title><p>{host}</p>";
            if (host == "loop.test" && tls) (status, extra) = ("302 Found", "Location: http://loop.test/\r\n");
            if (host == "back.test" && tls) body = "<!doctype html><title>back</title><script>location.href='http://back.test/'</script>";
            if (path.StartsWith("/top")) body += $"<script>got={{}};onmessage=e=>Object.assign(got,e.data)</script><iframe src='https://{(path.EndsWith("?own") ? "a.googleusercontent.com" : "other.test")}/frame'></iframe><script src='https://ad.doubleclick.net/ad.js'></script><script>got.gpc=navigator.globalPrivacyControl</script>";
            if (path.StartsWith("/frame")) body = "<script>document.cookie='js=1;SameSite=None;Secure';parent.postMessage({js:document.cookie,sent:'" + Header("Cookie") + "',done:1},'*')</script>";
            if (path.StartsWith("/frame") || path.StartsWith("/visit")) extra += "Set-Cookie: seen=1; SameSite=None; Secure; Path=/\r\n";
            if (path.StartsWith("/ad.js")) body = "got.ad=1";
            if (path.StartsWith("/links")) body = "<title>links</title><a id=f href='https://other.test/a?x=1&fbclid=abc&utm_source=q#h'>f</a> <a id=r href='https://l.facebook.com/l.php?u=https%3A%2F%2Fother.test%2Fb%3Fgclid%3D1&h=x'>r</a> <a id=n target=_blank href='http://secure.test/new'>n</a><form id=p method=post action='http://plain.test/post'><input name=a value=1></form>";
            var bytes = Encoding.UTF8.GetBytes(body);
            await s.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: {(path.EndsWith(".js") ? "text/javascript" : "text/html")}\r\nCache-Control: no-store\r\nConnection: close\r\n{extra}Content-Length: {bytes.Length}\r\n\r\n")).ConfigureAwait(false);
            await s.WriteAsync(bytes).ConfigureAwait(false);
            await s.FlushAsync().ConfigureAwait(false);
        }
        catch (Exception) { }
    }
}

/// <summary>The protections that are on from the start.</summary>
public class ProtectionTests(ProtectionHost ui) : IClassFixture<ProtectionHost>
{
    static async Task At(MainForm w, string url) { try { await Until(() => w.ActiveTab is { Busy: false } t && t.Url == url, url); } catch (TimeoutException) { Assert.Equal(url, w.ActiveTab!.Url + (w.ActiveTab.Busy ? " busy" : "")); } }
    static bool Saw(string start) { lock (ProtectionHost.Seen) return ProtectionHost.Seen.Any(s => s.StartsWith(start)); }
    static void Forget() { lock (ProtectionHost.Seen) ProtectionHost.Seen.Clear(); }
    static async Task<JsonElement> Got(MainForm w)
    {
        string json = "";
        for (int i = 0; i < 100 && !json.Contains("done"); i++) { await Task.Delay(50); json = await Js(w.ActiveTab!.Core!, "JSON.stringify(window.got||{})"); }
        return JsonDocument.Parse(json).RootElement;
    }

    /// <summary>uBlock Origin Lite is included, and the shield turns it off for a site too.</summary>
    [Fact]
    public Task AdsAreBlocked() => ui.Run(async () =>
    {
        var s = ui.App.Settings;
        s.StrictTracking = false; // so that nothing else blocks
        ui.App.ApplySettings();
        try
        {
            var w = await ui.Open("https://secure.test/ads");
            await ui.App.Extensions.Ready;
            Assert.Equal("", ui.App.Extensions.Problem);
            var ublock = ui.App.Extensions.Items.Single(i => i.From == "ublock-origin-lite");
            Assert.Equal(("ddkjiahejlhfcafbddmgiahcphecmpfh", true), (ublock.Id, ublock.Enabled));
            async Task<string> Ad()
            {
                w.Navigate("https://secure.test/ads?" + Guid.NewGuid());
                await Task.Delay(700);
                await Js(w.ActiveTab!.Core!, "(()=>{window.got={};window.ad='wait';const s=document.createElement('script');s.onload=()=>ad='loaded';s.onerror=()=>ad='blocked';s.src='https://c1.popads.net/ad.js';document.head.append(s)})()");
                await Task.Delay(300);
                return await Js(w.ActiveTab.Core!, "window.ad");
            }
            async Task Becomes(string what) { string now = ""; for (int i = 0; i < 12 && now != what; i++) now = await Ad(); Assert.Equal(what, now); }
            await Becomes("blocked");
            await ui.App.ProtectAsync("https://secure.test/ads", false, false);
            await Becomes("loaded");
            await ui.App.ProtectAsync("https://secure.test/ads", false, true);
            await Becomes("blocked");
        }
        finally { s.StrictTracking = true; ui.App.ApplySettings(); }
    });

    /// <summary>Google Drive needs the cookies of googleusercontent.com on google.com. Other sites still don't get them.</summary>
    [Fact]
    public Task SitesOfOneCompanyShareCookies() => ui.Run(async () =>
    {
        var w = await ui.Open("https://a.googleusercontent.com/visit");
        foreach (var (top, sent) in new[] { ("https://mail.google.com/top?own", "seen=1"), ("https://secure.test/top?own", "") })
        {
            w.Navigate(top);
            await At(w, top);
            Assert.Equal(sent, (await Got(w)).GetProperty("sent").GetString()!.Split("; ").FirstOrDefault(c => c == "seen=1") ?? "");
        }
    });

    /// <summary>Two addresses right after each other. Neither may be asked for over http, not even behind the scenes.</summary>
    [Fact]
    public Task QuickAddressesStaySecure() => ui.Run(async () =>
    {
        var w = await ui.Open("https://other.test/visit");
        NsApp.Lookup = (_, _) => Task.FromException<IPAddress[]>(new SocketException());
        Forget();
        for (int i = 0; i < 24; i++)
        {
            w.Navigate($"http://secure.test/quick{i}");
            if (i % 4 > 0) await Task.Delay(i % 4 * 4);
            if (i % 2 == 0) w.Navigate($"http://www.site.test/then{i}");
            else await Js(w.ActiveTab!.Core!, $"location.href='http://www.site.test/then{i}'");
            // The engine sometimes drops both when they are only milliseconds apart. Then the page before stays.
            await Task.Delay(100);
            await Until(() => !w.ActiveTab!.Busy, $"page {i}");
            Assert.StartsWith("https://", w.ActiveTab!.Url);
        }
        int asked = 0;
        // Three in a row, the last one without https: only the question may open.
        for (int i = 0; i < 20; i++)
        {
            string last = $"http://quick{i}.test/";
            w.Navigate($"http://first{i}.test/");
            if (i % 3 == 1) await Task.Delay(i % 7);
            w.Navigate($"http://second{i}.test/");
            if (i % 3 == 2) await Task.Delay(i % 7);
            w.Navigate(last);
            await Task.Delay(150);
            await Until(() => !w.ActiveTab!.Busy, "an answer about " + last);
            Assert.StartsWith("https://", w.ActiveTab!.Core!.Source); // the question is a page of NetSurfer
            asked += w.ActiveTab.Core.Source == AddressResolver.InsecurePage(last) ? 1 : 0;
        }
        Assert.True(asked > 10, $"only {asked} questions");
        NsApp.Lookup = Dns.GetHostAddressesAsync;
        await Task.Delay(300);
        lock (ProtectionHost.Seen) Assert.Equal([], ProtectionHost.Seen.Where(s => s.Contains(" http://")));
    });

    [Fact]
    public Task HttpsComesFirst() => ui.Run(async () =>
    {
        var w = await ui.Open("http://secure.test/one");
        await At(w, "https://secure.test/one");
        Assert.False(Saw("GET http://secure.test"));

        // No https: NetSurfer asks, and the site is not opened yet. The Location box shows the address that it asks about.
        foreach (var typed in new[] { "http://plain.test/two", "plain.test/two" })
        {
            w.Navigate(typed);
            await At(w, AddressResolver.InsecurePage("http://plain.test/two"));
            Assert.Equal("http://plain.test/two", w.AddressBox.Text);
            Assert.False(Saw("GET http://plain.test"));
        }
        await ui.Shot(w, "ask-http");
        await Click(w.ActiveTab!.Core!, "a[href^='nic:http.allow']");
        await At(w, "http://plain.test/two");
        Assert.Equal(["plain.test"], ui.App.Settings.HttpSites);
        // Once allowed, it is not asked again. A private window does not know about it.
        w.Navigate("plain.test/three");
        await At(w, "http://plain.test/three");
        var p = ui.App.NewWindow(true, "http://plain.test/four");
        await At(p, AddressResolver.InsecurePage("http://plain.test/four"));
        ui.App.Settings.HttpSites.Clear();

        // The name of a device in the local network opens without a question.
        var lookup = NsApp.Lookup;
        NsApp.Lookup = (h, c) => h == "fritz.test" ? Task.FromResult(new[] { IPAddress.Parse("192.168.178.1") }) : lookup(h, c);
        w.Navigate("http://fritz.test/");
        await At(w, "http://fritz.test/");
        NsApp.Lookup = (h, c) => h == "router.test" ? Task.FromResult(new[] { IPAddress.Parse("fd00::1") }) : lookup(h, c);
        w.Navigate("http://router.test:80/x");
        await At(w, "http://router.test/x");
        NsApp.Lookup = lookup;

        // A certificate that is not valid is no reason to open it silently.
        foreach (var typed in new[] { "http://bad.test/", "bad.test/" })
        {
            w.Navigate(typed);
            await At(w, AddressResolver.InsecurePage("http://bad.test/", true));
        }
        await ui.Shot(w, "ask-certificate");
        Assert.False(Saw("GET http://bad.test"));
        w.Navigate("http://plain.test:81/port");
        await At(w, AddressResolver.InsecurePage("http://plain.test:81/port"));
        Assert.False(Saw("GET http://plain.test:81"));

        // Sites that send back to http, by themselves or with a script, and one that never answers.
        foreach (var site in new[] { "http://loop.test/", "http://back.test/", "http://slow.test/" })
        {
            w.Navigate(site);
            await At(w, AddressResolver.InsecurePage(site));
        }
        // A web page can't allow it.
        w.Navigate("https://secure.test/x");
        await At(w, "https://secure.test/x");
        await Js(w.ActiveTab.Core!, "location.href='nic:http.allow(http%3A%2F%2Fplain.test%2F)';1");
        await Task.Delay(400);
        Assert.Empty(ui.App.Settings.HttpSites);

        ui.App.Settings.HttpsFirst = false;
        w.Navigate("http://plain.test/five");
        await At(w, "http://plain.test/five");
        w.Navigate("plain.test/six");
        await At(w, "http://plain.test/six");
        ui.App.Settings.HttpsFirst = true;
        // The local network is left alone.
        w.Navigate(ui.Site + "one");
        await At(w, ui.Site + "one");
    });

    [Fact]
    public Task LinksAreCleaned() => ui.Run(async () =>
    {
        var w = await ui.Open("https://secure.test/links");
        await Click(w.ActiveTab!.Core!, "#f");
        await At(w, "https://other.test/a?x=1#h");
        w.Navigate("https://secure.test/links");
        await At(w, "https://secure.test/links");
        await Click(w.ActiveTab.Core!, "#r");
        await At(w, "https://other.test/b");
        Assert.False(Saw("GET https://l.facebook.com"));
        w.PressButton("Back");
        await At(w, "https://secure.test/links");
        // A form keeps what it sends.
        ui.App.Settings.HttpSites.Add("form.test");
        w.Navigate("http://form.test/links");
        await At(w, "http://form.test/links");
        await Js(w.ActiveTab.Core!, "document.querySelector('#p').submit();1");
        await Until(() => Saw("POST http://plain.test/post"), "the form");
        w.Navigate("https://secure.test/links");
        await At(w, "https://secure.test/links");
        await Click(w.ActiveTab.Core!, "#n");
        await Until(() => w.Tabs.Count == 2, "the new tab");
        await At(w, "https://secure.test/new");
    });

    [Fact]
    public Task TheShieldCountsAndTurnsOff() => ui.Run(async () =>
    {
        Forget();
        var w = await ui.Open("https://other.test/visit");
        async Task Visit() { w.Navigate("https://other.test/visit"); await At(w, "https://other.test/visit"); w.Navigate("https://www.site.test/top"); await At(w, "https://www.site.test/top"); }
        await Visit();
        var got = await Got(w);
        Assert.Equal("", got.GetProperty("js").GetString());
        Assert.Equal("", got.GetProperty("sent").GetString());
        Assert.True(got.GetProperty("gpc").GetBoolean());
        Assert.False(got.TryGetProperty("ad", out _));
        Assert.False(Saw("GET https://ad.doubleclick.net"));
        Assert.True(Saw("GET https://www.site.test/top gpc=1"));
        Assert.Equal(CoreWebView2TrackingPreventionLevel.Strict, w.ActiveTab!.Core!.Profile.PreferredTrackingPreventionLevel);
        await Until(() => w.Field.ShieldTip == "Ads and trackers blocked on this page: 1", "the number, not " + w.Field.ShieldTip);
        await ui.Shot(w, "shield-on");

        // Off for this site only, at once, and remembered.
        w.ShowInfo("info");
        await Until(() => w.Info.View.CoreWebView2?.DocumentTitle.Length > 0, "the panel");
        await Task.Delay(700);
        await ui.Shot(w, "shield-panel");
        await Click(w.Info.View.CoreWebView2!, "a[href*='site.shield']");
        await Until(() => w.ActiveTab.Protected == false, "the protection to be off");
        await Task.Delay(1500);
        await Visit();
        got = await Got(w);
        Assert.Contains("js=1", got.GetProperty("js").GetString());
        Assert.Contains("seen=1", got.GetProperty("sent").GetString());
        Assert.Equal(1, got.GetProperty("ad").GetInt32());
        Assert.Equal(CoreWebView2TrackingPreventionLevel.Balanced, w.ActiveTab.Core!.Profile.PreferredTrackingPreventionLevel);
        Assert.Equal(["site.test"], ui.App.Settings.OpenSites);
        await ui.Shot(w, "shield-off");

        // Another site is still protected.
        w.Navigate("https://secure.test/top");
        await At(w, "https://secure.test/top");
        got = await Got(w);
        Assert.Equal("", got.GetProperty("js").GetString());
        Assert.False(got.TryGetProperty("ad", out _));
        Assert.Equal(CoreWebView2TrackingPreventionLevel.Strict, w.ActiveTab.Core!.Profile.PreferredTrackingPreventionLevel);

        await ui.App.ProtectAsync("https://www.site.test/", false, true);
        await Visit();
        got = await Got(w);
        Assert.Equal("", got.GetProperty("js").GetString());
        Assert.False(got.TryGetProperty("ad", out _));
        Assert.Empty(ui.App.Settings.OpenSites);
        w.ShowInfo("bookmarks");

        // Private windows too.
        var p = ui.App.NewWindow(true, "https://www.site.test/top");
        await At(p, "https://www.site.test/top");
        got = await Got(p);
        Assert.Equal("", got.GetProperty("js").GetString());
        Assert.False(got.TryGetProperty("ad", out _));
        Assert.True(got.GetProperty("gpc").GetBoolean());

        ui.App.Settings.PrivacySignal = false;
        ui.App.ApplySettings();
        await Task.Delay(200);
        w.Navigate("https://secure.test/top?2");
        await At(w, "https://secure.test/top?2");
        Assert.False((await Got(w)).TryGetProperty("gpc", out _));
        Assert.True(Saw("GET https://secure.test/top?2 gpc= "));
        ui.App.Settings.PrivacySignal = true;
        ui.App.ApplySettings();
    });

    [Fact]
    public Task TheNoticeIsShownUntilItIsClosed() => ui.Run(async () =>
    {
        foreach (var theme in new[] { "NetSurfer Light", "NetSurfer Dark", "Grey NS marble" })
        {
            ui.App.UseTheme(theme);
            ui.App.Settings.ProtectionSeen = false;
            var w = await ui.Open(AddressResolver.Start);
            await ui.Shot(w, "notice-" + theme.Replace(" ", ""));
            await Click(w.ActiveTab!.Core!, ".notice .ok");
            await Until(() => ui.App.Settings.ProtectionSeen, "the notice to close");
            await Task.Delay(500);
            Assert.Equal("0", await Js(w.ActiveTab.Core!, "document.querySelectorAll('.notice').length"));
            w.Navigate("https://secure.test/top");
            await At(w, "https://secure.test/top");
            await Task.Delay(400);
            await ui.Shot(w, "page-" + theme.Replace(" ", ""));
            w.Close();
        }
        foreach (var lang in new[] { "en", "el" })
        {
            ui.App.Settings.Language = lang;
            ui.App.UseTheme("NetSurfer Light");
            using var f = new OptionsForm(ui.App, "");
            f.Controls.OfType<TabControl>().First().SelectedIndex = 3;
            f.Show();
            await ui.Shot(f, "options-protection-" + lang);
            f.Close();
        }
        ui.App.Settings.Language = "en";
        ui.App.ApplySettings();
    });

    [Theory]
    [InlineData("https://a.com/p?utm_source=x&b=%20c&UTM_Medium=y", "https://a.com/p?b=%20c")]
    [InlineData("https://a.com/p?gclid=1#x?fbclid=2", "https://a.com/p#x?fbclid=2")]
    [InlineData("https://a.com/p?a=1&&b=utm_x", "https://a.com/p?a=1&&b=utm_x")]
    [InlineData("https://a.com/#?fbclid=1", "https://a.com/#?fbclid=1")]
    [InlineData("https://www.google.com/url?sa=t&url=https%3A%2F%2Fb.com%2F%3Fq%3D1%26msclkid%3D2&usg=z", "https://b.com/?q=1")]
    [InlineData("https://www.google.com/search?q=https://b.com", "https://www.google.com/search?q=https://b.com")]
    [InlineData("https://l.facebook.com/l.php?u=javascript%3Aalert(1)", "https://l.facebook.com/l.php?u=javascript%3Aalert(1)")]
    [InlineData("https://l.facebook.com/l.php?u=https%3A%2F%2Fnetsurfer.internal%2Fstart", "https://l.facebook.com/l.php?u=https%3A%2F%2Fnetsurfer.internal%2Fstart")]
    [InlineData("https://www.bing.com/ck/a?!&&p=1&u=a1aHR0cHM6Ly9iLmNvbS8_eD0x&ntb=1", "https://b.com/?x=1")]
    [InlineData("https://www.google.co.uk/url?q=https://b.com/", "https://b.com/")]
    [InlineData("https://duckduckgo.com/l/?uddg=https%3A%2F%2Fb.com%2F&rut=1", "https://b.com/")]
    public void Cleaning(string url, string clean) => Assert.Equal(clean, CleanLinks.Clean(url));

    [Theory]
    [InlineData("https://stats.g.doubleclick.net/x", "https://news.example/", true)]
    [InlineData("https://ads.yahoo.com/x", "https://www.yahoo.com/", false)]
    [InlineData("https://www.turn.com/x", "https://turn.com/", false)]
    [InlineData("https://notturn.com/x", "https://a.com/", false)]
    [InlineData("https://a.com/?u=https://b.doubleclick.net/", "https://c.com/", false)]
    public void Tracking(string url, string page, bool blocked) => Assert.Equal(blocked, Trackers.Blocks(url, page));

    [Theory]
    [InlineData("http://example.com/", true)]
    [InlineData("https://example.com/", false)]
    [InlineData("http://8.8.8.8/", true)]
    [InlineData("http://192.168.1.1/", false)]
    [InlineData("http://router/", false)]
    [InlineData("http://nas.local/", false)]
    [InlineData("http://nas.home/", false)]
    [InlineData("http://169.254.1.1/", false)]
    [InlineData("http://[fc00::1]/", false)]
    [InlineData("http://172.32.0.1/", true)]
    [InlineData("http://[fe80::1]/", false)]
    [InlineData("http://[2001:db8::1]/", true)]
    public void WhatNeedsHttps(string url, bool needs) => Assert.Equal(needs, AddressResolver.NeedsHttps(url));

    [Fact]
    public void OldSettingsGetTheProtection()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, """{"StrictTracking":false,"OpenSites":["a.com","bad host",null]}""");
            var s = Settings.Load(file);
            Assert.True(s.StrictTracking && s.BlockThirdPartyCookies && s.HttpsFirst && s.CleanLinks && s.PrivacySignal && s.SmartScreen);
            Assert.Equal(["a.com"], s.OpenSites);
            s.StrictTracking = false;
            s.Save(file);
            Assert.False(Settings.Load(file).StrictTracking);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void TheEngineKeepsItsOtherSettings()
    {
        var now = CookieBlocking.Change("""{"a":1,"profile":{"name":"x","content_settings":{"exceptions":{"cookies":{"*,[*.]old.com":{"setting":1},"https://k.com,*":{"setting":2}}}}}}""", true, ["new.com", "1.2.3.4"])!;
        foreach (var key in CookieBlocking.Sisters)
        {
            Assert.Contains($"\"{key}\":{{\"setting\":1}},", now);
            now = now.Replace($"\"{key}\":{{\"setting\":1}},", "");
        }
        Assert.Equal("""{"a":1,"profile":{"name":"x","content_settings":{"exceptions":{"cookies":{"https://k.com,*":{"setting":2},"*,[*.]new.com":{"setting":1},"*,1.2.3.4":{"setting":1}}}},"block_third_party_cookies":true,"cookie_controls_mode":1}}""", now);
        Assert.Null(CookieBlocking.Change("not json", true, []));
    }
}
