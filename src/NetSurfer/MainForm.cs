using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Net.NetworkInformation;
using Microsoft.Web.WebView2.Core;
using NetSurfer.Core;

namespace NetSurfer;

enum ScreenMode { Normal, FullScreen, Theater }

/// <summary>The browser window. The menus are in MainForm.Menus.cs.</summary>
sealed partial class MainForm : Form
{
    readonly NsApp _app;
    readonly List<BrowserTab> _tabs = [];
    readonly Stack<string> _closed = new();
    BrowserTab? _active;

    readonly MenuStrip _menu = new() { GripStyle = ToolStripGripStyle.Hidden, CanOverflow = true };
    readonly MarblePanel _navRow, _addressRow;
    readonly ToolStrip _nav = NewBar(), _go = NewBar(), _links = NewBar(), _full = NewBar();
    readonly LogoBox _logo = new(), _fullLogo = new();
    readonly MarblePanel _fullRow;
    readonly Label _addressLabel = new() { AutoSize = true, BackColor = Color.Transparent, Anchor = AnchorStyles.Left };
    readonly ComboBox _mode = new SafeComboBox() { DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left };
    readonly ComboBox _address = new SafeComboBox() { Anchor = AnchorStyles.Left | AnchorStyles.Right, MaxDropDownItems = 20, AutoCompleteSource = AutoCompleteSource.CustomSource, AutoCompleteMode = AutoCompleteMode.Suggest };
    readonly TabStrip _tabBar;
    readonly Panel _body = new() { Dock = DockStyle.Fill };
    readonly Panel _pages = new() { Dock = DockStyle.Fill, BackColor = Color.White };
    readonly Splitter _splitter = new() { Dock = DockStyle.Right, Width = 5, MinExtra = 200, MinSize = 160 };
    readonly WebInfoPanel _info;
    readonly MiniBrowser _mini;
    // No sizing grip: the last item disappears when it would touch it.
    readonly StatusStrip _status = new() { SizingGrip = false, ShowItemToolTips = true };
    readonly ToolStripStatusLabel _shield = new() { Visible = false }, _stateIcon = new(), _statusText = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    readonly ToolStripStatusLabel _key = new(), _online = new(), _mail = new() { IsLink = true, LinkColor = Color.Navy };
    readonly BusyLabel _busy = new();
    readonly ToolTip _tips = new();

    ScreenMode _screen;
    bool _pageFullScreen, _editingAddress, _changingMode;
    Rectangle _normalBounds;
    bool _wasMaximized;
    string? _blockedPopup;

    public MainForm(NsApp app, bool isPrivate, string startUrl)
    {
        _app = app;
        IsPrivate = isPrivate;
        SuspendLayout();
        Icon = Assets.AppIcon;
        KeyPreview = true;
        MinimumSize = LogicalToDeviceUnits(new Size(420, 320));

        _navRow = new MarblePanel(() => _app.Skin) { Dock = DockStyle.Top };
        _addressRow = new MarblePanel(() => _app.Skin) { Dock = DockStyle.Top };
        _fullRow = new MarblePanel(() => _app.Skin) { Dock = DockStyle.Top, Visible = false };
        _tabBar = new TabStrip(() => _app.Skin, app.Lang.Plain("x.newTab"), NameOf) { Dock = DockStyle.Top };
        _tabList = new TabList(() => _app.Skin, NameOf, app.Lang.Plain("x.newTab")) { Dock = DockStyle.Left, Visible = false, Width = LogicalToDeviceUnits(app.Settings.VerticalTabsWidth) };
        _field = new AddressField(() => _app.Skin, _address) { Anchor = AnchorStyles.Left | AnchorStyles.Right };
        _info = new WebInfoPanel(app, isPrivate) { Dock = DockStyle.Right, Visible = false };
        _mini = new MiniBrowser(app, isPrivate) { Visible = false };

        BuildAddressRow();
        HookRetro();
        _nav.Dock = _full.Dock = DockStyle.Fill;
        _logo.Dock = _fullLogo.Dock = DockStyle.Right;
        _navRow.Controls.AddRange([_nav, _logo]);
        _fullRow.Controls.AddRange([_full, _fullLogo]);
        _body.Controls.AddRange([_pages, _tabSplit, _tabList, _splitter, _info, _rail]);
        _body.Controls.Add(_mini);
        _status.Items.AddRange([_stateIcon, _statusText, _shield, _key, _busy, _zoom, _online, _mail]);
        // Docking works from the last control to the first.
        Controls.AddRange([_body, _tabBar, _links, _addressRow, _navRow, _menu, _caption, _fullRow, _status]);
        MainMenuStrip = _menu;
        _links.Dock = DockStyle.Top;

        Rebuild();
        RestoreBounds_();
        HookEvents();
        ShowOnline();
        ResumeLayout(true);
        OpenTab(startUrl, true);
    }

    public bool IsPrivate { get; }
    public BrowserTab? ActiveTab => _active;
    public IReadOnlyList<BrowserTab> Tabs => _tabs;
    internal WebInfoPanel Info => _info;
    internal MiniBrowser Mini => _mini;
    internal ScreenMode Screen_ => _screen;
    internal bool KeyShown => _key.Available;
    internal string StatusText => _statusText.Text ?? "";
    internal ComboBox AddressBox => _address;
    internal ComboBox ModeBox => _mode;
    Lang L => _app.Lang;
    Settings S => _app.Settings;

    static ToolStrip NewBar() => new() { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(3, 0, 3, 0) };

    // ---- Building ----

    void BuildAddressRow()
    {
        for (int i = 0; i < 7; i++) _grid.ColumnStyles.Add(i == 2 ? new ColumnStyle(SizeType.Percent, 100) : new ColumnStyle(SizeType.AutoSize));
        _grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        foreach (var bar in new[] { _go, _browse, _ext })
        {
            bar.Dock = DockStyle.None;
            bar.Anchor = AnchorStyles.Left;
            bar.CanOverflow = false;
            bar.Margin = Padding.Empty;
        }
        // Column 0 is for the buttons, in the modern look.
        _grid.Controls.Add(_addressLabel, 1, 0);
        _grid.Controls.Add(_field, 2, 0);
        _grid.Controls.Add(_go, 3, 0);
        _grid.Controls.Add(_mode, 4, 0);
        _grid.Controls.Add(_browse, 5, 0);
        _grid.Controls.Add(_ext, 6, 0);
        _addressRow.Controls.Add(_grid);
    }

    /// <summary>Fills in everything that depends on language, skin or settings.</summary>
    void Rebuild()
    {
        SuspendLayout();
        foreach (ToolStrip bar in new ToolStrip[] { _menu, _nav, _go, _browse, _links, _full, _tabBar, _status, _ext, _rail }) bar.Renderer = _app.Skin.Renderer;
        BackColor = _splitter.BackColor = _tabSplit.BackColor = _app.Skin.Face;
        Arrange();

        int star = LogicalToDeviceUnits(24), small = LogicalToDeviceUnits(16);
        _nav.ImageScalingSize = Modern ? new Size(small, small) : new Size(star, star);
        _links.ImageScalingSize = _go.ImageScalingSize = _full.ImageScalingSize = _menu.ImageScalingSize = _status.ImageScalingSize = new Size(small, small);

        BuildMenus();
        BuildNavigation();
        BuildFullBar();
        FillLinks();
        FillExtensions();
        BuildRail();

        _go.Items.Clear();
        _browse.Items.Clear();
        _go.Items.Add(new ToolStripButton(L["f0initRebar3"], null, (_, _) => GoFromBox()) { ToolTipText = L["f0initRebar4"], Padding = new Padding(LogicalToDeviceUnits(4), 0, LogicalToDeviceUnits(4), 0) });
        _browse.Items.Add(new ToolStripButton(L["f0initRebar1"], null, (_, _) => OpenLocation()) { ToolTipText = L["f0initRebar2"], Padding = new Padding(LogicalToDeviceUnits(4), 0, LogicalToDeviceUnits(4), 0) });

        _changingMode = true;
        int mode = Math.Max(0, _mode.SelectedIndex);
        _mode.Items.Clear();
        _mode.Items.AddRange([L["x.urlMode"], L["x.searchMode"], L["x.hideMe"]]);
        _mode.SelectedIndex = mode;
        _mode.Width = LogicalToDeviceUnits(118);
        _mode.DropDownWidth = LogicalToDeviceUnits(220);
        _changingMode = false;
        _tips.SetToolTip(_mode, L["x.modeTip"]);
        _tips.SetToolTip(_address, L["x.addressTip"]);
        _mode.AccessibleName = L["x.modeTip"];
        _address.AccessibleName = L["x.addressTip"];
        _logo.AccessibleName = "NetSurfer";

        int navHeight = S.ButtonStyle == ButtonStyle.IconsAndText ? 48 : 40;
        _navRow.Height = LogicalToDeviceUnits(navHeight);
        _logo.Width = _navRow.Height * 90 / 46;
        _logo.Retro = _fullLogo.Retro = !Modern;
        _addressRow.Height = LogicalToDeviceUnits(Modern ? 42 : 27);
        _fullRow.Height = LogicalToDeviceUnits(28);
        _fullLogo.Width = _fullRow.Height * 90 / 46;

        _stateIcon.Image = IdleIcon;
        _key.Image = Assets.Image("key.png");
        _busy.Width = LogicalToDeviceUnits(110);
        _busy.ToolTipText = "NetSurfer";
        _mail.Text = "Email";
        _mail.ToolTipText = "mailto:";
        _mail.IsLink = Modern;
        _mail.BorderSides = _online.BorderSides = Modern ? ToolStripStatusLabelBorderSides.None : ToolStripStatusLabelBorderSides.All;
        _mail.BorderStyle = Border3DStyle.RaisedInner;
        _online.BorderStyle = Border3DStyle.SunkenOuter;
        _online.AutoSize = Modern;
        if (!Modern) _online.Width = LogicalToDeviceUnits(54);
        _mail.Margin = _online.Margin = Modern ? new Padding(0, 3, 0, 2) : new Padding(LogicalToDeviceUnits(3), 2, 0, 2);
        _info.Rebuild();
        _mini.Rebuild();
        ShowBars();
        ResumeLayout(true);
        Invalidate(true);
        UpdateChrome();
    }

    void BuildNavigation()
    {
        _nav.SuspendLayout();
        _nav.Items.Clear();
        foreach (var key in Modern ? S.ModernButtons : S.ToolbarButtons)
        {
            if (key == "|") { _nav.Items.Add(Modern ? new ToolStripSeparator() : new ToolStripSeparator { AutoSize = false, Size = LogicalToDeviceUnits(new Size(18, S.ButtonStyle == ButtonStyle.IconsAndText ? 46 : 38)) }); continue; }
            var (caption, tip) = ButtonText(key);
            ToolStripItem item;
            if (key is "Back" or "Forward" or "Reload" or "Search" or "Print" or "Translate!")
            {
                var split = new ToolStripSplitButton(caption);
                split.ButtonClick += (_, _) => PressButton(key);
                split.DropDown.Renderer = _app.Skin.Renderer;
                split.DropDownItems.Add("-");
                split.DropDownOpening += (_, _) => FillButtonMenu(key, split);
                item = split;
            }
            else
            {
                item = new ToolStripButton(caption);
                item.Click += (_, _) => PressButton(key);
            }
            item.Name = key;
            item.ToolTipText = tip;
            item.AccessibleName = caption;
            item.Image = Assets.Image("star_blue.png");
            item.TextImageRelation = TextImageRelation.ImageAboveText;
            if (Modern)
            {
                item.Image = Icon_(Glyph.ForButton(key));
                item.DisplayStyle = ToolStripItemDisplayStyle.Image;
                item.Padding = new Padding(LogicalToDeviceUnits(5));
                if (item is ToolStripSplitButton arrow) arrow.DropDownButtonWidth = LogicalToDeviceUnits(12);
            }
            else item.DisplayStyle = S.ButtonStyle switch
            {
                ButtonStyle.Icons => ToolStripItemDisplayStyle.Image,
                ButtonStyle.Text => ToolStripItemDisplayStyle.Text,
                _ => ToolStripItemDisplayStyle.ImageAndText,
            };
            if (!Modern)
            {
                if (S.ButtonStyle == ButtonStyle.Text) (item.Padding, item.Margin) = (new Padding(LogicalToDeviceUnits(4), 0, LogicalToDeviceUnits(4), 0), new Padding(0, LogicalToDeviceUnits(7), 0, LogicalToDeviceUnits(7)));
                if (item is ToolStripSplitButton arrow) arrow.DropDownButtonWidth = LogicalToDeviceUnits(13);
            }
            _nav.Items.Add(item);
        }
        _nav.ResumeLayout();
    }

    (string Caption, string Tip) ButtonText(string key) => ButtonText(L, key);

    internal static (string Caption, string Tip) ButtonText(Lang l, string key)
    {
        int n = Array.IndexOf(["Back", "Forward", "Stop", "Reload", "Home", "Search", "Print", "FullScreen", "History", "Translate!", "MiniBrowser", "WebInfo"], key);
        return (l[$"mstb{n * 2 + 1}"], l[$"mstb{n * 2 + 2}"]);
    }

    void BuildFullBar()
    {
        _full.Items.Clear();
        foreach (var key in new[] { "Back", "Forward", "Stop", "Reload" })
        {
            var (caption, tip) = ButtonText(key);
            _full.Items.Add(new ToolStripButton(caption, Modern ? Icon_(Glyph.ForButton(key)) : Assets.Image("star_blue.png"), (_, _) => PressButton(key)) { Name = key, ToolTipText = tip, DisplayStyle = BarStyle });
        }
        _full.Items.Add(new ToolStripSeparator());
        _full.Items.Add(new ToolStripButton(L["f0initRebar5"], Modern ? Icon_(Glyph.FullScreen) : Assets.Image("star_blue.png"), (_, _) => SetScreen(ScreenMode.Normal)) { ToolTipText = L["f0initRebar6"], DisplayStyle = BarStyle });
    }

    ToolStripItemDisplayStyle BarStyle => !Modern && S.ButtonStyle == ButtonStyle.Text ? ToolStripItemDisplayStyle.Text : ToolStripItemDisplayStyle.ImageAndText;
    /// <summary>The icon in the status bar for a page without one.</summary>
    Image IdleIcon => Assets.Image(Modern ? "ns.png" : "retro_state.png");

    void FillLinks()
    {
        _links.SuspendLayout();
        _links.Items.Clear();
        if (!Modern) _links.Items.Add(new ToolStripLabel(L["x.linksLabel"]) { Overflow = ToolStripItemOverflow.Never });
        foreach (var link in _app.Links)
        {
            var b = new ToolStripButton(Short(link.Name, 40), Modern ? _app.Icons.For(link.Url) : Assets.Image("retro_link.png"))
            {
                ToolTipText = link.Tip.Length > 0 ? $"{link.Tip}\n{link.Url}" : link.Url,
                Overflow = ToolStripItemOverflow.AsNeeded,
                Tag = link,
                Padding = Modern ? new Padding(LogicalToDeviceUnits(4), LogicalToDeviceUnits(3), LogicalToDeviceUnits(4), LogicalToDeviceUnits(3)) : new Padding(LogicalToDeviceUnits(3), 0, LogicalToDeviceUnits(3), 0),
            };
            b.MouseUp += (_, e) => { if (e.Button == MouseButtons.Middle) OpenTab(link.Url, false); };
            b.Click += (_, _) => Navigate(link.Url);
            _links.Items.Add(b);
        }
        _links.OverflowButton.DropDown.Renderer = _app.Skin.Renderer;
        _links.ResumeLayout();
    }

    internal static string Short(string s, int max) => (s.Length > max ? s[..(max - 3)] + "..." : s).Replace("&", "&&");

    void HookEvents()
    {
        _app.BookmarksChanged += FillBookmarkMenu;
        _app.Sync.Finished += OnSynced;
        _app.LinksChanged += FillLinks;
        _app.SettingsChanged += Rebuild;
        _app.Extensions.Changed += FillExtensions;
        NetworkChange.NetworkAvailabilityChanged += OnNetwork;

        HookRightClicks();
        HookTabs();
        _tabBar.MenuClicked += ShowMainMenu;
        _field.IconClicked += () => TogglePanel("info");
        _field.StarClicked += StarClicked;
        _field.ShieldClicked += () => ShieldClicked(_field, new Point(_field.Width - LogicalToDeviceUnits(64), _field.Height + LogicalToDeviceUnits(4)));
        _noteTimer.Tick += (_, _) => { _noteTimer.Stop(); _note = ""; UpdateChrome(); };
        Disposed += (_, _) => { _noteTimer.Dispose(); _starTip.Dispose(); };
        _logo.Click += (_, _) => Navigate("https://netsurferbrowser.com/");
        _status.ItemClicked += (_, e) =>
        {
            if (e.ClickedItem == _mail) Shell("mailto:");
            else if (e.ClickedItem == _shield) ShieldClicked(_status, new Point(_shield.Bounds.Left, 0));
            else if (e.ClickedItem == _zoom) SetZoom(1);
            else if (e.ClickedItem == _statusText && _blockedPopup is { } url) { _blockedPopup = null; OpenTab(url, true); }
        };
        _mode.SelectionChangeCommitted += (_, _) => ModeChosen();
        _address.KeyDown += AddressKeyDown;
        _address.SelectionChangeCommitted += (_, _) => { if (_address.SelectedItem is string s) BeginInvoke(() => { _address.Text = s; GoFromBox(); }); };
        _address.DropDown += (_, _) => FillAddressList();
        _address.TextUpdate += (_, _) => _editingAddress = true;
        _address.GotFocus += (_, _) => BeginInvoke(_address.SelectAll);
        _address.LostFocus += (_, _) => { if (!_address.DroppedDown && _address.Text.Length == 0) { _editingAddress = false; UpdateChrome(); } };
        _info.CloseClicked += () => ShowWebInfo(false);
        _info.OpenInWindow += Navigate;
        _info.OpenInTab += OpenPage;
        _info.Command += (nic, source) => RunNic(nic, source);
        _info.PageRequested += ShowInfo;
        _info.KeyPressed = HandleKey;
        _mini.KeyPressed = HandleKey;
        _mini.CloseClicked += () => ShowMini(false);
        _mini.Command += (nic, source) => RunNic(nic, source);
        _mini.OpenInWindow += url => OpenTab(url, true);
        _splitter.SplitterMoved += (_, _) => { if (!_info.Comparing) S.WebInfoWidth = _info.Width * 96 / DeviceDpi; };
        DpiChanged += (_, _) => BeginInvoke(Rebuild);
    }

    void OnNetwork(object? sender, NetworkAvailabilityEventArgs e) { if (IsHandleCreated) BeginInvoke(ShowOnline); }

    void ShowOnline()
    {
        bool on = NetworkInterface.GetIsNetworkAvailable();
        _online.Image = Assets.Image(on ? "online.png" : "offline.png");
        _online.ToolTipText = _online.AccessibleName = L[on ? "x.online" : "x.offline"];
    }

    // ---- Tabs ----

    public void NewTab()
    {
        OpenTab(AddressResolver.Start, true, false);
        _address.Focus();
    }

    /// <param name="join">The new tab goes into the group of the active one.</param>
    public BrowserTab OpenTab(string? text, bool activate, bool join = true)
    {
        var tab = AddTab(activate, join);
        if (!string.IsNullOrEmpty(text)) Go(tab, text, false);
        _ = StartAsync(tab);
        return tab;
    }

    BrowserTab AddTab(bool activate, bool join = true)
    {
        var tab = MakeTab();
        int at = _active == null ? _tabs.Count : _tabs.IndexOf(_active) + 1;
        if (join) tab.Group = _active?.Group;
        else if (_active?.Group is { } g) at = _tabs.FindLastIndex(t => t.Group == g) + 1;
        _tabs.Insert(at, tab);
        SyncTabs();
        if (activate || _active == null) Activate(tab);
        return tab;
    }

    BrowserTab MakeTab()
    {
        var tab = new BrowserTab(_app, IsPrivate);
        tab.Changed += OnTabChanged;
        tab.NewWindow += OnNewWindow;
        tab.BlockedChanged += t => { if (t == _active) UpdateShield(); };
        tab.CloseRequested += CloseTab;
        tab.SearchRequested += (t, text) => Go(t, text, false);
        tab.Command += (t, nic, source) => { if (t == _active) RunNic(nic, source); };
        tab.FullScreenChanged += t => { if (t == _active) SetPageFullScreen(t.Core?.ContainsFullScreenElement == true); };
        tab.Finished += (t, _) => { if (t == _active) PageFinished(); };
        tab.View.ZoomFactorChanged += (_, _) => { if (tab == _active) UpdateChrome(); };
        tab.View.KeyDown += (_, e) => { if (HandleKey(e.KeyData)) e.Handled = true; };
        _pages.Controls.Add(tab.View);
        return tab;
    }

    async Task<bool> StartAsync(BrowserTab tab)
    {
        try { await tab.InitAsync(); return tab.Core != null; }
        catch (ObjectDisposedException) { return false; }
        catch (InvalidOperationException) when (IsDisposed || !_tabs.Contains(tab)) { return false; }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or WebView2RuntimeNotFoundException or InvalidOperationException or UnauthorizedAccessException)
        {
            if (!IsDisposed && _tabs.Contains(tab))
                MessageBox.Show(this, $"{L["x.engineFailed"]}\n\n{e.Message}", "NetSurfer", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    public void Activate(BrowserTab tab)
    {
        if (_active == tab) return;
        var old = _active;
        _active = tab;
        _editingAddress = false;
        _blockedPopup = null;
        bool wake = tab.Sleeping;
        if (wake) 
        {
            tab.Wake();
            // The Location box would search for the address of an extension.
            if (tab.Url.StartsWith("chrome-extension:", StringComparison.Ordinal)) tab.Navigate(new Address(AddressKind.Navigate, tab.Url)); else Go(tab, tab.Url, false);
        }
        tab.View.Visible = true;
        tab.View.BringToFront();
        if (old != null) { old.View.Visible = false; _tabBar.Show(old, false); }
        if (tab.Group is { Collapsed: true } g) g.Collapsed = false;
        SyncTabs();
        OnTabChanged(tab);
        if (_info.Visible && !_info.Comparing) { _info.PageChanged(InfoFor(tab)); ReadSite(); }
        if (_pageFullScreen) SetPageFullScreen(false);
        if (wake) _ = StartAsync(tab);
    }

    public void CloseTab(BrowserTab tab)
    {
        int i = _tabs.IndexOf(tab);
        if (i < 0) return;
        // A tab closed by the user must not come back with its group.
        if (_tabs.Count == 1) { tab.Group = null; Close(); return; }
        if (!IsPrivate && tab.Url.Length > 0) _closed.Push(tab.Url);
        _tabs.RemoveAt(i);
        // The next one, but not one that is hidden in a collapsed group as long as there is another.
        if (_active == tab) Activate(ShownTabs.FirstOrDefault(t => _tabs.IndexOf(t) >= i) ?? ShownTabs.LastOrDefault() ?? _tabs[Math.Min(i, _tabs.Count - 1)]);
        SyncTabs();
        _pages.Controls.Remove(tab.View);
        tab.Dispose();
    }

    void ReopenTab() { if (_closed.TryPop(out var url)) OpenTab(url, true, false); }

    void StepTab(int by) { if (_active != null && ShownTabs is var s) Activate(s[(s.IndexOf(_active) + by + s.Count) % s.Count]); }

    async void OnNewWindow(BrowserTab from, CoreWebView2NewWindowRequestedEventArgs e)
    {
        if (Nic.Parse(e.Uri) is { } nic)
        {
            e.Handled = true;
            if (e.IsUserInitiated) RunNic(nic, AddressResolver.IsInternal(from.Url) ? NicSource.InternalPage : NicSource.WebPage);
            return;
        }
        // An extension opens its pages through whichever view the engine picks. No page is named as the one that asks.
        bool byExtension = e.OriginalSourceFrameInfo?.Source is not { Length: > 0 } source || source.StartsWith("chrome-extension:", StringComparison.Ordinal);
        if (!e.IsUserInitiated && !S.AllowPopups && !byExtension)
        {
            e.Handled = true;
            if (from == _active)
            {
                _blockedPopup = e.Uri;
                UpdateChrome();
            }
            return;
        }
        // The engine must be given the new view itself, so that the two pages can still talk to each other.
        e.Handled = true;
        var wait = e.GetDeferral();
        try
        {
            var tab = AddTab(true);
            if (await StartAsync(tab)) e.NewWindow = tab.Core;
        }
        finally { wait.Complete(); }
    }

    void OnTabChanged(BrowserTab tab)
    {
        // The site shows this page only to someone who has signed in.
        if (!tab.Busy && tab.Url.StartsWith(OnlineBookmarks, StringComparison.Ordinal)) RefreshOnlineBookmarks(true);
        _tabBar.Show(tab, tab == _active);
        _tabList.Changed();
        if (tab == _active) UpdateChrome();
    }

    void PageFinished()
    {
        FillAutoComplete();
        if (_info.Visible && !_info.Comparing && _active != null) { _info.PageChanged(InfoFor(_active)); ReadSite(); }
    }

    /// <summary>The engine tells the settings of a site a moment later. The panel shows them again only when they differ.</summary>
    async void ReadSite()
    {
        if (_active is not { } t || _info.Page != "info") return;
        try
        {
            if (await t.ReadSiteAsync() && !IsDisposed && t == _active && _info.Visible && _info.Page == "info") _info.PageChanged(InfoFor(t));
        }
        catch (Exception e) when (e is COMException or InvalidOperationException) { } // the tab was closed
    }

    /// <summary>Changes a setting of the site in the active tab. The panel may still show the site before it, so the origin must be the same.</summary>
    async void ChangeSite(string origin, Func<BrowserTab, Task> change)
    {
        if (_active is not { Site: { } site } t || site.Origin != origin) return;
        try { await change(t); }
        catch (Exception e) when (e is COMException or InvalidOperationException or ArgumentException) { return; }
        if (!IsDisposed && t == _active && _info.Visible && _info.Page == "info") _info.PageChanged(InfoFor(t));
    }

    PageInfo InfoFor(BrowserTab t) => new(t.Url, t.Title, SecurityText(t), t.Site, t.Protected, t.Blocked);

    string SecurityText(BrowserTab t) =>
        AddressResolver.IsInternal(t.Url) ? L["x.builtIn"]
        : t.Url.StartsWith("file:", StringComparison.OrdinalIgnoreCase) ? L["x.local"]
        : L[t.Secure ? "x.secure" : "x.notSecure"];

    /// <summary>Shows the state of the active tab in the title, the bars and the status bar.</summary>
    void UpdateChrome()
    {
        if (_active is not { } t || IsDisposed) return;
        // NetSurfer III named its windows "page title - NetSurfer Browser", or only "NetSurfer Browser".
        const string Browser = "NetSurfer Browser";
        bool named = t.Title is not ("" or "NetSurfer");
        var end = IsPrivate ? $" ({L["x.privateTitle"]})" : "";
        _tabBar.Title = named ? t.Title : Browser;
        Text = (named ? $"{t.Title} - {Browser}" : Browser) + end;
        if (!_editingAddress)
        {
            _address.Text = t.Url == AddressResolver.Start ? "" : AddressResolver.ToDisplay(t.Url);
        }
        _caption.Text = (named ? $"{Browser}: {{{t.Title}}}" : Browser) + end;
        _addressLabel.Text = (t.Busy ? L["f0busy"] : _mode.SelectedIndex == 1 ? L["f0cboAddr_KeyPress6"] : L["f0notBusy"]);
        _addressLabel.ForeColor = _app.Skin.Text;

        foreach (var bar in new[] { _nav, _full })
        {
            Enable(bar, "Back", t.Core?.CanGoBack == true);
            Enable(bar, "Forward", t.Core?.CanGoForward == true);
            Enable(bar, "Stop", t.Busy);
        }
        if (Modern) UpdateModern(t);
        UpdateShield();
        ShowStoreButton();
        if (_nav.Items["WebInfo"] is ToolStripButton w) w.Checked = _info.Visible;
        if (_nav.Items["MiniBrowser"] is ToolStripButton m) m.Checked = _mini.Visible;

        bool animate = t.Busy && S.AnimateLogo;
        _logo.Busy = animate && _logo.Visible;
        _fullLogo.Busy = animate && _fullLogo.Visible;
        _busy.Busy = t.Busy && S.AnimateBusy;
        _stateIcon.Image = t.Busy ? Assets.Image("loading.png") : t.IconIsWhite ? IdleIcon : t.Icon ?? IdleIcon;
        _key.Visible = t.Secure;
        _key.ToolTipText = _key.AccessibleName = L["x.secureKey"];
        _statusText.IsLink = _blockedPopup != null;
        _statusText.LinkColor = Color.DarkRed;
        _statusText.Text = _blockedPopup != null
            ? Short(string.Format(L["x.popupBlocked"], _blockedPopup), 90) + "  " + L["x.popupAllow"]
            : Short(t.Status.Length > 0 ? t.Status : _note.Length > 0 ? _note : t.Busy ? "" : "NetSurfer Browser", 160);

        static void Enable(ToolStrip bar, string name, bool on) { if (bar.Items[name] is { } i) i.Enabled = on; }
    }

    // ---- Address ----

    public void Navigate(string text)
    {
        if (_active == null) return;
        _editingAddress = false;
        Go(_active, text, false);
    }

    void Go(BrowserTab tab, string text, bool searchMode)
    {
        var a = AddressResolver.Resolve(text, searchMode);
        switch (a.Kind)
        {
            case AddressKind.SearchMode: SetSearchMode(true); break;
            case AddressKind.Search: tab.Navigate(new Address(AddressKind.Navigate, a.Value.Length == 0 ? _app.Search.HomeUrl : _app.Search.Query(a.Value))); break;
            case AddressKind.Command: if (Nic.Parse(a.Value) is { } nic) RunNic(nic, NicSource.User); break;
            default: tab.Navigate(a); break;
        }
    }

    internal void GoFromBox()
    {
        if (_active == null) return;
        var text = _address.Text;
        _editingAddress = false;
        _blockedPopup = null;
        if (text.Trim() == "") SetSearchMode(false);
        Go(_active, text, _mode.SelectedIndex == 1);
        if (!_address.Focused) return;
        if (_mode.SelectedIndex != 1) _active.View.Focus();
    }

    void SetSearchMode(bool on)
    {
        _changingMode = true;
        _mode.SelectedIndex = on ? 1 : 0;
        _changingMode = false;
        if (on)
        {
            _address.Text = "";
            _editingAddress = true;
            _address.Focus();
        }
        UpdateChrome();
        if (on) _statusText.Text = L["f0cboAddr_KeyPress7"];
    }

    void ModeChosen()
    {
        if (_changingMode) return;
        if (_mode.SelectedIndex == 2)
        {
            SetSearchMode(false);
            _app.NewWindow(true);
        }
        else SetSearchMode(_mode.SelectedIndex == 1);
    }

    void AddressKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter)
        {
            e.SuppressKeyPress = e.Handled = true;
            _address.DroppedDown = false;
            if (e.Alt && _active != null) { var text = _address.Text; OpenTab(text, true); }
            else GoFromBox();
        }
        else if (e.KeyCode == Keys.Escape && _editingAddress)
        {
            e.SuppressKeyPress = e.Handled = true;
            _editingAddress = false;
            UpdateChrome();
            _address.SelectAll();
        }
        else if (e.KeyCode == Keys.Back && _address.Text.Length == 0 && _mode.SelectedIndex == 1) SetSearchMode(false);
    }

    void FillAddressList()
    {
        _address.Items.Clear();
        if (!IsPrivate) _address.Items.AddRange(_app.History.Newest.Take(20).Select(h => (object)h.Url).ToArray());
    }

    void FillAutoComplete()
    {
        // Windows can crash when the list changes while the box is in use.
        if (IsPrivate || _address.Focused) return;
        // Entries without the scheme too, so that typing "exam" finds https://www.example.com/.
        var urls = _app.History.Newest.Take(1000).Select(h => h.Url).ToList();
        var list = new AutoCompleteStringCollection();
        list.AddRange(urls.Concat(urls.Select(Bare)).Distinct().ToArray());
        _address.AutoCompleteCustomSource = list;

        static string Bare(string u)
        {
            u = u[(u.IndexOf("://", StringComparison.Ordinal) + 3)..];
            return u.StartsWith("www.", StringComparison.Ordinal) ? u[4..] : u;
        }
    }

    // ---- Commands ----

    internal void PressButton(string key)
    {
        if (_active is not { } t) return;
        switch (key)
        {
            case "Back": if (t.Core?.CanGoBack == true) t.Core.GoBack(); break;
            case "Forward": if (t.Core?.CanGoForward == true) t.Core.GoForward(); break;
            case "Stop": t.Stop(); break;
            case "Reload" when Modern && t.Busy: t.Stop(); break;
            case "Reload": t.Reload(false); break;
            case "Home": Navigate(S.HomePage); break;
            case "Search": Navigate(_app.Search.HomeUrl); break;
            case "Print": t.Core?.ShowPrintUI(CoreWebView2PrintDialogKind.Browser); break;
            case "FullScreen": ToggleScreen(ScreenMode.FullScreen); break;
            case "History": ShowInfo("history"); break;
            case "Translate!": Translate("auto", L.Code == "el" ? "el" : "en"); break;
            case "MiniBrowser": ShowMini(!_mini.Visible); break;
            case "WebInfo": if (_info.Visible) ShowWebInfo(false); else ShowInfo("info"); break;
        }
    }

    void Translate(string from, string to)
    {
        if (_active is { } t && AddressResolver.IsWeb(t.Url) && !AddressResolver.IsInternal(t.Url)) Navigate(AddressResolver.Translate(t.Url, from, to));
    }

    internal void RunNic(Nic nic, NicSource source)
    {
        if (!nic.AllowedFor(source)) { Say(string.Format(L["x.nicRefused"], nic.Command)); return; }
        var target = nic.Target;
        switch (nic.Command)
        {
            case "test": Say("test ok"); break;
            case "version": Say("NetSurfer Internal Commands\nVersion 1.2"); break;
            case "list": ShowInfo("help"); break;
            case "nav.main" or "surf.to": Navigate(target); break;
            case "nav.main2": Navigate(target); ShowWebInfo(false); break;
            case "nav.home": Navigate("https://netsurferbrowser.com/"); break;
            case "nav.search": PressButton("Search"); break;
            case "nav.back.main": PressButton("Back"); break;
            case "do.websearch": Navigate("?" + target); break;
            case "options.shownetsurfer" or "options.showinternet": ShowOptions(); break;
            case "bookmarks.addnew":
                if (MessageBox.Show(this, L["f0nicActivate2"], "NetSurfer", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) AddBookmark();
                break;
            case "bookmarks.addnew.noprompt": AddBookmark(); break;
            case "winfo.activate":
                if (target is "1" or "2" or "3") ShowInfo(target switch { "1" => "bookmarks", "2" => "history", _ => "help" });
                else if (target == "4") Compare();
                break;
            case "nav.side" or "nav.winfo":
                if (AddressResolver.Resolve(target) is { Kind: AddressKind.Navigate } a) ShowCompare(a.Value, false);
                break;
            case "hide.side": ShowWebInfo(false); break;
            case "reload.main" or "refresh.main": _active?.Reload(false); break;
            case "reload2.main": _active?.Reload(true); break;
            case "translate.page": PressButton("Translate!"); break;
            case "msg.display": MessageBox.Show(this, target.Length > 500 ? target[..500] : target, "NetSurfer: " + L["x.nicMessage"]); break;
            case "browser_ver.history": Navigate("netsurfer:releases"); break;
            case "browser.update" or "bug.report" or "register": Navigate("https://netsurferbrowser.com/"); break;
            case "site.set":
                if (SiteSettings.ParseCommand(target) is { } c) ChangeSite(c.Origin, t => t.SetSiteAsync(c.Name, c.Allow));
                break;
            case "site.shield":
                if (target.Split('|', 2) is ["on" or "off", var at] p && _active?.Site?.Origin == at) Protect(p[0] == "on");
                break;
            case "protection.seen":
                S.ProtectionSeen = true;
                _app.SaveSettings();
                _active?.Reload(false);
                break;
            case "site.reset":
                ChangeSite(target, async t => { foreach (var name in t.Site!.Allowed.Keys.ToList()) await t.SetSiteAsync(name, null); });
                break;
            case "site.clear":
                if (_active?.Site?.Origin == target && MessageBox.Show(this, string.Format(L["x.site.clearAsk"], target), "NetSurfer", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                    ChangeSite(target, async t => { await t.ClearSiteAsync(); Note(L["x.site.cleared"]); });
                break;
            case "history.remove":
                _app.History.Remove(target);
                _app.TouchHistory();
                if (_active is { } t && t.Url.StartsWith(AddressResolver.InternalBase + "history", StringComparison.Ordinal)) t.Reload(false);
                if (_info.Visible) _info.RefreshPage("history");
                break;
            default: Say(string.Format(L["x.nicUnknown"], nic.Command)); break;
        }
    }

    void Say(string text) => MessageBox.Show(this, text, "NetSurfer", MessageBoxButtons.OK, MessageBoxIcon.Information);

    static void Shell(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { }
    }

    /// <summary>Shows a short message in the status bar. The state of the page would replace it at once, so it stays for some seconds.</summary>
    void Note(string text)
    {
        if (IsDisposed) return;
        _note = text;
        _noteTimer.Stop();
        _noteTimer.Start();
        _statusText.Text = Short(text, 160);
    }

    string _note = "";
    readonly System.Windows.Forms.Timer _noteTimer = new() { Interval = 5000 };
    readonly ToolTip _starTip = new();

    internal void AddBookmark()
    {
        if (_active is not { } t) return;
        if (!AddressResolver.IsSafeToStore(t.Url) || AddressResolver.IsInternal(t.Url)) { Say(L["x.lnkBad"]); return; }
        _app.SetBookmarks([.. _app.Bookmarks, new Bookmark { Title = t.Title, Url = t.Url }]);
        Note(string.Format(L["x.bmkAdded"], t.Title));
        UpdateChrome();
    }

    internal void AddLink()
    {
        if (_active is not { } t) return;
        if (!AddressResolver.IsSafeToStore(t.Url) || AddressResolver.IsInternal(t.Url)) { Say(L["x.lnkBad"]); return; }
        _app.SetLinks([.. _app.Links, new Link(t.Title.Length > 30 ? t.Title[..27] + "..." : t.Title, t.Url, t.Title)]);
        Note(string.Format(L["x.lnkAdded"], t.Title));
    }

    void OpenLocation()
    {
        if (Prompt.Ask(this, L, L["x.openTitle"], L["x.openAsk"], "", true) is { Length: > 0 } text) Navigate(text);
    }

    void ShowOptions()
    {
        NsDialog.ShowAgain(this, () => new OptionsForm(_app, _active?.Url ?? ""));
    }

    // ---- WebInfo and MiniBrowser ----

    internal void ShowInfo(string page)
    {
        if (page == "compare") { Compare(); return; }
        if (_info.Visible is false || _info.Page.Length == 0) _info.Width = LogicalToDeviceUnits(S.WebInfoWidth);
        _info.Width = LogicalToDeviceUnits(S.WebInfoWidth);
        _info.Open(page, _active == null ? null : InfoFor(_active));
        ShowWebInfo(true);
        ReadSite();
    }

    void Compare()
    {
        if (Prompt.Ask(this, L, L["x.compareTitle"], L["x.compareAsk"], "https://", false) is not { Length: > 0 } text) return;
        var a = AddressResolver.Resolve(text);
        if (a.Kind is AddressKind.Navigate) ShowCompare(a.Value, true);
        else if (a.Kind == AddressKind.Search) ShowCompare(_app.Search.Query(a.Value), true);
    }

    internal void ShowCompare(string url, bool half)
    {
        if (half) _info.Width = Math.Max(_splitter.MinSize, (_body.Width - _splitter.Width) / 2);
        _info.Compare(url);
        ShowWebInfo(true);
    }

    void ShowWebInfo(bool on)
    {
        _info.Visible = _splitter.Visible = on;
        OrderRows();
        if (_screen == ScreenMode.Normal) S.ShowWebInfo = on;
        if (!on) _active?.View.Focus();
        UpdateChrome();
    }

    void ShowMini(bool on)
    {
        if (on && !_mini.Visible) _mini.Place(_body.ClientRectangle);
        _mini.Visible = on;
        if (on) { _mini.BringToFront(); _mini.Start(_active is { } t && AddressResolver.IsWeb(t.Url) ? t.Url : AddressResolver.Start); }
        S.ShowMiniBrowser = on;
        UpdateChrome();
    }

    // ---- Screen modes ----

    void ShowBars()
    {
        bool normal = !Covered;
        _caption.Visible = normal && RetroFrame;
        _menu.Visible = normal && (Modern ? S.ShowModernMenuBar : S.ShowMenuBar);
        _navRow.Visible = normal && !Modern && (S.ShowNavigation || S.ShowLogo);
        _rail.Visible = normal && Modern && S.ShowPanelBar;
        _mail.Available = _busy.Available = !Modern;
        _zoom.Available = Modern;
        _nav.Visible = S.ShowNavigation;
        _logo.Visible = S.ShowLogo;
        _addressRow.Visible = normal && (S.ShowLocation || (Modern && S.ShowNavigation));
        _field.Visible = S.ShowLocation || !Modern;
        _links.Visible = normal && S.ShowLinks;
        _tabBar.Visible = normal && (Modern || !S.VerticalTabs);
        _tabList.Visible = _tabSplit.Visible = normal && S.VerticalTabs;
        SyncTabs();
        _status.Visible = normal && S.ShowStatusBar;
        _fullRow.Visible = _screen == ScreenMode.FullScreen && !_pageFullScreen;
        _splitter.Visible = _info.Visible;
        OrderRows();
    }

    void UpdateModern(BrowserTab t)
    {
        _tabBar.PageColor = t.IconColor;
        _field.Show(t.Busy || t.Url.Length == 0 || t.Url == AddressResolver.Start || _mode.SelectedIndex == 1 ? Glyph.Search : t.Secure ? Glyph.Lock : t.Url.StartsWith("chrome-extension:", StringComparison.Ordinal) ? Glyph.Extensions : AddressResolver.IsInternal(t.Url) ? Glyph.Globe : Glyph.Info,
            _app.Bookmarks.Any(b => b.Url == t.Url));
        if (_nav.Items["Reload"] is { } r) r.Image = Icon_(t.Busy ? Glyph.Stop : Glyph.Reload);
        _zoom.Text = $"{t.View.ZoomFactor * 100:0} %";
        _zoom.ToolTipText = L["x.zoomReset"];
        foreach (var b in _rail.Items.OfType<ToolStripButton>()) b.Checked = b.Name == "mini" ? _mini.Visible : b.Name == "online" ? OnlineBookmarksShown : _info.Visible && b.Name == _info.Page;
    }

    /// <summary>Turns the protection on or off for the site in the active tab, and loads the page again.</summary>
    async void Protect(bool on)
    {
        if (_active is not { Protected: { } now } t || now == on) return;
        try { await _app.ProtectAsync(t.Url, IsPrivate, on); }
        // The choice is saved, and the cookies follow at the next start.
        catch (Exception e) when (e is COMException or InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException or TimeoutException) { }
        if (IsDisposed || !_tabs.Contains(t)) return;
        t.Reload(false);
        UpdateChrome();
    }

    void ShieldClicked(Control at, Point where)
    {
        if (_active is not { Protected: { } on } t) return;
        var host = new Uri(t.Url).Host;
        var count = Item(string.Format(L["x.shield.count"], t.Blocked), () => { });
        count.Enabled = false;
        var choice = Item(string.Format(L["x.shield.for"], host), () => Protect(!on));
        ((ToolStripMenuItem)choice).Checked = on;
        ShowPopup(at, where, [count, choice, Sep(), Item(L["x.shield.more"], () => ShowInfo("info"))]);
    }

    string ShieldTip(BrowserTab t) => t.Protected == false ? L["x.shield.isOff"] : string.Format(L["x.shield.count"], t.Blocked);

    void UpdateShield()
    {
        if (_active is not { } t || IsDisposed) return;
        _field.ShowShield(t.Protected, t.Blocked, ShieldTip(t));
        _shield.Visible = !Modern && t.Protected != null;
        _shield.Text = t.Protected == false ? "" : t.Blocked.ToString();
        _shield.ToolTipText = _shield.AccessibleName = ShieldTip(t);
        _shield.Image = Glyph.Image(Glyph.Shield, LogicalToDeviceUnits(16), t.Protected == false ? Color.Firebrick : Color.FromArgb(0, 0, 128));
    }

    /// <summary>The empty star saves the page and says so. The full star opens a menu, so that a second click does not silently delete the bookmark.</summary>
    void StarClicked()
    {
        if (_active is not { } t) return;
        var at = new Point(_field.Width, _field.Height + LogicalToDeviceUnits(4));
        if (!_app.Bookmarks.Any(b => b.Url == t.Url))
        {
            AddBookmark();
            if (!_app.Bookmarks.Any(b => b.Url == t.Url)) return;
            var text = L["x.starSaved"];
            at.X -= TextRenderer.MeasureText(text, SystemFonts.StatusFont).Width + LogicalToDeviceUnits(12);
            _starTip.Show(text, _field, at, 3000);
            return;
        }
        _starTip.Hide(_field);
        ShowPopup(_field, at,
        [
            Item(L["x.starShow"], () => ShowInfo("bookmarks")), Item(L["f0mnuBmk2"], EditBookmarks), Sep(),
            Item(L["x.starRemove"], () => { _app.SetBookmarks(_app.Bookmarks.Where(b => b.Url != t.Url).ToList()); UpdateChrome(); }),
        ]);
    }

    internal void ToggleScreen(ScreenMode mode) => SetScreen(_screen == mode ? ScreenMode.Normal : mode);

    internal void SetScreen(ScreenMode mode)
    {
        if (_screen == mode) return;
        bool was = _screen != ScreenMode.Normal || _pageFullScreen;
        _screen = mode;
        if (mode != ScreenMode.Normal) _info.Visible = false;
        else if (S.ShowWebInfo) _info.Visible = true;
        Cover(was, mode != ScreenMode.Normal || _pageFullScreen);
    }

    void SetPageFullScreen(bool on)
    {
        if (_pageFullScreen == on) return;
        bool was = _screen != ScreenMode.Normal || _pageFullScreen;
        _pageFullScreen = on;
        if (on) _info.Visible = false;
        else if (_screen == ScreenMode.Normal && S.ShowWebInfo) _info.Visible = true;
        Cover(was, _screen != ScreenMode.Normal || on);
    }

    void Cover(bool was, bool now)
    {
        SuspendLayout();
        if (now && !was)
        {
            _wasMaximized = WindowState == FormWindowState.Maximized;
            _normalBounds = _wasMaximized ? RestoreBounds : Bounds;
            var screen = Screen.FromControl(this).Bounds;
            WindowState = FormWindowState.Normal;
            FormBorderStyle = FormBorderStyle.None;
            Bounds = screen;
        }
        else if (was && !now)
        {
            FormBorderStyle = FormBorderStyle.Sizable;
            Bounds = _normalBounds;
            if (_wasMaximized) WindowState = FormWindowState.Maximized;
        }
        ShowBars();
        FitFrame();
        ResumeLayout(true);
        UpdateChrome();
        _active?.View.Focus();
    }

    // ---- Window ----

    void RestoreBounds_()
    {
        StartPosition = FormStartPosition.Manual;
        var area = Screen.PrimaryScreen!.WorkingArea;
        var r = S.Window is [var x, var y, var w, var h] ? new Rectangle(x, y, w, h)
            : new Rectangle(area.X + area.Width / 10, area.Y + area.Height / 12, area.Width * 4 / 5, area.Height * 5 / 6);
        if (_app.Windows.Count > 0) r.Offset(LogicalToDeviceUnits(28), LogicalToDeviceUnits(28));
        // Not on any screen any more, for example after a monitor was removed.
        if (!Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(Rectangle.Inflate(r, -60, -60)))) r.Location = area.Location;
        Bounds = r;
        if (S.Maximized) WindowState = FormWindowState.Maximized;
        if (S.ShowWebInfo && !IsPrivate) Shown += (_, _) => ShowInfo("info");
        if (S.ShowMiniBrowser && !IsPrivate) Shown += (_, _) => ShowMini(true);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.Cancel) return;
        if (!IsPrivate)
        {
            bool covered = _screen != ScreenMode.Normal || _pageFullScreen;
            var r = covered ? _normalBounds : WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            S.Window = [r.X, r.Y, r.Width, r.Height];
            S.Maximized = covered ? _wasMaximized : WindowState == FormWindowState.Maximized;
            // The active tab goes last, because "last page visited" takes the last one.
            S.LastTabs = _tabs.OrderBy(t => t == _active).Select(t => t.Url).Where(u => u.Length > 0).ToList();
            // When NetSurfer ends with several windows, the groups of all of them are kept.
            var session = MakeSession();
            if (_app.Exiting) session.AddGroupsOf(S.Session);
            S.Session = session;
            _app.SaveSettings();
        }
        _app.BookmarksChanged -= FillBookmarkMenu;
        _app.Sync.Finished -= OnSynced;
        _app.LinksChanged -= FillLinks;
        _app.SettingsChanged -= Rebuild;
        _app.Extensions.Changed -= FillExtensions;
        NetworkChange.NetworkAvailabilityChanged -= OnNetwork;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (var t in _tabs) t.Dispose();
            _tips.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) => HandleKey(keyData) || base.ProcessCmdKey(ref msg, keyData);

    /// <summary>All shortcuts, whether the window or the page has the focus.</summary>
    internal bool HandleKey(Keys k)
    {
        bool inBox = _address.Focused;
        switch (k)
        {
            case Keys.Control | Keys.N: _app.NewWindow(); return true;
            case Keys.Control | Keys.Shift | Keys.N: _app.NewWindow(true); return true;
            case Keys.Control | Keys.T: NewTab(); return true;
            case Keys.Control | Keys.Shift | Keys.T: ReopenTab(); return true;
            case Keys.Control | Keys.W or Keys.Control | Keys.F4: if (_active != null) CloseTab(_active); return true;
            case Keys.Control | Keys.Tab: StepTab(1); return true;
            case Keys.Control | Keys.Shift | Keys.Tab: StepTab(-1); return true;
            case Keys.Control | Keys.O: OpenLocation(); return true;
            case Keys.Control | Keys.S: SavePage(); return true;
            case Keys.Control | Keys.P: PressButton("Print"); return true;
            case Keys.Control | Keys.F: FindInPage(); return true;
            case Keys.F3: FindNext(); return true;
            case Keys.Shift | Keys.F2: ShowOptions(); return true;
            case Keys.F11: ToggleScreen(ScreenMode.FullScreen); return true;
            case Keys.F12: ToggleScreen(ScreenMode.Theater); return true;
            case Keys.Control | Keys.M: ToggleBar(Modern ? nameof(Settings.ShowModernMenuBar) : nameof(Settings.ShowMenuBar)); return true;
            case Keys.Control | Keys.H: ShowInfo("history"); return true;
            case Keys.Control | Keys.D: AddBookmark(); return true;
            case Keys.Control | Keys.E: EditBookmarks(); return true;
            case Keys.Control | Keys.L: AddLink(); return true;
            case Keys.Control | Keys.U: ViewSource(); return true;
            case Keys.Control | Keys.J: _active?.Core?.OpenDefaultDownloadDialog(); return true;
            case Keys.Control | Keys.Shift | Keys.I: _active?.Core?.OpenDevToolsWindow(); return true;
            case Keys.F1: Navigate("netsurfer:help"); return true;
            case Keys.Control | Keys.F1: _ = _app.Updates.CheckAsync(true); return true;
            case Keys.F5 or Keys.Control | Keys.R: _active?.Reload(false); return true;
            case Keys.F10 when Modern: ShowMainMenu(); return true;
            case Keys.Control | Keys.F5 or Keys.Control | Keys.Shift | Keys.R: _active?.Reload(true); return true;
            case Keys.Alt | Keys.Left when !inBox: PressButton("Back"); return true;
            case Keys.Alt | Keys.Right when !inBox: PressButton("Forward"); return true;
            case Keys.Alt | Keys.Home: PressButton("Home"); return true;
            case Keys.Alt | Keys.D or Keys.F6:
                if (_screen != ScreenMode.Normal) SetScreen(ScreenMode.Normal);
                if (!S.ShowLocation) ToggleBar(nameof(Settings.ShowLocation));
                _address.Focus();
                _address.SelectAll();
                return true;
            case Keys.Control | Keys.Oemplus or Keys.Control | Keys.Shift | Keys.Oemplus or Keys.Control | Keys.Add: Zoom(1); return true;
            case Keys.Control | Keys.OemMinus or Keys.Control | Keys.Subtract: Zoom(-1); return true;
            case Keys.Control | Keys.D0 or Keys.Control | Keys.NumPad0: SetZoom(1); return true;
            case Keys.Escape:
                if (inBox || _pageFullScreen) return false;
                if (_active?.Busy == true) { PressButton("Stop"); return true; }
                if (_screen != ScreenMode.Normal) { SetScreen(ScreenMode.Normal); return true; }
                return false;
        }
        if ((k & Keys.Modifiers) == Keys.Control && (k & Keys.KeyCode) is >= Keys.D1 and <= Keys.D9)
        {
            int n = (k & Keys.KeyCode) - Keys.D1;
            var shown = ShownTabs;
            Activate(n == 8 || n >= shown.Count ? shown[^1] : shown[n]);
            return true;
        }
        return _app.Extensions.Shortcut(k, this);
    }
}
