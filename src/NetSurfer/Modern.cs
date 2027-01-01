using System.Collections.Concurrent;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace NetSurfer;

/// <summary>Line icons from the icon font of Windows, in any colour and size.</summary>
static class Glyph
{
    public const char Back = '\uE72B', Forward = '\uE72A', Reload = '\uE72C', Stop = '\uE711', Home = '\uE80F', Search = '\uE721', Print = '\uE749', FullScreen = '\uE740',
        History = '\uE81C', Translate = '\uE8C1', Mini = '\uE8A7', Info = '\uE946', Add = '\uE710', Close = '\uE8BB', Minimize = '\uE921', Maximize = '\uE922', Restore = '\uE923',
        Lock = '\uE72E', Star = '\uE734', StarFull = '\uE735', Bookmarks = '\uE8F1', Cloud = '\uE753', Download = '\uE896', Settings = '\uE713', Themes = '\uE790', Extensions = '\uEA86',
        Folder = '\uE8B7', Globe = '\uE774', Help = '\uE897', Compare = '\uE89F', File = '\uE8A5', Shield = '\uEA18';

    static readonly string Family = new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" }.FirstOrDefault(f => FontFamily.Families.Any(x => x.Name == f)) ?? "Segoe UI Symbol";
    static readonly ConcurrentDictionary<(char, int, int), Bitmap> Cache = new();

    public static char ForButton(string key) => key switch
    {
        "Back" => Back, "Forward" => Forward, "Stop" => Stop, "Reload" => Reload, "Home" => Home, "Search" => Search, "Print" => Print, "FullScreen" => FullScreen,
        "History" => History, "Translate!" => Translate, "MiniBrowser" => Mini, _ => Info,
    };

    /// <summary>Shared images. Callers must not dispose them.</summary>
    public static Bitmap Image(char c, int size, Color color) => Cache.GetOrAdd((c, size, color.ToArgb()), k =>
    {
        var b = new Bitmap(k.Item2, k.Item2, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(b);
        Draw(g, k.Item1, new RectangleF(0, 0, k.Item2, k.Item2), Color.FromArgb(k.Item3), k.Item2);
        return b;
    });

    public static void Draw(Graphics g, char c, RectangleF r, Color color, float size)
    {
        var old = g.TextRenderingHint;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using var font = new Font(Family, size, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(color);
        using var format = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoClip | StringFormatFlags.NoWrap };
        g.DrawString(c.ToString(), font, brush, new RectangleF(r.X, r.Y + size / 24, r.Width, r.Height), format);
        g.TextRenderingHint = old;
    }
}

static class Shapes
{
    public static void Round(this Graphics g, Rectangle r, int radius, Color fill, Color? border = null, float width = 1)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        var old = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Path(border == null ? new RectangleF(r.X - 0.5f, r.Y - 0.5f, r.Width, r.Height) : new RectangleF(r.X, r.Y, r.Width - 1, r.Height - 1), radius);
        using (var b = new SolidBrush(fill)) g.FillPath(b, path);
        if (border is { } c) using (var p = new Pen(c, width)) g.DrawPath(p, path);
        g.SmoothingMode = old;
    }

    static GraphicsPath Path(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d < 1) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}

/// <summary>Flat bars, rounded highlights and line icons in the colours of the theme.</summary>
sealed class ModernRenderer(SkinSet skin) : ToolStripRenderer
{
    int Radius(ToolStrip? s) => (s?.LogicalToDeviceUnits(Math.Min(skin.Theme.Radius, 8))) ?? 4;
    Color BackOf(ToolStrip? s) => s is TabStrip t ? t.Bar : s is StatusStrip or { Name: "rail" } ? skin.Back : skin.Surface;
    Color TextOn(ToolStrip? s) => BackOf(s) == skin.Surface ? skin.Text : SkinSet.ReadableOn(skin.BarText, BackOf(s));
    static bool Lit(ToolStripItem i) => i.Enabled && (i.Selected || i.Pressed);

    protected override void Initialize(ToolStrip toolStrip)
    {
        base.Initialize(toolStrip);
        if (toolStrip is not ToolStripDropDown) return;
        if (toolStrip.IsHandleCreated) RoundWindow(toolStrip.Handle);
        toolStrip.HandleCreated += (_, _) => RoundWindow(toolStrip.Handle);
    }

    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(nint h, int what, ref int value, int size);
    /// <summary>Windows 11 rounds the corners. Older versions ignore this.</summary>
    public static void RoundWindow(nint h) { int small = 3; _ = DwmSetWindowAttribute(h, 33, ref small, 4); }
    public static void ColourFrame(nint h, bool dark, Color? border)
    {
        int on = dark ? 1 : 0, c = border is { } b ? ColorTranslator.ToWin32(b) : -1; // -1 is the normal colour
        _ = DwmSetWindowAttribute(h, 20, ref on, 4);
        _ = DwmSetWindowAttribute(h, 34, ref c, 4);
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var b = new SolidBrush(BackOf(e.ToolStrip));
        e.Graphics.FillRectangle(b, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        if (e.ToolStrip is not ToolStripDropDown) return;
        using var p = new Pen(skin.Line);
        e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (Lit(e.Item)) e.Graphics.Round(new Rectangle(3, 1, e.Item.Width - 6, e.Item.Height - 2), Radius(e.ToolStrip) / 2 + 1, SkinSet.Mix(skin.Surface, skin.Accent, 0.22));
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        var c = TextOn(e.ToolStrip);
        e.TextColor = !e.Item.Enabled ? SkinSet.Mix(c, BackOf(e.ToolStrip), 0.5) : e.Item is ToolStripStatusLabel { IsLink: true } ? skin.Accent : c;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = SkinSet.Mix(TextOn(e.Item?.Owner), BackOf(e.Item?.Owner), 0.3);
        base.OnRenderArrow(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) =>
        TextRenderer.DrawText(e.Graphics, "\u2713", e.Item.Font, e.ImageRectangle, skin.Accent, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

    protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e)
    {
        if (e.Image is not { } image) return;
        e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        if (e.Item.Enabled) { e.Graphics.DrawImage(image, e.ImageRectangle); return; }
        using var ia = new ImageAttributes();
        ia.SetColorMatrix(new ColorMatrix { Matrix33 = 0.35f });
        e.Graphics.DrawImage(image, e.ImageRectangle, 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, ia);
    }

    protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
    {
        if (e.Item is TabItem tab) { tab.PaintTab(e.Graphics); return; }
        Edge(e, e.Item is ToolStripButton { Checked: true });
    }

    protected override void OnRenderDropDownButtonBackground(ToolStripItemRenderEventArgs e) => Edge(e, false);
    protected override void OnRenderSplitButtonBackground(ToolStripItemRenderEventArgs e) => Edge(e, false);

    protected override void OnRenderOverflowButtonBackground(ToolStripItemRenderEventArgs e)
    {
        Edge(e, false);
        TextRenderer.DrawText(e.Graphics, "\u00BB", e.Item.Font, new Rectangle(Point.Empty, e.Item.Size), TextOn(e.ToolStrip), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using var p = new Pen(SkinSet.Mix(BackOf(e.ToolStrip), TextOn(e.ToolStrip), 0.2));
        var s = e.Item.Size;
        if (e.Vertical) e.Graphics.DrawLine(p, s.Width / 2, s.Height / 4, s.Width / 2, s.Height * 3 / 4);
        else e.Graphics.DrawLine(p, 8, s.Height / 2, s.Width - 9, s.Height / 2);
    }

    void Edge(ToolStripItemRenderEventArgs e, bool isChecked)
    {
        if (!Lit(e.Item) && !isChecked) return;
        Color back = BackOf(e.ToolStrip), text = TextOn(e.ToolStrip);
        var fill = e.Item is AddExtensionButton ? SkinSet.Mix(skin.Accent, back, 0.75) : isChecked ? SkinSet.Mix(back, skin.Accent, 0.28) : SkinSet.Mix(back, text, e.Item.Pressed ? 0.18 : 0.1);
        e.Graphics.Round(new Rectangle(1, 1, e.Item.Width - 2, e.Item.Height - 2), Radius(e.ToolStrip), fill);
    }
}

/// <summary>The button that a store page gets in the toolbar.</summary>
sealed class AddExtensionButton(string text) : ToolStripButton(text);

/// <summary>Holds the Location box. In the modern look it draws a rounded field with an icon and a bookmark star around it.</summary>
sealed class AddressField : Panel
{
    readonly Func<SkinSet> _skin;
    readonly Panel _clip = new();
    readonly ComboBox _box;
    char _icon = Glyph.Globe;
    bool _marked, _hotLeft, _hotRight, _hotShield;
    bool? _protected;
    int _blocked;
    readonly ToolTip _tip = new();

    public AddressField(Func<SkinSet> skin, ComboBox box)
    {
        _skin = skin;
        _box = box;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        _box.Anchor = AnchorStyles.None;
        _clip.Controls.Add(_box);
        Controls.Add(_clip);
        _box.GotFocus += (_, _) => Invalidate();
        _box.LostFocus += (_, _) => Invalidate();
    }

    public event Action? IconClicked, StarClicked, ShieldClicked;

    /// <summary>The shield shows how many trackers were blocked. It is not there for pages that are not on the web.</summary>
    public void ShowShield(bool? on, int blocked, string tip)
    {
        if (_protected == on && _blocked == blocked) return;
        bool room = _protected.HasValue != on.HasValue;
        (_protected, _blocked) = (on, blocked);
        _shieldTip = tip;
        if (_hotShield) _tip.SetToolTip(this, tip);
        if (room) PerformLayout();
        Invalidate();
    }

    string _shieldTip = "";
    internal string ShieldTip => _shieldTip;
    protected override void Dispose(bool disposing) { if (disposing) _tip.Dispose(); base.Dispose(disposing); }

    public void Show(char icon, bool marked)
    {
        if (_icon == icon && _marked == marked) return;
        (_icon, _marked) = (icon, marked);
        Invalidate();
    }

    public void Restyle(Font font)
    {
        var s = _skin();
        _box.Font = font;
        _box.FlatStyle = s.Modern ? FlatStyle.Flat : FlatStyle.Standard;
        _box.BackColor = s.Modern ? s.Field : SystemColors.Window;
        _box.ForeColor = s.Modern ? SkinSet.ReadableOn(s.Text, s.Field) : SystemColors.WindowText;
        _clip.BackColor = _box.BackColor;
        BackColor = s.Modern ? s.Surface : s.Back;
        Height = s.Modern ? LogicalToDeviceUnits(30) : _box.Height;
        PerformLayout();
        Invalidate();
    }

    int Side => LogicalToDeviceUnits(32);
    Rectangle Left_ => new(0, 0, Side, Height);
    Rectangle Right_ => new(Width - Side, 0, Side, Height);
    int ShieldWidth => _protected == null ? 0 : LogicalToDeviceUnits(44);
    Rectangle Shield_ => new(Width - Side - ShieldWidth, 0, ShieldWidth, Height);

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (!_skin().Modern) { _clip.Bounds = ClientRectangle; _box.SetBounds(0, 0, Width, _box.Height); return; }
        // The border and the arrow of the box stay outside the part that shows. The arrow key still opens its list.
        int edge = 3, inner = Math.Min(_box.Height - 2 * edge, Height - 4);
        _clip.SetBounds(Side, (Height - inner) / 2, Math.Max(10, Width - 2 * Side - ShieldWidth), inner);
        _box.SetBounds(-edge, -edge, _clip.Width + 2 * edge + SystemInformation.VerticalScrollBarWidth, _box.Height);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var s = _skin();
        if (!s.Modern) return;
        bool focus = _box.Focused;
        e.Graphics.Round(ClientRectangle, LogicalToDeviceUnits(Math.Min(s.Theme.Radius + 4, 15)), s.Field, focus ? s.Accent : s.Field, LogicalToDeviceUnits(1) + 0.5f);
        int size = LogicalToDeviceUnits(14);
        var dim = SkinSet.ReadableOn(s.Dim, s.Field);
        Glyph.Draw(e.Graphics, _icon, Left_, _hotLeft ? s.Accent : dim, size);
        if (_protected is { } on)
        {
            var r = Shield_;
            var color = _hotShield ? s.Accent : on ? dim : Color.FromArgb(214, 84, 48);
            bool number = on && _blocked > 0;
            Glyph.Draw(e.Graphics, Glyph.Shield, number ? new Rectangle(r.X, 0, r.Width / 2, Height) : r, color, size);
            using var small = new Font("Segoe UI", 8f);
            if (number) TextRenderer.DrawText(e.Graphics, _blocked > 99 ? "99+" : _blocked.ToString(), small, new Rectangle(r.X + r.Width / 2 - LogicalToDeviceUnits(1), 0, r.Width / 2 + LogicalToDeviceUnits(4), Height), color, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding);
        }
        Glyph.Draw(e.Graphics, _marked ? Glyph.StarFull : Glyph.Star, Right_, _marked ? Color.FromArgb(224, 144, 32) : _hotRight ? s.Accent : dim, size);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        bool l = Left_.Contains(e.Location), r = Right_.Contains(e.Location), m = _skin().Modern && Shield_.Contains(e.Location);
        if (m != _hotShield) { _hotShield = m; _tip.SetToolTip(this, m ? _shieldTip : null); Invalidate(); }
        Cursor = l || r || m ? Cursors.Hand : Cursors.IBeam;
        if (l != _hotLeft || r != _hotRight) { (_hotLeft, _hotRight) = (l, r); Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hotLeft = _hotRight = _hotShield = false; Invalidate(); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left || !_skin().Modern) return;
        if (Left_.Contains(e.Location)) IconClicked?.Invoke();
        else if (Right_.Contains(e.Location)) StarClicked?.Invoke();
        else if (Shield_.Contains(e.Location)) { _tip.Hide(this); ShieldClicked?.Invoke(); }
        else _box.Focus();
    }
}

/// <summary>
/// On a screen with another scale, Windows Forms gives a list box its new font while its window is still being made. The control then
/// destroys that window to make it again, and the program stops with "Error creating window handle". Here the font waits until the window is there.
/// </summary>
sealed class SafeComboBox : ComboBox
{
    bool _creating, _fontWaits, _old;

    /// <summary>Square, with a raised arrow button, for the classic themes.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool OldLook { get => _old; set { if (_old != value) { _old = value; Retro.OldLook(this, value); } } }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); if (_old) Retro.OldLook(this, true); }

    protected override void CreateHandle()
    {
        _creating = true;
        try { base.CreateHandle(); }
        finally { _creating = false; }
        if (!_fontWaits) return;
        _fontWaits = false;
        base.OnFontChanged(EventArgs.Empty);
    }

    protected override void OnFontChanged(EventArgs e)
    {
        if (_creating) _fontWaits = true; else base.OnFontChanged(e);
    }
}
