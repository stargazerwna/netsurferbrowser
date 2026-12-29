using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using NetSurfer.Core;

namespace NetSurfer;

/// <summary>Drawing that the classic themes share: the raised and sunken edges of Windows 2000.</summary>
static class Retro
{
    /// <summary>The classic themes draw their own window frame, except with the high contrast colours of Windows.</summary>
    public static bool Frame(SkinSet s) => !s.Modern && !SystemInformation.HighContrast;

    /// <summary>Raised ridges, as on the left of every toolbar.</summary>
    public static void Ridges(Graphics g, int x, int top, int bottom, int count)
    {
        using var light = new Pen(Color.FromArgb(235, Color.White));
        using var dark = new Pen(Color.FromArgb(128, 128, 128));
        for (int i = 0; i < count; i++, x += 4)
        {
            g.DrawLine(light, x, top, x, bottom);
            g.DrawLine(dark, x + 2, top, x + 2, bottom);
        }
    }

    public static void Edge(Graphics g, Rectangle r, Border3DStyle style) => ControlPaint.DrawBorder3D(g, r, style);

    [DllImport("uxtheme", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(nint h, string? app, string? list);
    /// <summary>Gives a list box or button the square look from before Windows XP, or takes it away again.</summary>
    public static void OldLook(Control c, bool on) { if (c.IsHandleCreated) _ = SetWindowTheme(c.Handle, on ? "" : null, on ? "" : null); }
}

/// <summary>The title bar of the classic themes: dark blue to light blue, with three small square buttons.</summary>
sealed class RetroCaption : Control
{
    readonly Key _min, _max, _close;
    bool _active = true;

    public RetroCaption()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        (_min, _max, _close) = (new(Glyph.Minimize), new(Glyph.Maximize), new(Glyph.Close));
        _min.Click += (_, _) => { if (FindForm() is { } f) f.WindowState = FormWindowState.Minimized; };
        _max.Click += (_, _) => { if (FindForm() is { } f) f.WindowState = f.WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized; };
        _close.Click += (_, _) => FindForm()?.Close();
        Controls.AddRange([_min, _max, _close]);
    }

    public bool Active { set { if (_active != value) { _active = value; Invalidate(); } } }
    public bool Maximized { set => _max.Symbol = value ? Glyph.Restore : Glyph.Maximize; }

    public void NameButtons(string close) => (_close.AccessibleName, _max.AccessibleName, _min.AccessibleName) = (close, "Maximize", "Minimize");

    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        int gap = LogicalToDeviceUnits(2), h = Height - 2 * gap, w = h + gap;
        _close.SetBounds(Width - w - gap, gap, w, h);
        _max.SetBounds(_close.Left - w - gap, gap, w, h);
        _min.SetBounds(_max.Left - w, gap, w, h);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var r = ClientRectangle;
        if (r.Width == 0 || r.Height == 0) return;
        using (var b = new LinearGradientBrush(r, _active ? Color.FromArgb(10, 36, 106) : Color.FromArgb(110, 110, 110), _active ? Color.FromArgb(166, 202, 240) : Color.FromArgb(192, 192, 192), 0f) { WrapMode = WrapMode.TileFlipX }) g.FillRectangle(b, r);
        int size = LogicalToDeviceUnits(16), gap = LogicalToDeviceUnits(2);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(Assets.Image("retro_icon.png"), gap, (r.Height - size) / 2, size, size);
        int x = size + 2 * gap;
        TextRenderer.DrawText(g, Text, Font, new Rectangle(x, 0, Math.Max(0, _min.Left - x - gap), r.Height), Color.White,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
    }

    /// <summary>Everything but the buttons behaves as the title bar of the window.</summary>
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x84) { m.Result = -1; return; }
        base.WndProc(ref m);
    }

    /// <summary>Not a Button: after a change between a dark theme and a light one, Windows Forms leaves those to Windows, which draws them blank.</summary>
    internal sealed class Key : Control, IButtonControl
    {
        char _symbol;
        bool _down;

        public Key(char symbol)
        {
            _symbol = symbol;
            TabStop = false;
            AccessibleRole = AccessibleRole.PushButton;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable | ControlStyles.StandardDoubleClick, false);
        }

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public DialogResult DialogResult { get; set; }
        public void NotifyDefault(bool value) { }
        public void PerformClick() => OnClick(EventArgs.Empty);
        protected override AccessibleObject CreateAccessibilityInstance() => new Reader(this);

        /// <summary>Lets a screen reader press the button.</summary>
        sealed class Reader(Key key) : ControlAccessibleObject(key)
        {
            public override string DefaultAction => "Press";
            public override void DoDefaultAction() { if (key.IsHandleCreated) key.BeginInvoke(key.PerformClick); }
        }

        public char Symbol { set { if (_symbol != value) { _symbol = value; Invalidate(); } } }

        protected override void OnMouseDown(MouseEventArgs e) { _down = e.Button == MouseButtons.Left; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseMove(MouseEventArgs e) { bool d = e.Button == MouseButtons.Left && ClientRectangle.Contains(e.Location); if (d != _down) { _down = d; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (var b = new SolidBrush(SkinSet.WindowsFace)) e.Graphics.FillRectangle(b, ClientRectangle);
            Retro.Edge(e.Graphics, ClientRectangle, _down ? Border3DStyle.Sunken : Border3DStyle.Raised);
            int push = _down ? 1 : 0;
            Glyph.Draw(e.Graphics, _symbol, new RectangleF(push, push, Width, Height), Color.Black, LogicalToDeviceUnits(9));
        }
    }
}

/// <summary>The frame of the window in the classic themes.</summary>
sealed partial class MainForm
{
    readonly RetroCaption _caption = new() { Dock = DockStyle.Top, Visible = false };
    readonly ToolStrip _browse = NewBar();
    /// <summary>The window draws its own title bar: the tab bar in the modern look, the blue one in the classic look.</summary>
    bool _ownFrame;

    internal RetroCaption Caption => _caption;
    bool RetroFrame => _ownFrame && !Modern;
    bool Covered => _screen != ScreenMode.Normal || _pageFullScreen;

    void ArrangeRetro()
    {
        var s = _app.Skin;
        bool own = s.Modern || Retro.Frame(s);
        if (_ownFrame != own) { _ownFrame = own; UpdateFrame(); }
        int U(int n) => LogicalToDeviceUnits(n);
        _caption.Font = new Font("Tahoma", 8.25f, FontStyle.Bold);
        _caption.Height = U(20);
        _caption.NameButtons(L["x.close"]);
        _menu.Font = _nav.Font = _links.Font = _go.Font = _browse.Font = _full.Font = _tabBar.Font = Font;
        // The ridges at the left need room.
        int left = s.Modern ? 3 : U(13);
        _nav.Padding = _links.Padding = _full.Padding = new Padding(left, 0, 3, 0);
        _menu.Padding = s.Modern ? new Padding(6, 2, 0, 2) : new Padding(left, U(1), 0, U(1));
        _go.Padding = _browse.Padding = s.Modern ? new Padding(3, 0, 3, 0) : Padding.Empty;
        _status.Padding = s.Modern ? new Padding(1, 0, 14, 0) : new Padding(U(2), U(1), U(18), U(1));
        foreach (var bar in new[] { _nav, _links, _full, _menu }) bar.Tag = s.Modern ? null : NsRenderer.Band;
        _splitter.Width = s.Modern ? 5 : U(10);
        foreach (var box in new[] { _mode, _address }) ((SafeComboBox)box).OldLook = Retro.Frame(s);
        FitFrame();
        if (IsHandleCreated) SquareWindow();
    }

    void FitFrame()
    {
        var p = new Padding(RetroFrame && !Covered && WindowState != FormWindowState.Maximized ? LogicalToDeviceUnits(3) : 0);
        if (Padding != p) Padding = p;
        _pages.Padding = new Padding(Modern || Covered ? 0 : 2);
        if (RetroFrame) Invalidate();
    }

    void SquareWindow()
    {
        int corners = RetroFrame ? 1 : 0;
        _ = DwmSetWindowAttribute(Handle, 33, ref corners, 4);
        if (RetroFrame) ModernRenderer.ColourFrame(Handle, false, Color.FromArgb(64, 64, 64));
    }

    void HookRetro()
    {
        _pages.Paint += (_, e) => { if (_pages.Padding.Left > 0) Retro.Edge(e.Graphics, _pages.ClientRectangle, Border3DStyle.Sunken); };
        _pages.Resize += (_, _) => { if (!Modern) _pages.Invalidate(); };
        _splitter.Paint += (_, e) => { if (!Modern) Retro.Ridges(e.Graphics, _splitter.Width / 2 - 3, 0, _splitter.Height, 2); };
        _addressRow.Paint += (_, e) =>
        {
            if (Modern) return;
            NsRenderer.BandEdges(e.Graphics, _addressRow.ClientRectangle);
            Retro.Ridges(e.Graphics, LogicalToDeviceUnits(3), 3, _addressRow.Height - 4, 1);
        };
        _status.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left || Padding.Left == 0 || e.X < _status.Width - LogicalToDeviceUnits(16)) return;
            _status.Capture = false;
            SendMessage(Handle, 0xA1, 17, 0); // drags the lower right corner
        };
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Padding.Left > 0) Retro.Edge(e.Graphics, ClientRectangle, Border3DStyle.Raised);
    }

    protected override void OnActivated(EventArgs e) { base.OnActivated(e); _caption.Active = true; }
    protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); _caption.Active = false; }

    /// <summary>Which part of the frame is under the mouse, in the codes of Windows.</summary>
    int FramePart(Point p)
    {
        const int Client = 1, Title = 2;
        int b = Padding.Left, corner = LogicalToDeviceUnits(12);
        if (b > 0)
        {
            bool left = p.X < b, right = p.X >= ClientSize.Width - b, top = p.Y < b, bottom = p.Y >= ClientSize.Height - b;
            if (left || right || top || bottom)
            {
                bool nearLeft = p.X < corner, nearRight = p.X >= ClientSize.Width - corner, nearTop = p.Y < corner, nearBottom = p.Y >= ClientSize.Height - corner;
                return nearTop && nearLeft ? 13 : nearTop && nearRight ? 14 : nearBottom && nearLeft ? 16 : nearBottom && nearRight ? 17 : left ? 10 : right ? 11 : top ? 12 : 15;
            }
        }
        return _caption.Visible && p.Y < _caption.Bottom ? Title : Client;
    }

    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(nint h, int what, ref int value, int size);
    [DllImport("user32")] static extern nint SendMessage(nint h, int message, nint w, nint l);
}
