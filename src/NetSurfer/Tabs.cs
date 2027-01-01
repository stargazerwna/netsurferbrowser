using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using NetSurfer.Core;

namespace NetSurfer;

/// <summary>One page: a Chromium view and what the window shows about it.</summary>
sealed class BrowserTab : IDisposable
{
    readonly NsApp _app;
    readonly bool _private;
    Guard? _guard;
    /// <summary>An address that was typed without http or https, which https was put in front of.</summary>
    string? _assumed;
    string? _pending;
    string _securityState = "";
    bool _disposed;

    /// <summary>The group that the tab is in. Changed by the window, which keeps the tabs of a group together.</summary>
    public TabGroup? Group { get; set; }
    /// <summary>A tab from the last time, whose page has not been loaded yet.</summary>
    public bool Sleeping { get; private set; }

    public void Sleep(string url, string title)
    {
        Sleeping = true;
        Url = url;
        Title = title.Length > 0 ? title : AddressResolver.ToDisplay(url);
        if (AddressResolver.IsWeb(url) && !AddressResolver.IsInternal(url)) Icon = _app.Icons.For(url);
    }

    public void Wake() => Sleeping = false;

    public BrowserTab(NsApp app, bool isPrivate)
    {
        _app = app;
        _private = isPrivate;
        View = new WebView2 { Dock = DockStyle.Fill, Visible = false, AllowExternalDrop = true };
        Title = app.Lang["x.untitled"];
    }

    public WebView2 View { get; private set; }
    public CoreWebView2? Core => _disposed ? null : View.CoreWebView2;
    public string Title { get; private set; }
    public string Url { get; private set; } = "";
    public bool Busy { get; private set; }
    public bool Crashed { get; private set; }
    ErrorPages? _errors;
    public Image? Icon { get; private set; }
    /// <summary>The main colour of the icon, for themes that take their colour from the page.</summary>
    public Color? IconColor { get; private set; }
    public bool IconIsWhite { get; private set; }
    public string Status { get; private set; } = "";
    public bool Secure => Url.StartsWith("https:", StringComparison.OrdinalIgnoreCase) && !AddressResolver.IsInternal(Url) && _securityState == "secure";

    /// <summary>The settings of the site in this tab, as they were last read.</summary>
    public SiteSettings? Site => _site is { } s && s.Origin == SiteSettings.OriginOf(Url) ? s : SiteSettings.OriginOf(Url) is { } o ? new(o, new Dictionary<string, bool>()) : null;
    SiteSettings? _site;

    /// <summary>Reads the settings of the site from the engine. Returns true when they are not what <see cref="Site"/> said.</summary>
    public async Task<bool> ReadSiteAsync()
    {
        if (Core is not { } core || Site is not { } before) return false;
        var all = await core.Profile.GetNonDefaultPermissionSettingsAsync();
        var found = new Dictionary<string, bool>();
        foreach (var p in all)
            if (SiteSettings.OriginOf(p.PermissionOrigin) == before.Origin && p.PermissionState != CoreWebView2PermissionState.Default && SiteSettings.Names.Contains(p.PermissionKind.ToString()))
                found[p.PermissionKind.ToString()] = p.PermissionState == CoreWebView2PermissionState.Allow;
        _site = new(before.Origin, found);
        return !_site.Same(before);
    }

    public async Task SetSiteAsync(string name, bool? allow)
    {
        if (Core is not { } core || Site is not { } site) return;
        await core.Profile.SetPermissionStateAsync(Enum.Parse<CoreWebView2PermissionKind>(name), site.Origin,
            allow switch { null => CoreWebView2PermissionState.Default, true => CoreWebView2PermissionState.Allow, _ => CoreWebView2PermissionState.Deny });
        // Not read back, because the engine can still give the old answer for a moment.
        if (Site is not { } now || now.Origin != site.Origin) return;
        var all = new Dictionary<string, bool>(now.Allowed);
        if (allow is { } yes) all[name] = yes; else all.Remove(name);
        _site = new(now.Origin, all);
    }

    /// <summary>Deletes the cookies and everything else that the site has stored.</summary>
    public async Task ClearSiteAsync()
    {
        if (Core is { } core && Site is { } site)
            await core.CallDevToolsProtocolMethodAsync("Storage.clearDataForOrigin", System.Text.Json.JsonSerializer.Serialize(new { origin = site.Origin, storageTypes = "all" }));
    }

    /// <summary>Something the window shows has changed.</summary>
    public event Action<BrowserTab>? Changed;
    public event Action<BrowserTab, CoreWebView2NewWindowRequestedEventArgs>? NewWindow;
    public event Action<BrowserTab>? CloseRequested, FullScreenChanged;
    public event Action<BrowserTab, string>? SearchRequested;
    public event Action<BrowserTab, Nic, NicSource>? Command;
    /// <summary>A navigation has finished; true when the page loaded.</summary>
    public event Action<BrowserTab, bool>? Finished;

    /// <summary>Starts the engine for this tab. Fails with the engine's own exception.</summary>
    public async Task InitAsync()
    {
        var errors = _errors = await _app.InitViewAsync(View, _private);
        if (_disposed) return;
        var core = View.CoreWebView2;
        _guard = new Guard(_app, View, _private);
        _guard.BlockedChanged += OnBlocked;
        core.NavigationStarting += OnStarting;
        core.LaunchingExternalUriScheme += (_, e) => { if (TryCommand(e.Uri, e.IsUserInitiated)) e.Cancel = true; };
        core.SourceChanged += (_, _) => { Url = core.Source; Raise(); };
        core.DocumentTitleChanged += (_, _) =>
        {
            Title = core.DocumentTitle.Length > 0 ? core.DocumentTitle : AddressResolver.ToDisplay(core.Source);
            if (!_private && !errors.Showing) { _app.History.SetTitle(core.Source, core.DocumentTitle); }
            Raise();
        };
        core.NavigationCompleted += OnCompleted;
        core.StatusBarTextChanged += (_, _) => { Status = core.StatusBarText; Raise(); };
        core.FaviconChanged += async (_, _) => await LoadIconAsync(core);
        core.NewWindowRequested += (_, e) => NewWindow?.Invoke(this, e);
        _app.Extensions.Start(_private ? null : core.Profile);
        core.WindowCloseRequested += (_, _) => CloseRequested?.Invoke(this);
        core.ContainsFullScreenElementChanged += (_, _) => FullScreenChanged?.Invoke(this);
        core.ProcessFailed += OnProcessFailed;

        // Chromium's own verdict on the connection, which also covers bad certificates and mixed content.
        core.GetDevToolsProtocolEventReceiver("Security.visibleSecurityStateChanged").DevToolsProtocolEventReceived += (_, e) =>
        {
            using var doc = System.Text.Json.JsonDocument.Parse(e.ParameterObjectAsJson);
            _securityState = doc.RootElement.GetProperty("visibleSecurityState").GetProperty("securityState").GetString() ?? "";
            Raise();
        };
        await core.CallDevToolsProtocolMethodAsync("Security.enable", "{}");
        await DevTools.WatchAsync(core);
        if (_disposed) return;
        if (_pending is { } url) { _pending = null; Go(url); }
    }

    public void Navigate(Address address)
    {
        _assumed = address.CanFallBackToHttp ? address.Value : null;
        Go(address.Value);
    }

    void Go(string url)
    {
        if (Core == null) { _pending = url; Url = url; return; }
        if (_assumed is { } typed) _guard?.Assumed(typed);
        _assumed = null;
        try { Core.Navigate(url); }
        catch (ArgumentException) { SearchRequested?.Invoke(this, url); }
    }

    public void Reload(bool ignoreCache)
    {
        if (Core == null) return;
        Crashed = false;
        if (ignoreCache) _ = Core.CallDevToolsProtocolMethodAsync("Page.reload", """{"ignoreCache":true}""");
        else Core.Reload();
    }

    public void Stop()
    {
        _guard?.Forget();
        Core?.Stop();
    }

    void OnStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (TryCommand(e.Uri, e.IsUserInitiated)) { e.Cancel = true; return; }
        if (Pages.SearchFrom(e.Uri) is { } text)
        {
            e.Cancel = true;
            View.BeginInvoke(() => SearchRequested?.Invoke(this, text));
            return;
        }
        bool replaced = _guard!.Starting(e);
        Busy = true;
        Crashed = false;
        Status = AddressResolver.ToDisplay(e.Uri);
        if (!e.IsRedirected && !replaced) { Icon = null; }
        Raise();
    }

    bool TryCommand(string url, bool byUser)
    {
        if (Nic.Parse(url) is not { } nic) return false;
        var source = AddressResolver.IsInternal(Core!.Source) ? NicSource.InternalPage : NicSource.WebPage;
        if (_guard!.Run(nic, source)) return true;
        // A web page may only use a command as the result of a click.
        if (source == NicSource.InternalPage || byUser) View.BeginInvoke(() => Command?.Invoke(this, nic, source));
        return true;
    }

    void OnCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        var core = View.CoreWebView2;
        if (_guard!.Completed(e, out var open)) return;
        // The site gave no answer over https, and may be opened without.
        if (open != null) { _ = TryHttpAsync(e, open); return; }
        _errors?.Handle(e);
        Busy = false;
        Status = "";
        Url = core.Source;
        if (e.IsSuccess && !_private) _app.Visited(core.Source, core.DocumentTitle);
        // There is no FaviconChanged when the next page has the same icon.
        if (Icon == null && e.IsSuccess) _ = LoadIconAsync(core);
        Raise();
        Finished?.Invoke(this, e.IsSuccess);
    }

    async Task TryHttpAsync(CoreWebView2NavigationCompletedEventArgs e, string url)
    {
        if (_errors == null || await _errors.WaitAsync(e) && !_disposed) Go(url);
    }

    async Task LoadIconAsync(CoreWebView2 core)
    {
        if (string.IsNullOrEmpty(core.FaviconUri)) { Icon = null; IconColor = null; Raise(); return; }
        try
        {
            using var s = await core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
            if (_disposed || s == null || s.Length == 0) return;
            using var b = new Bitmap(s);
            var icon = new Bitmap(b);
            Icon = icon;
            IconColor = SiteIcons.MainColor(icon);
            IconIsWhite = SiteIcons.IsWhite(icon);
            if (!_private && !IconIsWhite) _app.Icons.Keep(core.Source, icon);
            Raise();
        }
        catch (Exception e) when (e is ArgumentException or System.Runtime.InteropServices.COMException or InvalidOperationException) { }
    }

    void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        if (e.ProcessFailedKind is not (CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.BrowserProcessExited)) return;
        Busy = false;
        Crashed = true;
        Status = _app.Lang["x.crashed"];
        Raise();
    }

    /// <summary>How many requests to trackers were blocked on this page.</summary>
    public int Blocked => _guard?.Blocked ?? 0;
    /// <summary>Whether the protection is on for the site, or null for pages that are not on the web.</summary>
    public bool? Protected => SiteSettings.OriginOf(Url) == null ? null : _app.IsProtected(Url, _private);
    public event Action<BrowserTab>? BlockedChanged;
    bool _telling;

    /// <summary>A page can have many of them in a moment, and the window needs to show only the last number.</summary>
    void OnBlocked()
    {
        if (_telling || _disposed) return;
        _telling = true;
        _app.UiPost(async () => { await Task.Delay(100); _telling = false; if (!_disposed) BlockedChanged?.Invoke(this); });
    }

    void Raise() { if (!_disposed) Changed?.Invoke(this); }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        View.Dispose();
    }
}

/// <summary>A tab button: icon, title and a close cross.</summary>
sealed class TabItem : ToolStripButton
{
    readonly Func<SkinSet> _skin;
    public TabItem(BrowserTab tab, Func<SkinSet> skin)
    {
        Tab = tab;
        _skin = skin;
        AutoSize = false;
        AutoToolTip = false;
        Overflow = ToolStripItemOverflow.AsNeeded;
        AccessibleRole = AccessibleRole.PageTab;
        Margin = new Padding(1, 2, 0, 0);
    }

    public BrowserTab Tab { get; }

    int CrossSize => Height * 2 / 3;
    Rectangle Cross => new(Width - CrossSize - 4, (Height - CrossSize) / 2, CrossSize, CrossSize);
    public bool IsOnCross(Point p) => Width > 3 * Height && Cross.Contains(p);

    public void PaintTab(Graphics g)
    {
        var skin = _skin();
        if (skin.Modern) { PaintModern(g, skin); return; }
        // Tabs as in the dialogs of Windows 2000: the active one is higher and lighter.
        int top = Checked ? 0 : 2, last = Width - 1;
        using (var b = new SolidBrush(SkinSet.Mix(skin.Face, Color.White, Checked ? 0.55 : Selected ? 0.3 : 0))) g.FillRectangle(b, 1, top + 1, last - 1, Height - top);
        using (var light = new Pen(Color.White)) g.DrawLines(light, [new(0, Height), new(0, top + 2), new(2, top), new(last - 2, top)]);
        using (var dark = new Pen(Color.FromArgb(64, 64, 64))) g.DrawLines(dark, [new(last - 1, top + 1), new(last, top + 2), new(last, Height)]);
        using (var grey = new Pen(Color.FromArgb(128, 128, 128))) g.DrawLine(grey, last - 1, top + 2, last - 1, Height);

        int size = Height * 3 / 5, x = 6;
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        g.DrawImage(Tab.Busy ? Assets.Image("loading.png") : Tab.Icon ?? Assets.Image("ns.png"), x, (Height - size) / 2, size, size);
        x += size + 5;
        int right = Width > 3 * Height ? Cross.Left - 2 : Width - 2;
        TextRenderer.DrawText(g, Tab.Title, Font, new Rectangle(x, 0, Math.Max(0, right - x), Height), Checked ? Color.Black : skin.Text,
            TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        if (Width > 3 * Height)
        {
            bool hot = Selected && Owner != null && Cross.Contains(Owner.PointToClient(Cursor.Position) - new Size(Bounds.Location));
            if (hot) using (var b = new SolidBrush(Color.FromArgb(200, 60, 40))) g.FillRectangle(b, Cross);
            TextRenderer.DrawText(g, "\u00D7", Font, Cross, hot ? Color.White : Color.FromArgb(70, 70, 70), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    void PaintModern(Graphics g, SkinSet skin)
    {
        var bar = ((TabStrip?)Owner)?.Bar ?? skin.Back;
        var text = Checked ? skin.Text : SkinSet.ReadableOn(skin.BarText, bar);
        int U(int n) => Owner?.LogicalToDeviceUnits(n) ?? n;
        var r = new Rectangle(0, 0, Width, Height);
        int radius = U(skin.Theme.Radius);
        if (Checked) g.Round(r, radius, skin.Surface);
        else if (Selected) g.Round(r, radius, SkinSet.Mix(bar, text, 0.12));

        int size = U(16), x = Width > 2 * Height ? U(10) : (Width - size) / 2;
        var at = new Rectangle(x, (Height - size) / 2, size, size);
        if (Tab.Busy)
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var p = new Pen(Checked ? skin.Accent : text, U(2));
            g.DrawArc(p, Rectangle.Inflate(at, -U(1), -U(1)), ((TabStrip?)Owner)?.Turn ?? 0, 260);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.Default;
        }
        else
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            if (Tab is { Icon: not null, IconIsWhite: true }) Glyph.Draw(g, Glyph.Globe, at, text, U(15));
            else g.DrawImage(Tab.Icon ?? Assets.Image("ns.png"), at);
        }
        if (Width <= 2 * Height) return;
        bool cross = Width > 3 * Height && (Checked || Selected);
        int left = at.Right + U(8), right = cross ? Cross.Left - U(2) : Width - U(8);
        TextRenderer.DrawText(g, Tab.Title, Font, new Rectangle(left, 0, Math.Max(0, right - left), Height), text,
            TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        if (!cross) return;
        bool hot = Owner != null && Selected && Cross.Contains(Owner.PointToClient(Cursor.Position) - new Size(Bounds.Location));
        if (hot) g.Round(Rectangle.Inflate(Cross, -1, -1), U(4), SkinSet.Mix(Checked ? skin.Surface : bar, text, 0.18));
        Glyph.Draw(g, Glyph.Close, Cross, text, U(9));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        PaintTab(e.Graphics);
        if (Tab.Group is not { } group) return;
        int line = Owner?.LogicalToDeviceUnits(3) ?? 3;
        using var b = new SolidBrush(group.Colour);
        e.Graphics.FillRectangle(b, 0, Height - line, Width, line);
    }

    protected override void OnMouseMove(MouseEventArgs mea) { base.OnMouseMove(mea); Invalidate(); }
}

/// <summary>The name of a tab group, in front of its tabs. A click hides or shows them.</summary>
sealed class GroupItem : ToolStripButton
{
    public GroupItem(TabGroup group)
    {
        Group = group;
        AutoSize = AutoToolTip = false;
        Overflow = ToolStripItemOverflow.AsNeeded;
    }

    public TabGroup Group { get; }

    /// <summary>Fits the text and returns the width.</summary>
    public int Measure(int count, string name, Font font, Func<int, int> u)
    {
        Text = Group.Collapsed ? $"{Group.Name} ({count})".Trim() : Group.Name;
        AccessibleName = ToolTipText = name;
        AccessibleDescription = count.ToString();
        int w = Text.Length == 0 ? u(16) : TextRenderer.MeasureText(Text, font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width + u(10);
        return Math.Clamp(w, u(16), u(160));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        int U(int n) => Owner?.LogicalToDeviceUnits(n) ?? n;
        int h = Math.Min(Height - U(2), U(22));
        var r = new Rectangle(0, (Height - h) / 2, Width, h);
        e.Graphics.Round(r, U(5), Selected ? SkinSet.Mix(Group.Colour, Group.TextColour, 0.12) : Group.Colour);
        TextRenderer.DrawText(e.Graphics, Text, Font, r, Group.TextColour, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
    }
}

/// <summary>Minimize, maximize and close, for the look that has the tabs in the title bar.</summary>
sealed class CaptionButton : ToolStripButton
{
    readonly Func<SkinSet> _skin;
    char _glyph;
    bool _hot;

    public CaptionButton(char glyph, Func<SkinSet> skin)
    {
        _glyph = glyph;
        _skin = skin;
        AutoSize = AutoToolTip = false;
        Margin = Padding.Empty;
        Alignment = ToolStripItemAlignment.Right;
        Overflow = ToolStripItemOverflow.Never;
    }

    public char Symbol { get => _glyph; set { if (_glyph != value) { _glyph = value; Invalidate(); } } }
    public bool Hot { get => _hot; set { if (_hot != value) { _hot = value; Invalidate(); } } }

    protected override void OnPaint(PaintEventArgs e)
    {
        var bar = ((TabStrip?)Owner)?.Bar ?? _skin().Back;
        var text = SkinSet.ReadableOn(_skin().BarText, bar);
        bool lit = Selected || Hot, close = Symbol == Glyph.Close;
        if (lit) using (var b = new SolidBrush(close ? Color.FromArgb(196, 43, 28) : SkinSet.Mix(bar, text, Pressed ? 0.2 : 0.12))) e.Graphics.FillRectangle(b, 0, 0, Width, Height);
        Glyph.Draw(e.Graphics, Symbol, new RectangleF(0, 0, Width, Height), lit && close ? Color.White : text, Owner?.LogicalToDeviceUnits(10) ?? 10);
    }
}

/// <summary>The row of tabs. New in version 4. In the modern look it is also the title bar.</summary>
sealed class TabStrip : ToolStrip
{
    readonly Func<SkinSet> _skin;
    readonly ToolStripButton _menu = new() { DisplayStyle = ToolStripItemDisplayStyle.Image, Overflow = ToolStripItemOverflow.Never, Name = "Menu" };
    readonly ToolStripButton _plus = new("+") { DisplayStyle = ToolStripItemDisplayStyle.Text, Overflow = ToolStripItemOverflow.Never };
    readonly CaptionButton _close, _max, _min;
    readonly System.Windows.Forms.Timer _turn = new() { Interval = 40 };
    Color? _page;

    public event Action<BrowserTab>? Chosen, CloseClicked;
    public event Action? NewClicked, MenuClicked;
    public event Action<TabGroup>? GroupClicked;
    public event Action<TabDrop>? Dropped;
    readonly Func<TabGroup, string> _name;
    IReadOnlyList<BrowserTab> _tabs = [];
    bool _vertical;
    string _title = "";

    /// <summary>The tabs are at the side, so this bar is only the title bar.</summary>
    public bool Vertical { get => _vertical; set { if (_vertical != value) { _vertical = value; _plus.Available = !value; Invalidate(); } } }
    public string Title { set { if (_title != value) { _title = value; if (_vertical) Invalidate(); } } }

    public TabStrip(Func<SkinSet> skin, string newTabTip, Func<TabGroup, string> name)
    {
        _skin = skin;
        _name = name;
        GripStyle = ToolStripGripStyle.Hidden;
        AutoSize = false;
        _plus.ToolTipText = _plus.AccessibleName = newTabTip;
        _plus.Click += (_, _) => NewClicked?.Invoke();
        _menu.Click += (_, _) => MenuClicked?.Invoke();
        (_close, _max, _min) = (new(Glyph.Close, skin), new(Glyph.Maximize, skin), new(Glyph.Minimize, skin));
        _close.Click += (_, _) => FindForm()?.Close();
        _max.Click += (_, _) => ToggleMax();
        _min.Click += (_, _) => { if (FindForm() is { } f) f.WindowState = FormWindowState.Minimized; };
        Items.AddRange([_menu, _plus, _close, _max, _min]);
        _turn.Tick += (_, _) =>
        {
            Turn = (Turn + 14) % 360;
            bool any = false;
            foreach (var i in TabItems.Where(i => i.Tab.Busy)) { any = true; i.Invalidate(); }
            if (!any) _turn.Stop();
        };
    }

    public IEnumerable<TabItem> TabItems => Items.OfType<TabItem>();
    internal ToolStripItem MenuButton => _menu;
    /// <summary>The angle of the "loading" ring.</summary>
    public int Turn { get; private set; }
    /// <summary>The colour behind the tabs.</summary>
    public Color Bar => _page is { } p && _skin().Theme.AccentFromPage ? SkinSet.Mix(_skin().Back, p, 0.6) : _skin().Back;
    public Color? PageColor { set { if (_page != value) { _page = value; Restyle(); Invalidate(true); } } }

    void ToggleMax()
    {
        if (FindForm() is { } f) f.WindowState = f.WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
    }

    public void Restyle()
    {
        var s = _skin();
        SuspendLayout();
        Padding = s.Modern ? new Padding(LogicalToDeviceUnits(4), 0, 0, 0) : new Padding(2, 0, 2, 0);
        _menu.Visible = _close.Visible = _max.Visible = _min.Visible = s.Modern;
        _plus.DisplayStyle = s.Modern ? ToolStripItemDisplayStyle.Image : ToolStripItemDisplayStyle.Text;
        _plus.AutoSize = _menu.AutoSize = !s.Modern;
        ShowItemToolTips = true;
        if (s.Modern)
        {
            int side = LogicalToDeviceUnits(30), gap = (Height - side) / 2;
            ImageScalingSize = new Size(LogicalToDeviceUnits(16), LogicalToDeviceUnits(16));
            _plus.Image = Glyph.Image(Glyph.Add, LogicalToDeviceUnits(16), SkinSet.ReadableOn(s.BarText, Bar));
            // Drawn a little larger than the plus sign, because two letters need the room.
            int ns = LogicalToDeviceUnits(20);
            var (old, icon) = (_menu.Image, new Bitmap(ns, ns));
            using (var g = Graphics.FromImage(icon))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                var picture = Assets.Image("ns.png");
                var at = new Rectangle(1, 1, ns - 2, ns - 2);
                if (Bar.GetBrightness() < 0.4f)
                {
                    // The N is dark blue. On a dark bar it gets a thin light edge.
                    using var white = new System.Drawing.Imaging.ImageAttributes();
                    white.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix([[0, 0, 0, 0, 0], [0, 0, 0, 0, 0], [0, 0, 0, 0, 0], [0, 0, 0, 0.45f, 0], [0.85f, 0.93f, 1, 0, 1]]));
                    foreach (var (x, y) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) })
                        g.DrawImage(picture, new Rectangle(at.X + x, at.Y + y, at.Width, at.Height), 0, 0, picture.Width, picture.Height, GraphicsUnit.Pixel, white);
                }
                g.DrawImage(picture, at);
            }
            _menu.ImageScaling = ToolStripItemImageScaling.None;
            _menu.Image = icon;
            old?.Dispose();
            _plus.Size = _menu.Size = new Size(side, side);
            _plus.Margin = _menu.Margin = new Padding(LogicalToDeviceUnits(3), gap, LogicalToDeviceUnits(3), gap);
            foreach (var b in new[] { _close, _max, _min }) b.Size = new Size(LogicalToDeviceUnits(46), Height);
        }
        else _plus.Margin = _menu.Margin = new Padding(0, 1, 0, 2);
        foreach (var i in Items.Cast<ToolStripItem>().Where(i => i is TabItem or GroupItem)) Space(i);
        ResumeLayout();
        Fit();
    }

    void Space(ToolStripItem i) => i.Margin = _skin().Modern ? new Padding(LogicalToDeviceUnits(2), LogicalToDeviceUnits(5), LogicalToDeviceUnits(2), LogicalToDeviceUnits(5)) : new Padding(1, 2, 0, 0);

    public void ShowMaximized(bool on) => _max.Symbol = on ? Glyph.Restore : Glyph.Maximize;
    public void NameButtons(string menu, string close)
    {
        _menu.ToolTipText = _menu.AccessibleName = menu;
        (_close.AccessibleName, _max.AccessibleName, _min.AccessibleName) = (close, "Maximize", "Minimize");
    }

    /// <summary>Shows these tabs in this order, with the names of their groups.</summary>
    public void Sync(IReadOnlyList<BrowserTab> tabs, BrowserTab? active)
    {
        _tabs = [.. tabs];
        SuspendLayout();
        var wanted = new List<ToolStripItem>();
        TabGroup? last = null;
        foreach (var t in tabs)
        {
            if (t.Group is { } g && g != last) wanted.Add(Items.OfType<GroupItem>().FirstOrDefault(i => i.Group == g) ?? NewItem(g));
            last = t.Group;
            var item = TabItems.FirstOrDefault(i => i.Tab == t) ?? NewItem(t);
            item.Available = last is not { Collapsed: true };
            wanted.Add(item);
        }
        foreach (var i in Items.Cast<ToolStripItem>().Where(i => i is TabItem or GroupItem && !wanted.Contains(i)).ToList()) { Items.Remove(i); i.Dispose(); }
        int first = Items.IndexOf(_menu) + 1;
        for (int i = 0; i < wanted.Count; i++)
        {
            if (Items.IndexOf(wanted[i]) == first + i) continue;
            if (Items.Contains(wanted[i])) Items.Remove(wanted[i]);
            Items.Insert(first + i, wanted[i]);
        }
        ResumeLayout();
        foreach (var t in tabs) Show(t, t == active);
        Fit();
    }

    GroupItem NewItem(TabGroup group)
    {
        var item = new GroupItem(group);
        Space(item);
        item.Click += (_, _) => { if (!_dragged) GroupClicked?.Invoke(group); };
        return item;
    }

    // ---- Moving a tab with the mouse ----

    BrowserTab? _pressed;
    Point _down;
    bool _dragged;
    int _mark = -1;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        (_pressed, _down, _dragged) = (e.Button == MouseButtons.Left && GetItemAt(e.Location) is TabItem t && !t.IsOnCross(e.Location - new Size(t.Bounds.Location)) ? t.Tab : null, e.Location, false);
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_pressed == null || e.Button != MouseButtons.Left) return;
        if (!_dragged && Math.Abs(e.X - _down.X) <= SystemInformation.DragSize.Width * 2) return;
        _dragged = true;
        var (item, after) = Target(e.X);
        int mark = item == null ? _plus.Bounds.Left : after ? item.Bounds.Right : item.Bounds.Left;
        if (mark != _mark) { _mark = mark; Invalidate(true); }
    }

    /// <summary>The tab or group at this place, whatever the height of the mouse.</summary>
    (ToolStripItem? Item, bool After) Target(int x)
    {
        var item = Items.Cast<ToolStripItem>().FirstOrDefault(i => i is TabItem or GroupItem && i.Available && i.Placement == ToolStripItemPlacement.Main && x >= i.Bounds.Left - i.Margin.Left && x < i.Bounds.Right + i.Margin.Right);
        return (item, item != null && x > item.Bounds.Left + item.Bounds.Width / 2);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        var moved = _dragged ? _pressed : null;
        base.OnMouseUp(e); // the click of the tab itself, which knows about _dragged
        (_pressed, _dragged) = (null, false);
        if (_mark >= 0) { _mark = -1; Invalidate(true); }
        if (moved == null || !_tabs.Contains(moved) || !ClientRectangle.Contains(e.Location)) return;
        var (item, after) = Target(e.X);
        object? on = item switch { TabItem t => t.Tab, GroupItem g => g.Group, _ => null };
        if (on != moved) Dropped?.Invoke(TabDrop.At(_tabs, moved, on, after));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var skin = _skin();
        if (_vertical && skin.Modern)
            TextRenderer.DrawText(e.Graphics, _title, Font, Rectangle.FromLTRB(_menu.Bounds.Right + LogicalToDeviceUnits(8), 0, Math.Max(_menu.Bounds.Right, _min.Bounds.Left - LogicalToDeviceUnits(8)), Height),
                SkinSet.ReadableOn(skin.BarText, Bar), TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        if (_mark < 0) return;
        int w = LogicalToDeviceUnits(3);
        using var b = new SolidBrush(skin.Modern ? SkinSet.ReadableOn(skin.Accent, Bar) : skin.Accent);
        e.Graphics.FillRectangle(b, _mark - w / 2, 2, w, Height - 4);
    }

    TabItem NewItem(BrowserTab tab)
    {
        var item = new TabItem(tab, _skin);
        Space(item);
        item.MouseUp += (_, e) =>
        {
            if (_dragged) return;
            if (e.Button == MouseButtons.Middle || (e.Button == MouseButtons.Left && item.IsOnCross(e.Location))) CloseClicked?.Invoke(tab);
        };
        item.Click += (_, _) => { if (!_dragged) Chosen?.Invoke(tab); }; // also raised by the keyboard
        return item;
    }

    public void Show(BrowserTab tab, bool active)
    {
        if (TabItems.FirstOrDefault(i => i.Tab == tab) is not { } item) return;
        item.Checked = active;
        item.Text = item.ToolTipText = item.AccessibleName = tab.Title;
        item.Invalidate();
        if (tab.Busy && _skin().Modern) _turn.Start();
    }

    public void Fit()
    {
        var shown = TabItems.Where(i => i.Available).ToList();
        var groups = Items.OfType<GroupItem>().ToList();
        bool modern = _skin().Modern;
        SuspendLayout();
        int names = 0;
        foreach (var i in groups)
        {
            i.Size = new Size(i.Measure(_tabs.Count(t => t.Group == i.Group), _name(i.Group), Font, LogicalToDeviceUnits), Height - i.Margin.Vertical);
            i.Invalidate();
            names += i.Width + i.Margin.Horizontal;
        }
        ResumeLayout();
        int n = shown.Count;
        if (n == 0) return;
        // The modern bar keeps a free part, to drag the window by.
        int free = modern ? Width - _plus.Width - _menu.Width - 3 * _close.Width - LogicalToDeviceUnits(80) : Width - _plus.Width - 24;
        int w = Math.Clamp((free - names) / n - (modern ? LogicalToDeviceUnits(4) : 1), LogicalToDeviceUnits(modern ? 34 : 44), LogicalToDeviceUnits(modern ? 220 : 200));
        SuspendLayout();
        foreach (var i in shown) i.Size = new Size(w, Height - i.Margin.Vertical);
        ResumeLayout();
    }

    protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Fit(); }

    /// <summary>The free part of the bar moves the window, like a title bar. Windows 11 shows its layouts over a real maximize button only.</summary>
    protected override void WndProc(ref Message m)
    {
        const int HitTest = 0x84, NcMove = 0xA0, NcDown = 0xA1, NcUp = 0xA2, NcDouble = 0xA3, NcLeave = 0x2A2, Transparent = -1, MaxButton = 9;
        if (_skin().Modern && FindForm() is { } f)
        {
            switch (m.Msg)
            {
                case HitTest:
                    long at = m.LParam;
                    var p = PointToClient(new Point((short)at, (short)(at >> 16)));
                    var item = GetItemAt(p);
                    if (item == _max && _max.Visible) m.Result = MaxButton;
                    else if (item == null || (p.Y < LogicalToDeviceUnits(4) && f.WindowState == FormWindowState.Normal && item is not CaptionButton)) m.Result = Transparent;
                    else break;
                    return;
                case NcMove when m.WParam == MaxButton:
                    if (!_max.Hot)
                    {
                        _max.Hot = true;
                        var t = new Track { Size = Marshal.SizeOf<Track>(), Flags = 0x12, Window = Handle };
                        TrackMouseEvent(ref t);
                    }
                    break;
                case NcLeave: _max.Hot = false; break;
                case NcDown or NcDouble when m.WParam == MaxButton: return;
                case NcUp when m.WParam == MaxButton: _max.Hot = false; ToggleMax(); return;
            }
        }
        base.WndProc(ref m);
    }

    [StructLayout(LayoutKind.Sequential)] struct Track { public int Size, Flags; public nint Window; public int Time; }
    [DllImport("user32")] static extern bool TrackMouseEvent(ref Track t);

    protected override void Dispose(bool disposing) { if (disposing) _turn.Dispose(); base.Dispose(disposing); }
}
