using NetSurfer.Core;

namespace NetSurfer.Tests;

public class CoreTests
{
    static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    [Theory]
    [InlineData("example.com", "https://example.com", true)]
    [InlineData("example.com/a b?q=1", "https://example.com/a b?q=1", true)]
    [InlineData("example.com:8443/x", "https://example.com:8443/x", true)]
    [InlineData("http://example.com/A", "http://example.com/A", false)]
    [InlineData("localhost:8080", "http://localhost:8080", false)]
    [InlineData("localhost", "http://localhost", false)]
    [InlineData("192.168.1.1/admin", "http://192.168.1.1/admin", false)]
    [InlineData("8.8.8.8", "https://8.8.8.8", true)]
    [InlineData("[::1]:5000", "http://[::1]:5000", false)]
    [InlineData("δοκιμή.gr", "https://δοκιμή.gr", true)]
    [InlineData(@"C:\a b\page.html", "file:///C:/a%20b/page.html", false)]
    [InlineData("view-source:https://a.com", "view-source:https://a.com", false)]
    [InlineData("netsurfer:about", "https://netsurfer.internal/about", false)]
    [InlineData("about: netsurfer", "https://netsurfer.internal/about", false)]
    [InlineData("res://NS30plus.dll/gohome.htm", "https://netsurfer.internal/gohome", false)]
    [InlineData("", "https://netsurfer.internal/start", false)]
    public void Addresses(string text, string url, bool fallback) =>
        Assert.Equal(new Address(AddressKind.Navigate, url, fallback), AddressResolver.Resolve(text));

    [Theory]
    [InlineData("netsurfer browser")]
    [InlineData("netsurfer")]
    [InlineData("3.14")]
    [InlineData("1.2.3.4.5")]
    [InlineData("what is a.b c")]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,x")]
    [InlineData("me@example.com")]
    [InlineData("site:example.com foo")]
    public void Searches(string text) => Assert.Equal(new Address(AddressKind.Search, text), AddressResolver.Resolve(text));

    [Fact]
    public void StartpageReplacesTheOldDefaultOnlyOnce()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, """{"SearchEngine":"Google"}""");
            var s = Settings.Load(file);
            Assert.Equal("Startpage", s.SearchEngine);
            s.SearchEngine = "Google"; // now a choice
            s.Save(file);
            Assert.Equal("Google", Settings.Load(file).SearchEngine);
            File.WriteAllText(file, """{"SearchEngine":"Bing"}""");
            Assert.Equal("Bing", Settings.Load(file).SearchEngine);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void ModesOfTheLocationBox()
    {
        Assert.Equal(AddressKind.SearchMode, AddressResolver.Resolve("?").Kind);
        Assert.Equal(AddressKind.SearchMode, AddressResolver.Resolve("Go").Kind);
        Assert.Equal(new Address(AddressKind.Search, "cats"), AddressResolver.Resolve("? cats"));
        Assert.Equal(new Address(AddressKind.Search, "example.com"), AddressResolver.Resolve("example.com", true));
        Assert.Equal(AddressKind.Command, AddressResolver.Resolve("nic:test", true).Kind);
        Assert.Equal("https://www.startpage.com/sp/search?query=a%20%26%20b", SearchEngine.ByName(new Settings().SearchEngine).Query("a & b"));
    }

    [Fact]
    public void ReadsTheOriginalBookmarkAndLinkFiles()
    {
        var marks = CsrFile.ParseBookmarks(CsrFile.Decode(Fixture("nsbmk_NetSurfer.csr")));
        Assert.Equal(["NetSurfer Browser", "Free Email Account"], marks.Select(b => b.Title));
        Assert.Equal("NetSurfer Browser Official site", marks[0].Comment);
        var links = CsrFile.ParseLinks(CsrFile.Decode(Fixture("nslnk_NetSurfer.csr")));
        Assert.Equal(4, links.Count);
        Assert.Equal(new Link("ICQ Message", "nic:icq.form.display", "Send a message to an ICQ user"), links[0]);
    }

    [Fact]
    public void BookmarksSurviveARoundTrip()
    {
        List<Bookmark> items =
        [
            new() { Title = "Φάκελος", Url = Bookmark.FolderUrl },
            new() { Level = 2, Title = "A = B", Url = "https://a.com/?x=1&y=2", Comment = "line one\nline two" },
            new() { Level = 2, Title = "Inner", Url = Bookmark.FolderUrl },
            new() { Level = 3, Title = "Deep <b>", Url = "https://deep.com/" },
            new() { Url = Bookmark.SeparatorUrl },
            new() { Title = "Last", Url = "https://last.com/" },
        ];
        var csr = CsrFile.ParseBookmarks(CsrFile.WriteBookmarks(items, "Leo"));
        Assert.Equal(items.Select(b => (b.Level, b.Title, b.Url)), csr.Select(b => (b.Level, b.Title, b.Url)));
        Assert.Equal("line one line two", csr[1].Comment);
        var html = BookmarkHtml.Parse(BookmarkHtml.Write(items, "t"));
        Assert.Equal(items.Select(b => (b.Level, b.Title, b.Url)), html.Select(b => (b.Level, b.Title, b.Url)));
        Assert.Equal("line one line two", html[1].Comment);
    }

    [Fact]
    public void ImportDropsScriptsAndFixesLevels()
    {
        var html = BookmarkHtml.Parse("<DL><p><DT><A HREF=\"javascript:alert(1)\">bad</A><DT><A HREF=\"https://ok.com/\" ADD_DATE=\"1\">ok &amp; fine</A></DL>");
        Assert.Equal(("ok & fine", 1), (html.Single().Title, html[0].Level));
        var csr = CsrFile.ParseBookmarks("format=ndf3\nlev=7\nttl=x\nurl=https://x.com\nlev=\nttl=y\nurl=https://y.com");
        Assert.All(csr, b => Assert.Equal(1, b.Level));
    }

    [Fact]
    public void RejectsWrongFiles()
    {
        Assert.Throws<FormatException>(() => CsrFile.ParseBookmarks("hello"));
        Assert.Throws<FormatException>(() => CsrFile.ParseBookmarks("format=ndf4\nnme=a"));
        Assert.Throws<FormatException>(() => History.ParseLegacy(new byte[400]));
        Assert.Throws<FormatException>(() => History.ParseLegacy([]));
    }

    [Fact]
    public void ReadsOldGreekEncoding()
    {
        var bytes = CodePages1253("format=ndf3\r\nlev=1\r\nttl=Ελλάδα\r\nurl=http://a.gr/\r\n");
        Assert.Equal("Ελλάδα", CsrFile.ParseBookmarks(CsrFile.Decode(bytes))[0].Title);
        static byte[] CodePages1253(string s) => System.Text.CodePagesEncodingProvider.Instance.GetEncoding(1253)!.GetBytes(s);
    }

    [Fact]
    public void ImportsTheOriginalHistoryFile()
    {
        var items = History.ParseLegacy(Fixture("nsh_Default.dat"));
        Assert.Equal(7, items.Count); // the file holds 8 records, the first with no address
        Assert.All(items, e =>
        {
            Assert.StartsWith("http", e.Url);
            Assert.InRange(e.LastVisit.Year, 2002, 2026);
            Assert.InRange(e.FirstVisit.Year, 2002, 2026);
            Assert.InRange(e.Count, 1, 10000);
        });
    }

    [Fact]
    public void HistoryCountsExpiresAndPersists()
    {
        var dir = Directory.CreateTempSubdirectory("nstest");
        try
        {
            var path = Path.Combine(dir.FullName, "h.json");
            var now = new DateTime(2026, 12, 25);
            var h = new History(path);
            h.Visit("https://a.com/", "A", now.AddDays(-40));
            h.Visit("https://b.com/x#one", "B", now.AddDays(-2));
            h.Visit("https://b.com/x#two", "", now);
            h.Visit("https://netsurfer.internal/start", "no", now);
            h.Visit("file:///c:/x", "no", now);
            Assert.Equal(2, h.Count);
            Assert.Equal((2, "B"), (h.Find("https://b.com/x")!.Count, h.Find("https://b.com/x")!.Title));
            h.Expire(30, now);
            h.Save();
            Assert.Equal("https://b.com/x", new History(path).Newest.Single().Url);
            Assert.Single(h.Search("b COM"));
            h.Expire(0, now);
            Assert.Equal(0, h.Count);
            File.WriteAllText(path, "{broken");
            Assert.Equal(0, new History(path).Count);
            Assert.True(File.Exists(path + ".bad"));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void InternalCommands()
    {
        Assert.Equal(new Nic("surf.to", "https://a.com/Path(1)"), Nic.Parse("nic:surf.to(https://a.com/Path(1))"));
        Assert.Equal(new Nic("bookmarks.addnew", ""), Nic.Parse("NIC:Bookmarks.AddNew"));
        Assert.Equal(new Nic("nav.side", "x.html"), Nic.Parse("nicsurfto:x.html"));
        Assert.Null(Nic.Parse("https://a.com/nic:test"));
        Assert.Equal("", new Nic("surf.to", "").Target);

        foreach (var source in Enum.GetValues<NicSource>())
        {
            Assert.False(Nic.Parse("nic:surf.shell(calc.exe)")!.AllowedFor(source));
            Assert.False(Nic.Parse("nic:surf.shell.noprompt(calc.exe)")!.AllowedFor(source));
        }
        Assert.True(Nic.Parse("nic:surf.to(https://a.com)")!.AllowedFor(NicSource.WebPage));
        foreach (var bad in new[] { "nic:surf.to(file:///c:/x)", "nic:surf.to(javascript:alert(1))", "nic:nav.side(nic:test)", "nic:bookmarks.addnew.noprompt", "nic:history.remove(x)", "nic:made.up" })
            Assert.False(Nic.Parse(bad)!.AllowedFor(NicSource.WebPage), bad);
    }

    [Fact]
    public void SettingsSurviveARoundTripAndBadInput()
    {
        var dir = Directory.CreateTempSubdirectory("nstest");
        try
        {
            var path = Path.Combine(dir.FullName, "s.json");
            new Settings { Theme = "Rose", OwnThemes = [new() { Name = "Mine", Accent = "nonsense" }], ToolbarButtons = ["Home", "|", "Back"], HistoryDays = 5 }.Save(path);
            var s = Settings.Load(path);
            Assert.Equal(("Rose", 5, 3, "#1a3fae"), (s.Theme, s.HistoryDays, s.ToolbarButtons.Count, s.OwnThemes.Single().Accent));
            File.WriteAllText(path, """{"ToolbarButtons":["Nope"],"HistoryDays":-3,"HomePage":"","Window":null}""");
            s = Settings.Load(path);
            Assert.Equal(Settings.DefaultButtons, s.ToolbarButtons);
            Assert.Equal((0, AddressResolver.Start), (s.HistoryDays, s.HomePage));
            // The old default arrangement of the classic buttons becomes the new one; an arrangement of the user's own stays.
            File.WriteAllText(path, """{"ButtonStyle":"IconsAndText","ToolbarButtons":["Back","Forward","Stop","Reload","Home","|","Search","Print","FullScreen","|","History","Translate!","MiniBrowser","WebInfo"]}""");
            s = Settings.Load(path);
            Assert.Equal((ButtonStyle.Text, true), (s.ButtonStyle, s.ToolbarButtons.SequenceEqual(Settings.DefaultButtons)));
            File.WriteAllText(path, "nonsense");
            Assert.Equal("en", Settings.Load(path).Language);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void LanguagesHaveTheSameKeys()
    {
        var en = new Lang("en");
        var el = new Lang("el");
        Assert.Equal(en.Keys.Order(), el.Keys.Order());
        Assert.Equal("&Αρχείο", el["f0mnuFile0"]);
        foreach (var k in en.Keys.Where(k => k.StartsWith("x.")))
            Assert.Equal(en[k].Contains("{0}"), el[k].Contains("{0}"));
    }

    [Fact]
    public void AllTextKeysUsedInTheProgramExist()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "NetSurfer.slnx"))) root = root.Parent;
        var known = new Lang("en").Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var used = Directory.GetFiles(Path.Combine(root!.FullName, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(@"\obj\"))
            .SelectMany(f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), "\"((?:x\\.|f0|mstb)[A-Za-z0-9.]*[A-Za-z0-9])\"").Select(m => m.Groups[1].Value)).Distinct().ToList();
        Assert.True(used.Count > 100);
        Assert.DoesNotContain(used, k => !known.Contains(k));
    }

    [Fact]
    public void UpdateFile()
    {
        const string site = "https://netsurferbrowser.com/browser/netsurfer4.json";
        string Json(string version, string url, string hash) => $$"""{"version":"{{version}}","url":"{{url}}","sha256":"{{hash}}"}""";
        var hash = new string('a', 64);
        Assert.Equal(new Version(4, 1, 0), UpdateInfo.Parse(Json("4.1.0", "https://netsurferbrowser.com/x.exe", hash), site).Version);
        foreach (var bad in new[] { "", "<html>", "[]", "{}", Json("new", "https://netsurferbrowser.com/x.exe", hash), Json("4.1.0", "http://netsurferbrowser.com/x.exe", hash),
            Json("4.1.0", "https://evil.com/x.exe", hash), Json("4.1.0", "file:///c:/x.exe", hash), Json("4.1.0", "https://netsurferbrowser.com/x.exe", "") })
            Assert.Throws<FormatException>(() => UpdateInfo.Parse(bad, site));
    }

    [Fact]
    public void LinksOfTheStartPage()
    {
        static string Link(string en, string url, string el = "") => $$"""{"en":"{{en}}","el":"{{el}}","url":"{{url}}"}""";
        static string Json(params string[] links) => $$"""{"links":[{{string.Join(",", links)}}]}""";
        const string good = "https://netsurferbrowser.com/mail/";
        Assert.Equal([new StartLink("Mail", "Αλληλογραφία", good), new StartLink("B", "B", "https://netsurferbrowser.com/b")],
            StartLinks.Parse(Json(Link("Mail", good, "Αλληλογραφία"), Link("B", "https://netsurferbrowser.com/b"), Link("Again", good))));
        foreach (var bad in new[] { "", "<html>", "[]", "{}", """{"links":"x"}""", """{"links":[1,null,{"en":5,"url":6}]}""", Json(), Json(Link("", good)), Json(Link(new string('a', 41), good)), Json(Link(@"a\u202eb", good)), Json(Link(@"a\nb", good)),
            Json(Link("a", "http://netsurferbrowser.com/")), Json(Link("a", "https://evil.com/")), Json(Link("a", "https://netsurferbrowser.com.evil.com/")), Json(Link("a", "https://x@netsurferbrowser.com/")), Json(Link("a", "https://netsurferbrowser.com:8443/")),
            Json(Link("a", "javascript:alert(1)")), Json(Link("a", "nic:options")), Json(Link("a", "/mail/")), Json(Link("a", good)) + new string(' ', StartLinks.MaxSize) })
            Assert.Throws<FormatException>(() => StartLinks.Parse(bad));
        Assert.Equal(StartLinks.MaxLinks, StartLinks.Parse(Json([.. Enumerable.Range(0, 20).Select(i => Link("a", $"{good}{i}"))])).Count);
        foreach (var theme in new[] { Theme.BuiltIn.First(t => t.Classic == null), Theme.BuiltIn.First(t => t.Classic != null) })
            foreach (var code in new[] { "en", "el" })
            {
                var html = new Pages(new Lang(code), new Settings(), new History(null), () => [], "Leo", "4", theme).Render(AddressResolver.InternalBase + "start")!;
                foreach (var l in StartLinks.BuiltIn) Assert.Contains($"<a href=\"{l.Url}\">{System.Net.WebUtility.HtmlEncode(l.Title(code))}</a>", html);
            }
    }

    [Fact]
    public void CommandLines()
    {
        Assert.Equal(new CommandLine("http://a.com", "Leo P", false, false, null), CommandLine.Parse(["-u", "http://a.com", "-p", "Leo P"]));
        Assert.Equal("a.com", CommandLine.Parse(["a.com"]).Url);
        Assert.True(CommandLine.Parse(["-NetSurferProfiles"]).ChooseProfile);
        Assert.Null(CommandLine.Parse(["-p", @"..\..\evil"]).Profile);
        // What Windows passes on: one address, whatever it looks like.
        Assert.Equal("https://a.com/?q=1&b=%20", CommandLine.Parse(["-link", "https://a.com/?q=1&b=%20"]).Url);
        Assert.Equal("file:///C:/my%20pages/a.HTML", CommandLine.Parse(["-link", @"C:\my pages\a.HTML"]).Url);
        Assert.Equal(new CommandLine("https://a.com/ -data evil -private", null, false, false, null), CommandLine.Parse(["-link", "https://a.com/", "-data", "evil", "-private"]));
        foreach (var no in new[] { "", "javascript:alert(1)", "netsurfer:options", "https://netsurfer.internal/options", @"C:\a.exe", "a.com", "-data" })
            Assert.Null(CommandLine.Parse(["-link", no]).Url);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("el")]
    public void BuiltInPagesEscapeWhatTheyShow(string code)
    {
        var h = new History(null);
        h.Visit("https://x.com/?a=\"><script>1</script>", "<script>alert(1)</script>", DateTime.Now);
        List<Bookmark> marks = [new() { Title = "<img src=x>", Url = "https://a.com/\"x" }, new() { Title = "F<", Url = Bookmark.FolderUrl }, new() { Level = 2, Title = "in", Url = "https://in.com/" }];
        var pages = new Pages(new Lang(code), new Settings(), h, () => marks, "<Leo>", "4.0") { Info = new("https://x.com/", "<b>t</b>", "ok") };
        foreach (var name in new[] { "start", "history", "history?q=%22%3E%3Cscript%3E", "bookmarks", "info", "help", "about", "license", "notices", "releases", "gohome" })
        {
            var html = pages.Render(AddressResolver.InternalBase + name)!;
            Assert.DoesNotContain("<script", html);
            Assert.DoesNotContain("<img src=x", html);
            Assert.DoesNotContain("<b>t</b>", html);
            Assert.DoesNotContain("<Leo>", html);
            Assert.DoesNotContain("x.help", html);
        }
        Assert.Null(pages.Render(AddressResolver.InternalBase + "nope"));
        var about = pages.Render(AddressResolver.InternalBase + "about")!;
        Assert.Contains("<a href=\"https://nerdid.lpapadopoulos.com/\">Leonidas Papadopoulos</a>", about);
        Assert.Contains("href=\"/license\"", about);
        foreach (var name in new[] { "start", "about" }) Assert.Contains($"href=\"{Pages.SupportUrl}\"", pages.Render(AddressResolver.InternalBase + name)!);
        var license = pages.Render(AddressResolver.InternalBase + "license")!;
        Assert.Contains("<h2>10. Governing Law</h2>", license);
        Assert.DoesNotContain("**", license);
        Assert.Equal("a b", Pages.SearchFrom(AddressResolver.InternalBase + "go?q=a+b"));
        Assert.Null(Pages.SearchFrom("https://evil.com/go?q=a"));
    }

    // ---- Themes and extensions ----

    [Fact]
    public void ThemesAreReadableAndSurviveAFile()
    {
        foreach (var t in Theme.BuiltIn.Where(t => t.Classic == null))
        {
            Assert.True(t.TextColor.Contrast(t.SurfaceColor) >= 4.5, t.Name);
            Assert.Equal(t, Theme.Read(t.Write()));
        }
        Assert.Equal("NetSurfer Dark", Theme.Find(Theme.Automatic, [], true).Name);
        Assert.Equal("NetSurfer Light", Theme.Find("gone", [], false).Name);
        var bad = Theme.Read("""{ "Accent": "javascript:1", "Radius": 900, "Name": "", "Picture": "../../x.png" }""");
        Assert.Equal(("#1a3fae", 14, "Theme", ""), (bad.Accent, bad.Radius, bad.Name, bad.Picture));
        Assert.Throws<FormatException>(() => Theme.Read("[1]"));
        Assert.Throws<FormatException>(() => Theme.Read("nonsense"));
    }

    [Theory]
    [InlineData("https://chromewebstore.google.com/detail/ublock-origin-lite/ddkjiahejlhfcafbddmgiahcphecmpfh", false)]
    [InlineData("https://chromewebstore.google.com/detail/ddkjiahejlhfcafbddmgiahcphecmpfh?hl=el", false)]
    [InlineData("https://microsoftedge.microsoft.com/addons/detail/x/ddkjiahejlhfcafbddmgiahcphecmpfh", true)]
    [InlineData("ddkjiahejlhfcafbddmgiahcphecmpfh", false)]
    public void StoreLinks(string link, bool edge) => Assert.Equal(("ddkjiahejlhfcafbddmgiahcphecmpfh", edge), Crx.FromStore(link));

    [Theory]
    [InlineData("https://evil.com/chromewebstore.google.com/detail/ddkjiahejlhfcafbddmgiahcphecmpfh")]
    [InlineData("https://chromewebstore.google.com.evil.com/detail/ddkjiahejlhfcafbddmgiahcphecmpfh")]
    [InlineData("https://chromewebstore.google.com/category/extensions")]
    [InlineData("ddkjiahejlhfcafbddmgiahcphecmpfhx")]
    public void NotStoreLinks(string link) => Assert.Null(Crx.FromStore(link));

    static byte[] BookmarksPackage()
    {
        using var s = typeof(NsApp).Assembly.GetManifestResourceStream("ext.netsurfer-bookmarks.crx")!;
        using var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }

    [Fact]
    public void PackagesMustHaveTheRightSignature()
    {
        const string id = "nepiacmdlokcmobleebklfhmafnfoheb";
        var file = BookmarksPackage();
        var c = Crx.Open(file, id);
        Assert.Equal((id, id), (c.Id, Crx.IdOf(c.Key)));
        Assert.Throws<FormatException>(() => Crx.Open(file, "ddkjiahejlhfcafbddmgiahcphecmpfh"));
        file[^100] ^= 1;
        Assert.Throws<FormatException>(() => Crx.Open(file, id));
        Assert.Throws<FormatException>(() => Crx.Open(file[..50], null));
        Assert.Throws<FormatException>(() => Crx.Open([1, 2, 3], null));
    }

    [Fact]
    public void PackagesCannotWriteOutsideTheirFolder()
    {
        using var m = new MemoryStream();
        using (var z = new System.IO.Compression.ZipArchive(m, System.IO.Compression.ZipArchiveMode.Create, true))
        {
            using (var w = new StreamWriter(z.CreateEntry("manifest.json").Open())) w.Write("{}");
            using (var w = new StreamWriter(z.CreateEntry("../../evil.txt").Open())) w.Write("x");
        }
        var top = Directory.CreateTempSubdirectory("nszip").FullName;
        Assert.ThrowsAny<Exception>(() => Crx.Unpack(m.ToArray(), Path.Combine(top, "a", "b")));
        Assert.False(File.Exists(Path.Combine(top, "evil.txt")));
        Directory.Delete(top, true);
    }

    [Fact]
    public void PreparingAnExtension()
    {
        var d = Directory.CreateTempSubdirectory("nscrx").FullName;
        void Put(string manifest) => File.WriteAllText(Path.Combine(d, "manifest.json"), manifest);
        System.Text.Json.JsonElement Get() => System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(d, "manifest.json"))).RootElement;
        var key = Crx.NewKey();
        Put("""{ "manifest_version": 3, "name": "a", "version": "1", "permissions": ["activeTab"], "optional_permissions": ["history"], "optional_host_permissions": ["https://*/*"], "update_url": "https://x", "background": { "service_worker": "js/bg.js", "type": "module" }, "content_scripts": [{ "matches": ["<all_urls>"], "js": ["c.js"] }] }""");
        Directory.CreateDirectory(Path.Combine(d, "js"));
        Assert.DoesNotContain("<all_urls>", Crx.Read(d, "en").Sites.Except(["<all_urls>"]));
        Crx.Prepare(d, key, "// shim");
        var m = Get();
        Assert.Equal(key, m.GetProperty("key").GetString());
        Assert.False(m.TryGetProperty("update_url", out _) || m.TryGetProperty("optional_permissions", out _));
        Assert.Equal(["activeTab", "tabs", "history"], m.GetProperty("permissions").EnumerateArray().Select(x => x.GetString()!));
        Assert.Equal(["https://*/*"], m.GetProperty("host_permissions").EnumerateArray().Select(x => x.GetString()!));
        Assert.Contains("netsurfer.internal", m.GetProperty("content_scripts")[0].GetProperty("exclude_matches")[0].GetString());
        Assert.Equal("js/netsurfer-worker.js", m.GetProperty("background").GetProperty("service_worker").GetString());
        Assert.Equal("import \"/netsurfer-shim.js\";\nimport \"/js/bg.js\";\n", File.ReadAllText(Path.Combine(d, "js", "netsurfer-worker.js")));
        // One that changes the page when its button is pressed needs the page.
        Put("""{ "manifest_version": 3, "name": "a", "version": "1", "permissions": ["activeTab", "scripting"] }""");
        Assert.Contains("<all_urls>", Crx.Read(d, "en").Sites);
        Put("""{ "manifest_version": 3, "name": "a", "version": "1", "background": { "service_worker": "../../x.js" } }""");
        Assert.Throws<FormatException>(() => Crx.Prepare(d, key, ""));
        Directory.Delete(d, true);
    }

    [Theory]
    [InlineData("https://*/*", "https://a.com/*", true)]
    [InlineData("*://*/*", "http://a.com/*", true)]
    [InlineData("<all_urls>", "https://a.com/*", true)]
    [InlineData("https://*.a.com/*", "https://b.a.com/*", true)]
    [InlineData("https://*/*", "http://a.com/*", false)]
    [InlineData("https://*.a.com/*", "https://evila.com/*", false)]
    [InlineData("https://a.com/x/*", "https://a.com/*", false)]
    [InlineData("<all_urls>", "history", false)]
    [InlineData("https://a.com/*", "https://*/*", false)]
    public void SitePatterns(string wide, string narrow, bool covers) => Assert.Equal(covers, Extensions.Covers(wide, narrow));

    [Fact]
    public void ShortcutsAndVersions()
    {
        Assert.Equal(System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Shift | System.Windows.Forms.Keys.Y, Extensions.ParseKeys("Ctrl+Shift+Y"));
        Assert.Equal(System.Windows.Forms.Keys.Alt | System.Windows.Forms.Keys.D1, Extensions.ParseKeys("Alt+1"));
        Assert.Equal(System.Windows.Forms.Keys.None, Extensions.ParseKeys("A"));
        Assert.Equal(System.Windows.Forms.Keys.None, Extensions.ParseKeys("MediaPlayPause+"));
        Assert.True(Extensions.IsNewer("1.10", "1.9.5"));
        Assert.True(Extensions.IsNewer("2", "1.9"));
        Assert.False(Extensions.IsNewer("1.4.0", "1.4.0"));
    }

    [Fact]
    public void SessionsAreRepaired()
    {
        var f = Path.GetTempFileName();
        // Version 4.2 saved only addresses, with the active tab last.
        File.WriteAllText(f, """{ "LastTabs": ["https://a.com/", "", "https://b.com/"] }""");
        var s = Settings.Load(f).Session;
        Assert.Equal(["https://a.com/", "https://b.com/"], s.Tabs.Select(t => t.Url));
        Assert.Equal(1, s.Active);
        // A file changed by hand: a group in two parts, a group that is not there, nothing where something should be.
        File.WriteAllText(f, """{ "Session": { "Groups": [ { "Name": null, "Colour": 99 } ], "Active": 3, "Tabs": [ { "Url": "a", "Group": 0 }, null, { "Url": "b", "Group": 7 }, { "Url": "c", "Group": 0 }, { "Url": "", "Group": 0 } ] } }""");
        s = Settings.Load(f).Session;
        Assert.Equal(["a", "c", "b"], s.Tabs.Select(t => t.Url));
        Assert.Equal([0, 0, -1], s.Tabs.Select(t => t.Group));
        Assert.Equal(("", 7, 1), (s.Groups[0].Name, s.Groups[0].Colour, s.Active));
        File.WriteAllText(f, """{ "Session": null, "LastTabs": null }""");
        Assert.Empty(Settings.Load(f).Session.Tabs);
        File.Delete(f);
    }
}
