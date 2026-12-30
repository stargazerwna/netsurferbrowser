using Microsoft.Web.WebView2.Core;
using NetSurfer.Core;

namespace NetSurfer;

sealed partial class MainForm
{
    static readonly double[] FontSizes = [0.75, 0.9, 1, 1.25, 1.5];
    static readonly (string Code, int From, int To)[] Languages = [("el", 27, 21), ("fr", 29, 22), ("de", 30, 23), ("it", 31, 24), ("es", 32, 25), ("pt", 33, 26)];
    readonly List<ToolStripMenuItem> _bookmarkMenus = [];
    CoreWebView2? _finding;

    ToolStripMenuItem Item(string text, Action? click = null, string keys = "", Func<bool>? isChecked = null)
    {
        var i = new ToolStripMenuItem(text) { ShortcutKeyDisplayString = keys, Tag = isChecked };
        if (click != null) i.Click += (_, _) => click();
        if (Modern) i.Padding = new Padding(0, LogicalToDeviceUnits(2), 0, LogicalToDeviceUnits(2));
        return i;
    }

    ToolStripMenuItem SubMenu(string text, params ToolStripItem[] items)
    {
        var m = Item(text);
        m.DropDownItems.AddRange(items);
        m.DropDown.Renderer = _app.Skin.Renderer;
        m.DropDownOpening += (_, _) =>
        {
            foreach (var i in m.DropDownItems.OfType<ToolStripMenuItem>())
                if (i.Tag is Func<bool> f) i.Checked = f();
        };
        return m;
    }

    static ToolStripSeparator Sep() => new();

    void BuildMenus()
    {
        foreach (var i in _menu.Items.Cast<ToolStripItem>().ToArray()) i.Dispose();
        _menu.Items.Clear();
        _menu.Items.AddRange(MakeMenus());
    }

    ToolStripItem[] MakeMenus()
    {
        var file = SubMenu(L["f0mnuFile0"],
            Item(L["x.newTab"], NewTab, "Ctrl+T"),
            Item(L["f0mnuFile1"], () => _app.NewWindow(), "Ctrl+N"),
            Item(L["x.newPrivate"], () => _app.NewWindow(true), "Ctrl+Shift+N"),
            Item(L["f0mnuFile2"], OpenLocation, "Ctrl+O"),
            Item(L["x.save"], SavePage, "Ctrl+S"),
            Sep(),
            Item(L["f0mnuFile7"], () => _active?.Core?.ShowPrintUI(CoreWebView2PrintDialogKind.System), ""),
            Item(L["f0mnuFile8"], () => PressButton("Print"), "Ctrl+P"),
            Sep(),
            Item(L["x.reopenTab"], ReopenTab, "Ctrl+Shift+T"),
            Item(L["x.closeTab"], () => { if (_active != null) CloseTab(_active); }, "Ctrl+W"),
            Item(L["f0mnuFile11"], Close, "Alt+F4"));

        var edit = SubMenu(L["f0mnuEdit0"],
            Item(L["f0mnuEdit1"], () => EditCommand("cut"), "Ctrl+X"),
            Item(L["f0mnuEdit2"], () => EditCommand("copy"), "Ctrl+C"),
            Item(L["f0mnuEdit3"], () => EditCommand("paste"), "Ctrl+V"),
            Item(L["f0mnuEdit4"], () => EditCommand("delete"), "Del"),
            Item(L["f0mnuEdit5"], () => EditCommand("selectAll"), "Ctrl+A"),
            Sep(),
            Item(L["f0mnuEdit6"], FindInPage, "Ctrl+F"),
            Item(L["f0mnuEdit7"], FindNext, "F3"),
            Sep(),
            Item(L["x.extensions"], ShowExtensions),
            Item(L["f0mnuEdit8"], ShowOptions, "Shift+F2"));

        var bars = SubMenu(L["f0mnuView3"], BarItems());

        var info = SubMenu(L["f0mnuView14"],
            Item(L["f0mnuView15"], () => ShowInfo("bookmarks")), Item(L["f0mnuView16"], () => ShowInfo("history")),
            Item(L["f0mnuView17"], () => ShowInfo("help")), Item(L["f0mnuView18"], Compare));

        string home = L.Code == "el" ? "el" : "en";
        var translate = SubMenu(L["f0mnuView19"],
            [Item(L["x.translateAuto"], () => Translate("auto", home)),
             SubMenu(L["f0mnuView20"], [.. Languages.Select(x => Item(L[$"f0mnuView{x.To}"], () => Translate("en", x.Code)))]),
             .. Languages.Select(x => SubMenu(L[$"f0mnuView{x.From}"], Item(L["f0mnuView28"], () => Translate(x.Code, "en"))))]);

        var fonts = SubMenu(L["f0mnuView38"],
            [.. FontSizes.Select((z, i) => Item(L[$"f0mnuView{44 - i}"], () => SetZoom(z), "", () => _active != null && Math.Abs(_active.View.ZoomFactor - z) < 0.01)).Reverse(),
             Sep(), Item(L["x.zoomIn"], () => Zoom(1), "Ctrl++"), Item(L["x.zoomOut"], () => Zoom(-1), "Ctrl+-")]);

        var view = SubMenu(L["f0mnuView0"],
            Item(L["f0mnuView1"], () => ToggleScreen(ScreenMode.FullScreen), "F11"),
            Item(L["f0mnuView2"], () => ToggleScreen(ScreenMode.Theater), "F12"),
            bars, ThemeMenu(), Sep(), info, translate, Sep(),
            Item(L["f0mnuView34"], () => ShowInfo("history"), "Ctrl+H"),
            Item(L["f0mnuView36"], ViewSource, "Ctrl+U"),
            Item(L["f0mnuView37"], () => ShowInfo("info")),
            Item(L["x.devTools"], () => _active?.Core?.OpenDevToolsWindow(), "Ctrl+Shift+I"),
            Sep(), fonts);

        var go = SubMenu(L["f0mnuGoNet0"], Sep());
        go.DropDownOpening += (_, _) => FillGoMenu(go);

        var bookmarks = SubMenu(L["f0mnuBmk0"]);
        _bookmarkMenus.Add(bookmarks);
        bookmarks.Disposed += (_, _) => _bookmarkMenus.Remove(bookmarks);
        FillBookmarkMenu(bookmarks);

        var windows = SubMenu(L["f0mnuCyber0"], Sep());
        windows.DropDownOpening += (_, _) => FillWindowMenu(windows);

        var help = SubMenu(L["f0mnuHelp0"],
            Item(L["f0mnuHelp1"], () => Navigate("netsurfer:help"), "F1"),
            Item(L["f0mnuHelp2"], () => Navigate("netsurfer:releases")),
            Item(L["f0mnuHelp3"], () => Navigate("https://netsurferbrowser.com/")),
            Item(L["x.support"], () => OpenTab(Pages.SupportUrl, true, false)),
            Sep(),
            Item(L["f0mnuHelp8"], () => Navigate("netsurfer:about")));

        return [file, edit, view, go, bookmarks, windows, help];
    }

    /// <summary>The Toolbars menu, also shown by a right-click on a bar.</summary>
    ToolStripItem[] BarItems()
    {
        ToolStripMenuItem Bar(int n, string name, Func<Settings, bool> get) => Item(L[$"f0mnuView{n}"], () => ToggleBar(name), n == 4 ? "Ctrl+M" : "", () => get(S));
        if (Modern)
            return
            [
                Bar(4, nameof(Settings.ShowModernMenuBar), s => s.ShowModernMenuBar), Bar(5, nameof(Settings.ShowNavigation), s => s.ShowNavigation),
                Bar(7, nameof(Settings.ShowLocation), s => s.ShowLocation), Bar(8, nameof(Settings.ShowLinks), s => s.ShowLinks), Bar(9, nameof(Settings.ShowStatusBar), s => s.ShowStatusBar),
                VerticalItem(),
                Item(L["x.panelBar"], () => ToggleBar(nameof(Settings.ShowPanelBar)), "", () => S.ShowPanelBar),
                Item(L["f0mnuView11"], () => PressButton("MiniBrowser"), "", () => _mini.Visible),
                Sep(),
                Item(L["f0mnuView12"], CustomizeToolbar),
                Item(L["f0mnuView13"], EditLinks),
                Item(L["x.themesEdit"], ShowThemes),
            ];
        return
        [
            Bar(4, nameof(Settings.ShowMenuBar), s => s.ShowMenuBar), Bar(5, nameof(Settings.ShowNavigation), s => s.ShowNavigation),
            Bar(6, nameof(Settings.ShowLogo), s => s.ShowLogo), Bar(7, nameof(Settings.ShowLocation), s => s.ShowLocation),
            Bar(8, nameof(Settings.ShowLinks), s => s.ShowLinks), Bar(9, nameof(Settings.ShowStatusBar), s => s.ShowStatusBar),
            VerticalItem(),
            Item(L["f0mnuView10"], () => PressButton("WebInfo"), "", () => _info.Visible),
            Item(L["f0mnuView11"], () => PressButton("MiniBrowser"), "", () => _mini.Visible),
            Sep(),
            Item(L["f0mnuView12"], CustomizeToolbar),
            Item(L["f0mnuView13"], EditLinks),
        ];
    }

    void Clear(ToolStripMenuItem m)
    {
        var old = m.DropDownItems.Cast<ToolStripItem>().ToArray();
        m.DropDownItems.Clear();
        foreach (var i in old) i.Dispose();
    }

    void FillGoMenu(ToolStripMenuItem m)
    {
        Clear(m);
        var back = Item(L["f0mnuGoNet1"], () => PressButton("Back"), "Alt+\u2190");
        var forward = Item(L["f0mnuGoNet2"], () => PressButton("Forward"), "Alt+\u2192");
        var stop = Item(L["f0mnuGoNet3"], () => PressButton("Stop"), "Esc");
        back.Enabled = _active?.Core?.CanGoBack == true;
        forward.Enabled = _active?.Core?.CanGoForward == true;
        stop.Enabled = _active?.Busy == true;
        m.DropDownItems.AddRange([back, forward, stop, Item(L["f0mnuGoNet4"], () => PressButton("Home"), "Alt+Home")]);
        if (IsPrivate) return;
        m.DropDownItems.Add(Sep());
        foreach (var h in _app.History.Newest.Take(10)) m.DropDownItems.Add(PageItem(h.Title, h.Url));
    }

    ToolStripMenuItem PageItem(string title, string url, string tip = "", Action? delete = null)
    {
        var i = Item(Short(title.Length > 0 ? title : url, 60), () => Navigate(url));
        i.ToolTipText = tip.Length > 0 ? $"{tip}\n{url}" : url;
        i.Image = Modern ? _app.Icons.For(url) : Assets.Image("star_small.png");
        HookPageItem(i, url, delete);
        return i;
    }

    void FillWindowMenu(ToolStripMenuItem m)
    {
        Clear(m);
        foreach (var w in _app.Windows)
        {
            var i = Item(Short(w.Text, 70), () => { if (w.WindowState == FormWindowState.Minimized) w.WindowState = FormWindowState.Normal; w.Activate(); });
            i.Checked = w == this;
            m.DropDownItems.Add(i);
        }
        if (MailApp.Find() is { } mail) m.DropDownItems.AddRange([Sep(), Item(L["x.mail"], () => MailApp.Open(mail))]);
        m.DropDownItems.AddRange([Sep(),
            Item(L["f0mnuCyber1"], () => _ = _app.Updates.CheckAsync(true), "Ctrl+F1"), Sep(),
            Item(L["f0mnuCyber4"], () => { foreach (var w in _app.Windows) w.WindowState = FormWindowState.Minimized; }),
            Item(L["f0mnuCyber5"], _app.ExitAll)]);
    }

    // ---- Bookmarks ----

    void FillBookmarkMenu() { foreach (var m in _bookmarkMenus) FillBookmarkMenu(m); }

    void FillBookmarkMenu(ToolStripMenuItem target)
    {
        Clear(target);
        var favs = SubMenu(L["x.ieFavs"], Sep());
        favs.DropDownOpening += (_, _) => { if (favs.DropDownItems is [ToolStripSeparator]) FillFavourites(favs, Environment.GetFolderPath(Environment.SpecialFolder.Favorites), 0); };
        target.DropDownItems.AddRange([
            Item(L["f0mnuBmk1"], AddBookmark, "Ctrl+D"), Item(L["f0mnuBmk2"], EditBookmarks, "Ctrl+E"), Item(L["f0mnuBmk3"], AddLink, "Ctrl+L"),
            Sep(), Item(L["x.online"], ToggleOnlineBookmarks), SyncMenu(), favs, Sep()]);

        var parents = new ToolStripItemCollection?[CsrFile.MaxLevel + 2];
        parents[1] = target.DropDownItems;
        foreach (var b in _app.Bookmarks)
        {
            var into = parents[b.Level]!;
            if (b.IsSeparator) into.Add(Sep());
            else if (b.IsFolder)
            {
                var folder = SubMenu(Short(b.Title, 60));
                folder.Image = Assets.Image("folder.png");
                into.Add(folder);
                parents[b.Level + 1] = folder.DropDownItems;
            }
            else into.Add(PageItem(b.Title, b.Url, b.Comment, () => _app.SetBookmarks(_app.Bookmarks.Where(x => x != b).ToList())));
        }
        if (_app.Bookmarks.Count == 0) target.DropDownItems.Add(new ToolStripMenuItem(L["x.empty"]) { Enabled = false });
    }

    /// <summary>The .url files of the Windows Favourites folder, which Internet Explorer used.</summary>
    void FillFavourites(ToolStripMenuItem menu, string folder, int depth)
    {
        Clear(menu);
        try
        {
            if (Directory.Exists(folder))
            {
                if (depth < 6)
                    foreach (var d in Directory.EnumerateDirectories(folder).Order().Take(100))
                    {
                        var sub = SubMenu(Short(Path.GetFileName(d), 60), Sep());
                        sub.Image = Assets.Image("folder.png");
                        sub.DropDownOpening += (_, _) => { if (sub.DropDownItems is [ToolStripSeparator]) FillFavourites(sub, d, depth + 1); };
                        menu.DropDownItems.Add(sub);
                    }
                foreach (var f in Directory.EnumerateFiles(folder, "*.url").Order().Take(300))
                {
                    var url = File.ReadLines(f).Take(50).FirstOrDefault(l => l.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))?[4..].Trim();
                    if (url != null && AddressResolver.IsSafeToStore(url)) menu.DropDownItems.Add(PageItem(Path.GetFileNameWithoutExtension(f), url));
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (menu.DropDownItems.Count == 0) menu.DropDownItems.Add(new ToolStripMenuItem(L["x.empty"]) { Enabled = false });
    }

    void EditBookmarks()
    {
        using var f = new BookmarkEditor(_app);
        if (f.ShowDialog(this) == DialogResult.OK && f.GoTo != null) Navigate(f.GoTo);
    }

    void EditLinks()
    {
        using var f = new LinkEditor(_app);
        f.ShowDialog(this);
    }

    void CustomizeToolbar()
    {
        using var f = new ToolbarForm(_app);
        f.ShowDialog(this);
    }

    // ---- Toolbar button menus ----

    void FillButtonMenu(string key, ToolStripSplitButton b)
    {
        foreach (var i in b.DropDownItems.Cast<ToolStripItem>().ToArray()) i.Dispose();
        b.DropDownItems.Clear();
        switch (key)
        {
            case "Back" or "Forward": _ = FillTravelMenuAsync(key == "Back", b); break;
            case "Reload":
                b.DropDownItems.Add(Item(L["f0loadTBMenus3"], () => _active?.Reload(false), "F5"));
                b.DropDownItems.Add(Item(L["f0loadTBMenus1"], () => _active?.Reload(true), "Ctrl+F5"));
                break;
            case "Search":
                foreach (var e in SearchEngine.All) b.DropDownItems.Add(Item(e.Name, () => Navigate(e.HomeUrl)));
                break;
            case "Print":
                b.DropDownItems.Add(Item(L["f0loadTBMenus6"], async () => { if (_active?.Core is { } c) await c.PrintAsync(null); }));
                break;
            case "Translate!":
                foreach (var x in Languages) b.DropDownItems.Add(Item(L[$"f0mnuView{x.To}"], () => Translate("auto", x.Code)));
                b.DropDownItems.Add(Item(L["f0mnuView28"], () => Translate("auto", "en")));
                break;
        }
    }

    /// <summary>The pages behind or ahead, read from the engine's own list.</summary>
    async Task FillTravelMenuAsync(bool back, ToolStripSplitButton b)
    {
        b.DropDownItems.Add(new ToolStripMenuItem(L["x.empty"]) { Enabled = false });
        if (_active?.Core is not { } core) return;
        using var doc = System.Text.Json.JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Page.getNavigationHistory", "{}"));
        int now = doc.RootElement.GetProperty("currentIndex").GetInt32();
        var all = doc.RootElement.GetProperty("entries").EnumerateArray().Select(e => (
            Id: e.GetProperty("id").GetInt32(), Url: e.GetProperty("url").GetString() ?? "", Title: e.GetProperty("title").GetString() ?? "")).ToList();
        var items = (back ? all.Take(now).Reverse() : all.Skip(now + 1)).Take(15).ToList();
        if (items.Count == 0 || b.IsDisposed) return;
        b.DropDownItems.Clear();
        foreach (var x in items)
            b.DropDownItems.Add(Item(Short(x.Title.Length > 0 ? x.Title : AddressResolver.ToDisplay(x.Url), 60),
                () => _ = core.CallDevToolsProtocolMethodAsync("Page.navigateToHistoryEntry", $$"""{"entryId":{{x.Id}}}""")));
    }

    // ---- Page commands ----

    internal void ToggleBar(string name)
    {
        var p = typeof(Settings).GetProperty(name)!;
        p.SetValue(S, !(bool)p.GetValue(S)!);
        _app.SaveSettings();
        foreach (var w in _app.Windows) { w.ShowBars(); w.UpdateChrome(); }
    }

    /// <summary>Edit commands go to the Location box when it has the focus, otherwise to the page.</summary>
    internal void EditCommand(string name)
    {
        if (_address.Focused)
        {
            switch (name)
            {
                case "cut": if (_address.SelectionLength > 0) { Clipboard.SetText(_address.SelectedText); _address.SelectedText = ""; } break;
                case "copy": if (_address.SelectionLength > 0) Clipboard.SetText(_address.SelectedText); break;
                case "paste": _address.SelectedText = Clipboard.GetText().ReplaceLineEndings(""); break;
                case "delete": _address.SelectedText = ""; break;
                case "selectAll": _address.SelectAll(); break;
            }
            _editingAddress = true;
            return;
        }
        if (_active?.Core is not { } core) return;
        _active.View.Focus();
        _ = core.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", $$"""{"type":"rawKeyDown","commands":["{{name}}"]}""");
    }

    async void FindInPage()
    {
        if (_active?.Core is not { } core) return;
        _active.View.Focus();
        _finding = core;
        var options = core.Environment.CreateFindOptions();
        await core.Find.StartAsync(options);
    }

    void FindNext()
    {
        if (_active?.Core is { } core && _finding == core && core.Find.MatchCount > 0) core.Find.FindNext();
        else FindInPage();
    }

    async void SavePage()
    {
        if (_active?.Core is { } core) await core.ShowSaveAsUIAsync();
    }

    void ViewSource()
    {
        if (_active is { } t && AddressResolver.IsWeb(t.Url) && !AddressResolver.IsInternal(t.Url)) OpenTab("view-source:" + t.Url, true);
    }

    void SetZoom(double z) { if (_active?.Core != null) _active.View.ZoomFactor = Math.Clamp(z, 0.25, 5); }
    void Zoom(int by) { if (_active != null) SetZoom(Math.Round(_active.View.ZoomFactor * (by > 0 ? 1.1 : 1 / 1.1), 2)); }
}
