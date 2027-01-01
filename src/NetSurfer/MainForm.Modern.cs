using System.Runtime.InteropServices;
using NetSurfer.Core;

namespace NetSurfer;

/// <summary>The modern layout: tabs in the title bar, one row with the address, and a bar of panels on the left.</summary>
sealed partial class MainForm
{
    readonly AddressField _field;
    readonly TableLayoutPanel _grid = new() { Dock = DockStyle.Fill, BackColor = Color.Transparent, ColumnCount = 7, RowCount = 1 };
    readonly ToolStrip _ext = NewBar();
    readonly ToolStrip _rail = new() { Name = "rail", GripStyle = ToolStripGripStyle.Hidden, Dock = DockStyle.Left, LayoutStyle = ToolStripLayoutStyle.VerticalStackWithOverflow, AutoSize = false };
    readonly ToolStripStatusLabel _zoom = new() { IsLink = false };
    bool? _wasModern;
    Theme? _shownTheme;

    internal ToolStrip ExtensionBar => _ext;
    internal ToolStrip PanelBar => _rail;
    internal ToolStrip NavBar => _nav;
    internal AddressField Field => _field;
    bool Modern => _app.Skin.Modern;

    /// <summary>Moves the shared controls to where the look wants them.</summary>
    void Arrange()
    {
        var s = _app.Skin;
        bool modern = s.Modern;
        Font = modern ? new Font("Segoe UI", 9f) : new Font("Tahoma", 8.25f);
        if (_wasModern != modern)
        {
            _wasModern = modern;
            _nav.Dock = modern ? DockStyle.None : DockStyle.Fill;
            _nav.Anchor = modern ? AnchorStyles.Left : AnchorStyles.Top | AnchorStyles.Left;
            _nav.CanOverflow = !modern;
            _nav.LayoutStyle = ToolStripLayoutStyle.HorizontalStackWithOverflow;
            if (modern) _grid.Controls.Add(_nav, 0, 0); else { _navRow.Controls.Add(_nav); _nav.BringToFront(); _nav.Dock = DockStyle.Fill; }
            _addressLabel.Visible = _mode.Visible = _go.Visible = _browse.Visible = !modern;
            _info.Dock = _splitter.Dock = modern ? DockStyle.Left : DockStyle.Right;
            UpdateFrame();
        }
        _grid.Padding = modern ? new Padding(LogicalToDeviceUnits(6), 0, LogicalToDeviceUnits(6), 0) : new Padding(LogicalToDeviceUnits(8), 1, 0, 1);
        _pages.BackColor = modern ? s.Surface : Color.White;
        _field.Restyle(modern ? new Font("Segoe UI", 10f) : Font);
        _tabBar.Height = LogicalToDeviceUnits(modern ? 40 : 25);
        _tabBar.NameButtons(L["x.menu"], L["x.close"]);
        _tabBar.Restyle();
        _status.Font = Font;
        _rail.Width = LogicalToDeviceUnits(44);
        _tabList.Font = Font;
        _tabList.Width = LogicalToDeviceUnits(S.VerticalTabsWidth);
        if (_shownTheme != null && _shownTheme != s.Theme)
            foreach (var t in _tabs) if (t.Core is { } core && AddressResolver.IsInternal(core.Source)) core.Reload();
        _shownTheme = s.Theme;
        if (IsHandleCreated) ModernRenderer.ColourFrame(Handle, s.Theme.IsDark, modern ? SkinSet.Mix(s.Back, s.BarText, 0.25) : null);
        ArrangeRetro();
    }

    /// <summary>
    /// Puts the rows in the order of the look. Windows gives a bar its window when it is first shown, and that moves the bar to another place
    /// in the list of its parent, so this comes after the bars have been shown or hidden.
    /// </summary>
    void OrderRows()
    {
        // Docking works from the last control to the first.
        Order(this, Modern ? [_body, _links, _addressRow, _menu, _tabBar, _navRow, _caption, _fullRow, _status] : [_body, _tabBar, _links, _addressRow, _navRow, _menu, _caption, _fullRow, _status]);
        // Next to the edge of the window comes the bar, then the panel, then the splitter.
        Order(_body, [_mini, _pages, _tabSplit, _tabList, _splitter, _info, _rail]);

        static void Order(Control parent, Control[] order)
        {
            if (order.Select(c => parent.Controls.GetChildIndex(c)).SequenceEqual(Enumerable.Range(0, order.Length))) return;
            for (int i = 0; i < order.Length; i++) parent.Controls.SetChildIndex(order[i], i);
            parent.PerformLayout();
        }
    }

    Bitmap Icon_(char c, int size = 16) => Glyph.Image(c, LogicalToDeviceUnits(size), _app.Skin.Text);

    void BuildRail()
    {
        _rail.SuspendLayout();
        foreach (var i in _rail.Items.Cast<ToolStripItem>().ToArray()) i.Dispose();
        _rail.Items.Clear();
        _rail.Renderer = _app.Skin.Renderer;
        int side = LogicalToDeviceUnits(36);
        _rail.ImageScalingSize = new Size(LogicalToDeviceUnits(18), LogicalToDeviceUnits(18));
        var colour = _app.Skin.BarText;
        ToolStripButton Add(string name, string text, Image image, Action click, bool bottom = false)
        {
            var b = new ToolStripButton(text, image, (_, _) => click())
            {
                Name = name, ToolTipText = text, AccessibleName = text, DisplayStyle = ToolStripItemDisplayStyle.Image, AutoSize = false, Size = new Size(side, side),
                Margin = new Padding((_rail.Width - side) / 2, 2, 0, 2), Alignment = bottom ? ToolStripItemAlignment.Right : ToolStripItemAlignment.Left,
            };
            _rail.Items.Add(b);
            return b;
        }
        Image G(char c) => Glyph.Image(c, LogicalToDeviceUnits(18), colour);
        Add("bookmarks", L.Plain("f0mnuBmk0"), G(Glyph.Bookmarks), () => TogglePanel("bookmarks"));
        Add("online", L["x.online"], G(Glyph.Cloud), ToggleOnlineBookmarks);
        Add("history", L.Plain("mstb17"), G(Glyph.History), () => TogglePanel("history"));
        Add("info", L["x.thisPage"], G(Glyph.Info), () => TogglePanel("info"));
        Add("download", L["x.downloads"], G(Glyph.Download), () => _active?.Core?.OpenDefaultDownloadDialog());
        Add("mini", "MiniBrowser", G(Glyph.Mini), () => PressButton("MiniBrowser"));
        _rail.Items.Add(new ToolStripSeparator());
        foreach (var url in S.WebPanels.Where(u => u != OnlineBookmarks))
        {
            var b = Add("web:" + url, new Uri(url).Host, _app.Icons.For(url), () => { if (_info.Visible && _info.Page == "web:" + url) ShowWebInfo(false); else ShowWebPanel(url); });
            b.Tag = url;
        }
        Add("add", L["x.addPanel"], G(Glyph.Add), AddWebPanel);
        // At the bottom, the last one first.
        Add("options", L.Plain("f0mnuEdit8"), G(Glyph.Settings), ShowOptions, true);
        Add("themes", L["x.themes"], G(Glyph.Themes), ShowThemes, true);
        Add("extensions", L["x.extensions"], G(Glyph.Extensions), ShowExtensions, true);
        _rail.OverflowButton.DropDown.Renderer = _app.Skin.Renderer;
        _rail.ResumeLayout();
    }

    void TogglePanel(string page)
    {
        if (_info.Visible && _info.Page == page) ShowWebInfo(false); else ShowInfo(page);
    }

    /// <summary>The user's list on the site, for when the extension that shows it in the panel is off, removed or, in a private window, not there.</summary>
    internal const string OnlineBookmarks = "https://bookmarks.netsurferbrowser.com/bookmarks";

    Extension? BookmarksExtension => IsPrivate ? null : _app.Extensions.Items.FirstOrDefault(x => x.From == "netsurfer-bookmarks" && x.Enabled);
    bool OnlineBookmarksShown => _info.Visible && (_info.Page == "web:" + OnlineBookmarks || BookmarksExtension is { } x && _info.Page == "ext:" + x.Id);

    /// <summary>The panel of the extension does not notice a sign-in in a tab, or what the sync has sent.</summary>
    void RefreshOnlineBookmarks(bool onlySignIn)
    {
        if (BookmarksExtension is not { } x || !_info.Visible || _info.Page != "ext:" + x.Id || _info.View.CoreWebView2 is not { } core) return;
        _ = core.ExecuteScriptAsync(onlySignIn ? "if (document.getElementById('login')?.hidden === false) document.getElementById('refresh')?.click()" : "document.getElementById('refresh')?.click()");
    }

    void ToggleOnlineBookmarks()
    {
        // The user may have changed something there, or signed in.
        _app.Sync.Soon(TimeSpan.FromSeconds(3));
        if (OnlineBookmarksShown) { ShowWebInfo(false); return; }
        if (BookmarksExtension is { } x) { ShowExtensionPanel(x, x.Page("sidepanel.html"), false); return; }
        _info.Width = LogicalToDeviceUnits(Math.Max(S.WebInfoWidth, 380));
        _info.ShowPage("web:" + OnlineBookmarks, OnlineBookmarks, L["x.online"]);
        ShowWebInfo(true);
    }

    ToolStripMenuItem SyncMenu()
    {
        var state = Item("");
        state.Enabled = false;
        var now = Item(L["x.sync.now"], async () => { var r = await _app.Sync.SyncAsync(true); if (r == OnlineSync.Result.NotSignedIn) ShowOnlineBookmarks(); });
        var menu = SubMenu(L["x.sync"], Item(L["x.sync.on"], ToggleSync, "", () => _app.Sync.On), now, Sep(), state);
        menu.DropDownOpening += (_, _) => { now.Enabled = _app.Sync.On; state.Text = _app.Sync.Status; };
        return menu;
    }

    async void ToggleSync()
    {
        if (_app.Sync.On) { _app.Sync.Turn(false); return; }
        if (MessageBox.Show(this, L["x.sync.ask"], L["x.online"], MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        _app.Sync.Turn(true);
        if (await _app.Sync.SyncAsync(true) == OnlineSync.Result.NotSignedIn && !IsDisposed) ShowOnlineBookmarks();
    }

    void ShowOnlineBookmarks() { if (!OnlineBookmarksShown) ToggleOnlineBookmarks(); }

    void OnSynced(bool changedOnline)
    {
        if (IsDisposed || IsPrivate) return;
        Note(_app.Sync.Status);
        UpdateChrome();
        if (changedOnline) RefreshOnlineBookmarks(false);
        // The site reloads its list for this message, which its own extension sends too.
        if (changedOnline && _info.Page == "web:" + OnlineBookmarks && _info.View.CoreWebView2 is { } core && core.Source.StartsWith("https://bookmarks.netsurferbrowser.com/", StringComparison.Ordinal))
            _ = core.ExecuteScriptAsync("window.postMessage({ source: 'netsurfer-extension', type: 'bookmarks-changed' }, location.origin)");
    }

    internal void AddWebPanel()
    {
        if (_active is not { } t || !AddressResolver.IsWeb(t.Url) || AddressResolver.IsInternal(t.Url)) { Say(L["x.addPanelHow"]); return; }
        if (!S.WebPanels.Contains(t.Url)) { S.WebPanels.Add(t.Url); PanelsChanged(); }
        ShowWebPanel(t.Url);
    }

    void PanelsChanged()
    {
        _app.SaveSettings();
        foreach (var w in _app.Windows) w.BuildRail();
    }

    void ShowWebPanel(string url)
    {
        _info.Width = LogicalToDeviceUnits(S.WebInfoWidth);
        _info.ShowPage("web:" + url, url, new Uri(url).Host);
        ShowWebInfo(true);
    }

    // ---- Extensions ----

    internal void ShowExtensionPanel(Extension x, string url, bool toggle)
    {
        if (toggle && _info.Visible && _info.Page == "ext:" + x.Id) { ShowWebInfo(false); return; }
        _info.Width = LogicalToDeviceUnits(Math.Max(S.WebInfoWidth, 380)); // extensions count on the width that Chrome gives them
        _info.ShowPage("ext:" + x.Id, url, x.Name);
        ShowWebInfo(true);
    }

    internal void ExtensionStopped(string id) { if (_info.Page == "ext:" + id) ShowWebInfo(false); }

    internal void OpenPage(string url)
    {
        var tab = AddTab(true);
        tab.Navigate(new Address(AddressKind.Navigate, url));
        _ = StartAsync(tab);
    }

    void FillExtensions()
    {
        if (IsDisposed) return;
        _ext.SuspendLayout();
        foreach (var i in _ext.Items.Cast<ToolStripItem>().ToArray()) i.Dispose();
        _ext.Items.Clear();
        int size = LogicalToDeviceUnits(18);
        _ext.ImageScalingSize = new Size(size, size);
        var add = new AddExtensionButton(L["x.ext.add"]) { Name = "add", Image = Icon_(Glyph.Add, 18), Visible = false };
        add.Click += (_, _) => { if (_active is { } t) InstallFromStore(t.Url); };
        if (IsPrivate) _ext.Items.Add(new PrivateBadge(BadgeText) { ToolTipText = L["x.priv.kept"], AccessibleName = L["x.privateTitle"] });
        _ext.Items.Add(add);
        if (!IsPrivate)
            foreach (var x in _app.Extensions.Items.Where(x => x is { Enabled: true, ShowButton: true }))
            {
                var b = new ExtensionButton(x) { Padding = new Padding(LogicalToDeviceUnits(4)) };
                b.Click += (_, _) => _ = _app.Extensions.PressAsync(x, this, RectangleToScreen_(b));
                _ext.Items.Add(b);
            }
        var all = new ToolStripButton(L["x.extensions"], Icon_(Glyph.Extensions, 18), (_, _) => ShowExtensions())
        {
            Name = "extensions", DisplayStyle = ToolStripItemDisplayStyle.Image, ToolTipText = L["x.extensions"], Padding = new Padding(LogicalToDeviceUnits(4)),
        };
        _ext.Items.Add(all);
        _ext.ResumeLayout();
        ShowStoreButton();
    }

    /// <summary>A small window needs the room for the Location box.</summary>
    string BadgeText => L[ClientSize.Width < LogicalToDeviceUnits(720) ? "x.private" : "x.privateTitle"];

    void FitBadge()
    {
        if (IsPrivate && _ext?.Items.OfType<PrivateBadge>().FirstOrDefault() is { } b && b.Text != BadgeText) b.Text = BadgeText;
    }

    static Rectangle RectangleToScreen_(ToolStripItem i) => i.Owner is { } o ? o.RectangleToScreen(i.Bounds) : Rectangle.Empty;

    void ShowStoreButton()
    {
        if (_ext.Items["add"] is not { } add) return;
        bool on = !IsPrivate && _active is { } t && Crx.FromStore(t.Url) is { } s && _app.Extensions.Items.All(x => x.Id != s.Id);
        if (add.Available != on) add.Available = on;
    }

    internal async void InstallFromStore(string link)
    {
        if (_ext.Items["add"] is { } b) b.Enabled = false;
        try
        {
            _statusText.Text = L["x.ext.loading"];
            if (await _app.Extensions.InstallFromStoreAsync(link) is { } name && !IsDisposed) _statusText.Text = string.Format(L["x.ext.added"], name);
            else if (!IsDisposed) UpdateChrome();
        }
        catch (Exception e) when (e is FormatException or IOException or HttpRequestException or TaskCanceledException or UnauthorizedAccessException or COMException or InvalidOperationException or ArgumentException)
        {
            if (!IsDisposed) MessageBox.Show(this, string.Format(L["x.ext.failed"], e.Message), "NetSurfer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { if (!IsDisposed && _ext.Items["add"] is { } again) again.Enabled = true; }
    }

    internal void ShowExtensions()
    {
        using var f = new ExtensionsForm(_app, this);
        f.ShowDialog(this);
    }

    internal void ShowThemes()
    {
        NsDialog.ShowAgain(this, () => new ThemeForm(_app));
    }

    // ---- The menu behind the star ----

    void ShowMainMenu()
    {
        var menu = NewPopup(_app);
        menu.Items.AddRange(MakeMenus());
        menu.Closed += (_, _) => { if (IsHandleCreated) BeginInvoke(() => { menu.Dispose(); }); };
        Popup = menu;
        var b = _tabBar.MenuButton;
        menu.Show(_tabBar, new Point(b.Bounds.Left, b.Bounds.Bottom));
    }

    ToolStripMenuItem ThemeMenu()
    {
        var m = SubMenu(L["x.themes"], Sep());
        m.DropDownOpening += (_, _) =>
        {
            Clear(m);
            var names = _app.Settings.OwnThemes.Concat(Theme.BuiltIn).Select(t => t.Name).Distinct().ToList();
            m.DropDownItems.Add(ThemeItem(Theme.Automatic, L["x.theme.auto"]));
            foreach (var n in names) m.DropDownItems.Add(ThemeItem(n, n.Replace("&", "&&")));
            m.DropDownItems.AddRange([Sep(), Item(L["x.themesEdit"], ShowThemes)]);
        };
        return m;
        ToolStripMenuItem ThemeItem(string name, string text)
        {
            // The change rebuilds the menus, so the menu has to be closed first.
            var i = Item(text, () => BeginInvoke(() => _app.UseTheme(name)));
            i.Checked = S.Theme == name;
            return i;
        }
    }

    // ---- The window frame ----

    bool Framed => _ownFrame && FormBorderStyle != FormBorderStyle.None;

    void UpdateFrame()
    {
        if (IsHandleCreated) SetWindowPos(Handle, 0, 0, 0, 0, 0, 0x37); // the frame has changed; size, place, order and focus stay
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UpdateFrame();
        var s = _app.Skin;
        ModernRenderer.ColourFrame(Handle, s.Theme.IsDark, s.Modern ? SkinSet.Mix(s.Back, s.BarText, 0.25) : null);
        SquareWindow();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        FitBadge();
        if (_tabBar == null) return;
        bool max = WindowState == FormWindowState.Maximized;
        _tabBar.ShowMaximized(max);
        _caption.Maximized = max;
        FitFrame();
    }

    protected override void WndProc(ref Message m)
    {
        const int CalcSize = 0x83, HitTest = 0x84, RightUp = 0xA5, Client = 1, Caption = 2;
        if (!Framed) { base.WndProc(ref m); return; }
        switch (m.Msg)
        {
            case CalcSize when m.WParam != 0:
                // Windows makes room for its title bar. Give that room back, but keep the borders at the sides.
                int top = Marshal.ReadInt32(m.LParam, 4);
                base.WndProc(ref m);
                Marshal.WriteInt32(m.LParam, 4, top + (IsZoomed(Handle) ? FrameSize : 0));
                m.Result = 0;
                return;
            case HitTest:
                base.WndProc(ref m);
                if (m.Result != Client) return;
                long at = m.LParam;
                var p = PointToClient(new Point((short)at, (short)(at >> 16)));
                if (!Modern) { m.Result = FramePart(p); return; }
                if (p.Y >= _tabBar.Bottom || !_tabBar.Visible) return;
                bool edge = p.Y < LogicalToDeviceUnits(4) && !IsZoomed(Handle);
                int corner = LogicalToDeviceUnits(12);
                m.Result = !edge ? Caption : p.X < corner ? 13 : p.X > ClientSize.Width - corner ? 14 : 12;
                return;
            case RightUp when m.WParam == Caption && Modern:
                long where = m.LParam;
                BarRightClicked(_tabBar, _tabBar.PointToClient(new Point((short)where, (short)(where >> 16))));
                return;
        }
        base.WndProc(ref m);
    }

    /// <summary>A maximized window is bigger than the screen by its border.</summary>
    int FrameSize => GetSystemMetricsForDpi(33, (uint)DeviceDpi) + GetSystemMetricsForDpi(92, (uint)DeviceDpi);

    [DllImport("user32")] static extern bool IsZoomed(nint h);
    [DllImport("user32")] static extern int GetSystemMetricsForDpi(int what, uint dpi);
    [DllImport("user32")] static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int t, uint flags);
}

/// <summary>The toolbar button of an extension, with its badge.</summary>
/// <summary>Says in every look that the window is private. Its colour is the same in all themes, so that it is always recognised.</summary>
sealed class PrivateBadge(string text) : ToolStripLabel(text)
{
    public static readonly Color Back = Color.FromArgb(0x7B, 0x2C, 0xBF);

    int Px(int n) => Owner?.LogicalToDeviceUnits(n) ?? n;

    public override Size GetPreferredSize(Size constrainingSize)
    {
        using var bold = new Font(Font, FontStyle.Bold);
        var s = TextRenderer.MeasureText(Text, bold);
        return new Size(s.Width + Px(14), s.Height + Px(8));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        using var bold = new Font(Font, FontStyle.Bold);
        var r = new Rectangle(Px(2), Px(1), Width - Px(4), Height - Px(2));
        e.Graphics.Round(r, Px(Owner?.Renderer is ModernRenderer ? 6 : 2), Back);
        TextRenderer.DrawText(e.Graphics, Text, bold, r, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }
}

sealed class ExtensionButton : ToolStripButton
{
    public ExtensionButton(Extension x)
    {
        Extension = x;
        Name = x.Id;
        Text = AccessibleName = x.Name;
        ToolTipText = x.Name + (x.Badge.Length > 0 ? $" ({x.Badge})" : "");
        Image = x.Icon ?? Assets.Image("star_blue.png");
        DisplayStyle = ToolStripItemDisplayStyle.Image;
        Tag = x;
    }

    public Extension Extension { get; }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Extension.Badge.Length == 0 || Owner == null) return;
        using var f = new Font("Segoe UI", Owner.LogicalToDeviceUnits(9), FontStyle.Bold, GraphicsUnit.Pixel);
        var text = TextRenderer.MeasureText(e.Graphics, Extension.Badge, f, Size.Empty, TextFormatFlags.NoPadding);
        int w = Math.Min(Width, Math.Max(text.Width + Owner.LogicalToDeviceUnits(5), text.Height)), h = text.Height;
        var r = new Rectangle(Width - w, Height - h, w, h);
        e.Graphics.Round(r, Owner.LogicalToDeviceUnits(3), Extension.BadgeColor);
        TextRenderer.DrawText(e.Graphics, Extension.Badge, f, r, SkinSet.ReadableOn(Color.White, Extension.BadgeColor), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}
