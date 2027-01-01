using Microsoft.Web.WebView2.WinForms;
using NetSurfer.Core;

namespace NetSurfer;

/// <summary>Shared by WebInfo and the MiniBrowser: a view that starts its engine when it is first needed.</summary>
sealed class SideView : IDisposable
{
    readonly NsApp _app;
    readonly bool _private;
    string? _pending;
    Uri? _own;
    bool _starting, _disposed;
    const long Never = -10000;
    long _dragged = Never;

    /// <summary>
    /// Tells that the user drags something over the page. A page that does not want it gets no "drop" event at all, only these.
    /// When the page takes the drop itself, a window that it opens then is its own.
    /// </summary>
    const string DropScript = """
        (() => {
            let last = -1000;
            const say = what => window.chrome?.webview?.postMessage(what);
            addEventListener('dragover', e => { if (e.isTrusted && e.timeStamp - last > 200) { last = e.timeStamp; say('ns-drag'); } }, true);
            addEventListener('drop', e => { if (e.isTrusted) say('ns-took'); }, true);
        })();
        """;

    public SideView(NsApp app, bool isPrivate)
    {
        _app = app;
        _private = isPrivate;
        View = new WebView2 { Dock = DockStyle.Fill };
        View.KeyDown += (_, e) => { if (KeyPressed?.Invoke(e.KeyData) == true) e.Handled = true; };
    }

    public WebView2 View { get; }
    public Func<Keys, bool>? KeyPressed { get; set; }
    /// <summary>Return true to send a page to the main window instead.</summary>
    public Func<string, string, bool>? Redirect { get; set; }
    /// <summary>Return true when a link or file that is dropped here opens here. The engine asks for a new window, as for a link with a target.</summary>
    public Func<bool>? KeepsDrops { get; set; }
    public event Action<Nic, NicSource>? Command;
    public event Action<string>? NewWindow;
    /// <summary>An extension opens a page, for example its web site.</summary>
    public event Action<string>? NewTab;
    public event Action<bool>? Busy;

    public async void Navigate(string url)
    {
        if (_disposed) return;
        if (View.CoreWebView2 != null) { Start(View.CoreWebView2, url); return; }
        _pending = url;
        if (_starting) return;
        _starting = true;
        try { await _app.InitViewAsync(View, _private, true); }
        catch (Exception e) when (_disposed || e is System.Runtime.InteropServices.COMException or InvalidOperationException) { _starting = false; return; }
        if (_disposed) return;
        var core = View.CoreWebView2!;
        var guard = new Guard(_app, View, _private);
        core.NavigationStarting += (_, e) =>
        {
            if (TryCommand(e.Uri, e.IsUserInitiated)) { e.Cancel = true; return; }
            // The engine calls our own Navigate "user initiated" too.
            if (e.IsUserInitiated && !e.IsRedirected && _own != new Uri(e.Uri) && Redirect?.Invoke(core.Source, e.Uri) == true) { e.Cancel = true; return; }
            guard.Starting(e);
            Busy?.Invoke(true);
        };
        core.LaunchingExternalUriScheme += (_, e) => { if (TryCommand(e.Uri, e.IsUserInitiated)) e.Cancel = true; };
        core.NavigationCompleted += (_, e) => { if (!guard.Completed(e, out string? _)) Busy?.Invoke(false); };
        await core.AddScriptToExecuteOnDocumentCreatedAsync(DropScript);
        if (_disposed) return;
        void OnMessage(object? sender, Microsoft.Web.WebView2.Core.CoreWebView2WebMessageReceivedEventArgs e)
        {
            if (e.WebMessageAsJson == "\"ns-drag\"") _dragged = Environment.TickCount64;
            else if (e.WebMessageAsJson == "\"ns-took\"") _dragged = Never;
        }
        core.WebMessageReceived += OnMessage;
        core.FrameCreated += (_, e) => e.Frame.WebMessageReceived += OnMessage;
        core.NewWindowRequested += async (_, e) =>
        {
            e.Handled = true;
            if (KeepsDrops?.Invoke() == true && e.IsUserInitiated && Nic.Parse(e.Uri) == null)
            {
                var (url, internalPage) = (e.Uri, AddressResolver.IsInternal(e.Uri));
                await Task.Delay(120); // the message of the page can come just after this event
                if (_disposed) return;
                bool file = url.StartsWith("file:", StringComparison.OrdinalIgnoreCase);
                if (Environment.TickCount64 - _dragged < 1000 && !internalPage && (file || AddressResolver.IsWeb(url))) { _dragged = Never; Start(core, url); }
                else if (AddressResolver.IsWeb(url)) NewWindow?.Invoke(url);
                return;
            }
            if (core.Source.StartsWith("chrome-extension:", StringComparison.Ordinal)) NewTab?.Invoke(e.Uri);
            else if (e.IsUserInitiated && !TryCommand(e.Uri, true) && AddressResolver.IsWeb(e.Uri)) NewWindow?.Invoke(e.Uri);
        };
        Start(core, _pending);

        bool TryCommand(string uri, bool byUser)
        {
            if (Nic.Parse(uri) is not { } nic) return false;
            var source = AddressResolver.IsInternal(core.Source) ? NicSource.InternalPage : NicSource.WebPage;
            if (guard.Run(nic, source)) return true;
            if (byUser || source == NicSource.InternalPage) View.BeginInvoke(() => Command?.Invoke(nic, source));
            return true;
        }
    }

    void Start(Microsoft.Web.WebView2.Core.CoreWebView2 core, string url)
    {
        _own = new Uri(url);
        core.Navigate(url);
    }

    public void Dispose() { if (!_disposed) { _disposed = true; View.Dispose(); } }
}

/// <summary>The WebInfo panel on the right: page facts, bookmarks, history, instructions, or a second page to compare.</summary>
sealed class WebInfoPanel : Panel
{
    static readonly string[] PageNames = ["info", "bookmarks", "history", "help", "compare"];
    readonly NsApp _app;
    readonly SideView _side;
    readonly MarblePanel _head;
    readonly Label _title = new() { AutoSize = true, BackColor = Color.Transparent };
    readonly ComboBox _choice = new SafeComboBox() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly Button _close = new() { Text = "\u00D7", FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false };
    string _page = "";
    bool _filling;

    public WebInfoPanel(NsApp app, bool isPrivate)
    {
        _app = app;
        _side = new SideView(app, isPrivate)
        {
            // Links in the built-in pages open in the main window. A page being compared stays here.
            Redirect = (from, to) =>
            {
                if (!AddressResolver.IsInternal(from) || (AddressResolver.IsInternal(to) && Pages.SearchFrom(to) == null)) return false;
                OpenInWindow?.Invoke(Pages.SearchFrom(to) is { } q ? "?" + q : to);
                return true;
            },
            KeepsDrops = () => Comparing,
        };
        _side.Command += (n, s) => Command?.Invoke(n, s);
        _side.NewWindow += u => OpenInWindow?.Invoke(u);
        _side.NewTab += u => OpenInTab?.Invoke(u);
        _head = new MarblePanel(() => _app.Skin) { Dock = DockStyle.Top };
        _head.Controls.AddRange([_title, _choice, _close]);
        _head.Layout += (_, _) => Arrange_();
        _head.Paint += (_, e) => PaintSign(e.Graphics);
        Controls.AddRange([_side.View, _head]);
        _close.Click += (_, _) => CloseClicked?.Invoke();
        _close.FlatAppearance.BorderColor = Color.Navy;
        _choice.SelectionChangeCommitted += (_, _) => { if (!_filling) PageRequested?.Invoke(PageNames[_choice.SelectedIndex]); };
        app.BookmarksChanged += OnBookmarks;
    }

    public event Action? CloseClicked;
    public event Action<string>? OpenInWindow, OpenInTab, PageRequested;
    public event Action<Nic, NicSource>? Command;
    public Func<Keys, bool>? KeyPressed { set => _side.KeyPressed = value; }
    internal Control Head => _head;
    /// <summary>The name of the page, "web:" and an address, or "ext:" and the id of an extension.</summary>
    public string Page => _page;
    public bool Comparing => _page == "compare";
    internal WebView2 View => _side.View;

    public void Rebuild()
    {
        var l = _app.Lang;
        bool modern = _app.Skin.Modern;
        _title.Font = modern ? new Font("Segoe UI Semibold", 10f) : new Font("Verdana", 13f, FontStyle.Bold);
        _choice.Visible = !modern;
        _title.Visible = modern;
        BackColor = _app.Skin.Face;
        Padding = modern ? Padding.Empty : new Padding(0, 0, 2, 0);
        ((SafeComboBox)_choice).OldLook = Retro.Frame(_app.Skin);
        _close.Text = modern ? "\u00D7" : l["x.close"];
        _close.Font = modern ? new Font("Segoe UI", 11f) : new Font("Verdana", 8.25f);
        _title.ForeColor = SystemInformation.HighContrast ? SystemColors.ControlText : _app.Skin.Modern ? _app.Skin.Text : Color.FromArgb(0, 0, 110);
        _head.Height = LogicalToDeviceUnits(modern ? 38 : 66);
        _filling = true;
        _choice.Items.Clear();
        _choice.Items.AddRange([modern ? l["x.thisPage"] : l["x.startItem"], l["f0mnuView15"], l["f0mnuView16"], l["f0mnuView17"], l["f0mnuView18"]]);
        _choice.SelectedIndex = _page.Length == 0 ? 0 : Array.IndexOf(PageNames, _page);
        _filling = false;
        _choice.AccessibleName = "WebInfo";
        _close.AccessibleName = l["x.close"];
        _close.BackColor = modern ? _app.Skin.Surface : _app.Skin.Face;
        _close.ForeColor = _app.Skin.Text;
        _close.FlatAppearance.BorderSize = 0;
        ShowTitle();
        if (Visible && PageNames.Contains(_page) && !Comparing) _side.Navigate(AddressResolver.InternalBase + _page);
        _head.Invalidate();
    }

    void Arrange_()
    {
        int m = LogicalToDeviceUnits(5), b = LogicalToDeviceUnits(22);
        _title.Location = new Point(LogicalToDeviceUnits(12), (_head.Height - _title.Height) / 2);
        if (!_app.Skin.Modern)
        {
            int row = BandHeight + LogicalToDeviceUnits(3), wide = Math.Max(_close.PreferredSize.Width, LogicalToDeviceUnits(52));
            _choice.SetBounds(m, row, Math.Clamp(_head.Width - wide - 4 * m, 60, LogicalToDeviceUnits(190)), _choice.Height);
            _close.SetBounds(_head.Width - wide - m, row, wide, _choice.Height);
            return;
        }
        m = (_head.Height - b) / 2;
        _close.SetBounds(_head.Width - b - m, m, b, b);
    }

    int BandHeight => LogicalToDeviceUnits(36);

    /// <summary>The grey WebInfo sign of the classic themes.</summary>
    void PaintSign(Graphics g)
    {
        if (_app.Skin.Modern) return;
        var skin = _app.Skin;
        using (var face = new SolidBrush(skin.Face)) g.FillRectangle(face, _head.ClientRectangle);
        if (SystemInformation.HighContrast) { TextRenderer.DrawText(g, _title.Text, Font, new Point(2, 2), SystemColors.ControlText); return; }
        var band = new Rectangle(0, 0, _head.Width, BandHeight);
        using (var grey = new SolidBrush(Color.FromArgb(128, 128, 128))) g.FillRectangle(grey, band);
        g.DrawLine(Pens.Black, 0, band.Bottom - 1, band.Right, band.Bottom - 1);
        const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
        using var big = new Font("Verdana", LogicalToDeviceUnits(21), FontStyle.Bold, GraphicsUnit.Pixel);
        using var small = new Font("Verdana", LogicalToDeviceUnits(10), FontStyle.Bold, GraphicsUnit.Pixel);
        var line = new Rectangle(1, -LogicalToDeviceUnits(2), band.Width - 2, LogicalToDeviceUnits(27));
        TextRenderer.DrawText(g, _title.Text, big, line, skin.Face, Flags);
        TextRenderer.DrawText(g, "@NetSurfer4::: :  :. . .", small, new Rectangle(LogicalToDeviceUnits(2), band.Bottom - LogicalToDeviceUnits(14), band.Width - 4, LogicalToDeviceUnits(13)), Color.Black, Flags);
    }

    public void Open(string page, PageInfo? info)
    {
        _app.Pages.Info = info;
        Select(page);
        _side.Navigate(AddressResolver.InternalBase + page);
    }

    public void Compare(string url)
    {
        Select("compare");
        _side.Navigate(url);
    }

    string _caption = "";

    /// <summary>Shows a web page or a page of an extension as a panel.</summary>
    public void ShowPage(string name, string url, string caption)
    {
        bool same = _page == name && Visible;
        _caption = caption;
        Select(name);
        if (!same) _side.Navigate(url);
    }

    void ShowTitle()
    {
        var l = _app.Lang;
        int i = Array.IndexOf(PageNames, _page);
        _title.Text = !_app.Skin.Modern && i >= 0 ? "WebInfo" : i < 0 ? MainForm.Short(_caption, 40).Replace("&&", "&") : new[] { l["x.thisPage"], l.Plain("f0mnuView15"), l.Plain("f0mnuView16"), l.Plain("f0mnuView17"), l.Plain("f0mnuView18") }[i];
        _title.UseMnemonic = false;
        _head.PerformLayout();
        _head.Invalidate();
    }

    void Select(string page)
    {
        _page = page;
        _filling = true;
        _choice.SelectedIndex = Array.IndexOf(PageNames, page);
        _filling = false;
        ShowTitle();
    }

    public void PageChanged(PageInfo info)
    {
        if (_page is "info" or "history") Open(_page, info);
    }

    public void RefreshPage(string page) { if (_page == page) _side.Navigate(AddressResolver.InternalBase + page); }
    void OnBookmarks() { if (Visible) RefreshPage("bookmarks"); }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _app.BookmarksChanged -= OnBookmarks; _side.Dispose(); }
        base.Dispose(disposing);
    }
}

/// <summary>The small floating browser, called MiniSurfer or "page in page" in version 3.</summary>
sealed class MiniBrowser : Panel
{
    readonly NsApp _app;
    readonly SideView _side;
    readonly ToolStrip _bar = new() { GripStyle = ToolStripGripStyle.Hidden, Dock = DockStyle.Top, CanOverflow = false };
    readonly MarblePanel _title;
    readonly MarblePanel _foot;
    readonly Label _caption = new() { BackColor = Color.Transparent, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    readonly Label _grip = new() { BackColor = Color.Transparent, Dock = DockStyle.Right, Text = "\u25E2", TextAlign = ContentAlignment.BottomRight, Cursor = Cursors.SizeNWSE, AutoSize = false };
    Point _grab;
    bool _started, _placed;

    public MiniBrowser(NsApp app, bool isPrivate)
    {
        _app = app;
        BorderStyle = BorderStyle.FixedSingle;
        _side = new SideView(app, isPrivate) { KeepsDrops = () => true };
        _side.Command += (n, s) => Command?.Invoke(n, s);
        _side.NewWindow += u => OpenInWindow?.Invoke(u);
        _side.Busy += b => _caption.Text = "MiniSurfer" + (b ? " ..." : _side.View.CoreWebView2 is { DocumentTitle.Length: > 0 } c ? " - " + c.DocumentTitle : "");
        _title = new MarblePanel(() => app.Skin) { Dock = DockStyle.Top, Cursor = Cursors.SizeAll };
        _foot = new MarblePanel(() => app.Skin) { Dock = DockStyle.Bottom };
        _title.Controls.Add(_caption);
        _foot.Controls.Add(_grip);
        Controls.AddRange([_side.View, _bar, _title, _foot]);
        _caption.MouseDown += (_, e) => { _grab = e.Location; BringToFront(); };
        _caption.MouseMove += (_, e) => { if (e.Button == MouseButtons.Left) MoveBy(e.X - _grab.X, e.Y - _grab.Y); };
        _grip.MouseDown += (_, e) => _grab = e.Location;
        _grip.MouseMove += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                Size = new Size(Math.Max(LogicalToDeviceUnits(240), Width + e.X - _grab.X), Math.Max(LogicalToDeviceUnits(160), Height + e.Y - _grab.Y));
        };
    }

    public event Action? CloseClicked;
    public event Action<string>? OpenInWindow;
    public event Action<Nic, NicSource>? Command;
    public Func<Keys, bool>? KeyPressed { set => _side.KeyPressed = value; }
    internal WebView2 View => _side.View;

    public void Rebuild()
    {
        var l = _app.Lang;
        _title.Height = LogicalToDeviceUnits(20);
        _foot.Height = LogicalToDeviceUnits(14);
        _grip.Width = LogicalToDeviceUnits(18);
        _caption.ForeColor = _grip.ForeColor = _app.Skin.Text;
        if (_caption.Text.Length == 0) _caption.Text = "MiniSurfer";
        _bar.Renderer = _app.Skin.Renderer;
        _bar.Items.Clear();
        bool modern = _app.Skin.Modern;
        int size = LogicalToDeviceUnits(14);
        _bar.ImageScalingSize = new Size(size, size);
        BackColor = _app.Skin.Surface;
        void Add(string text, string tip, Action click, bool right = false, char glyph = Glyph.Close)
        {
            var b = new ToolStripButton(text) { ToolTipText = tip, Alignment = right ? ToolStripItemAlignment.Right : ToolStripItemAlignment.Left };
            if (modern) { b.DisplayStyle = ToolStripItemDisplayStyle.Image; b.Image = Glyph.Image(glyph, size, _app.Skin.Text); b.Padding = new Padding(LogicalToDeviceUnits(3)); b.AccessibleName = text; }
            b.Click += (_, _) => click();
            _bar.Items.Add(b);
        }
        Add(l["mstb1"], l["f0loadMini1"], () => _side.View.CoreWebView2?.GoBack(), false, Glyph.Back);
        Add(l["mstb3"], l["f0loadMini2"], () => _side.View.CoreWebView2?.GoForward(), false, Glyph.Forward);
        Add(l["mstb5"], l["f0loadMini3"], () => _side.View.CoreWebView2?.Stop(), false, Glyph.Stop);
        Add(l["f0loadMini4"], l["f0loadMini5"], () => _side.View.CoreWebView2?.Reload(), false, Glyph.Reload);
        Add(l["f0loadMini6"], l["f0loadMini7"], AskAddress, false, Glyph.Globe);
        Add("X", l["f0loadMini9"], () => CloseClicked?.Invoke(), true);
    }

    void AskAddress()
    {
        if (Prompt.Ask(FindForm()!, _app.Lang, "MiniSurfer", _app.Lang["x.miniAsk"], "", false) is not { Length: > 0 } text) return;
        var a = AddressResolver.Resolve(text);
        if (a.Kind == AddressKind.Navigate) _side.Navigate(a.Value);
        else if (a.Kind == AddressKind.Search) _side.Navigate(_app.Search.Query(a.Value));
    }

    public void Place(Rectangle area)
    {
        if (!_placed) Size = new Size(LogicalToDeviceUnits(360), LogicalToDeviceUnits(280));
        if (!_placed || !area.IntersectsWith(Bounds)) Location = new Point(area.Left + LogicalToDeviceUnits(12), area.Top + LogicalToDeviceUnits(12));
        _placed = true;
    }

    public void Start(string url)
    {
        if (_started) return;
        _started = true;
        _side.Navigate(url);
    }

    void MoveBy(int dx, int dy)
    {
        if (Parent == null) return;
        Location = new Point(Math.Clamp(Left + dx, 40 - Width, Parent.Width - 40), Math.Clamp(Top + dy, 0, Math.Max(0, Parent.Height - 20)));
    }

    protected override void Dispose(bool disposing) { if (disposing) _side.Dispose(); base.Dispose(disposing); }
}
