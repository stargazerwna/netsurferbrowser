using System.Collections.Concurrent;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Reflection;
using NetSurfer.Core;

namespace NetSurfer;

static class Assets
{
    static readonly ConcurrentDictionary<string, Bitmap> Cache = new();

    public static Stream Open(string name) =>
        Assembly.GetExecutingAssembly().GetManifestResourceStream("asset." + name) ?? throw new FileNotFoundException(name);

    /// <summary>Shared images. Callers must not dispose them.</summary>
    public static Bitmap Image(string name) => Cache.GetOrAdd(name, n =>
    {
        using var s = Open(n);
        using var b = new Bitmap(s);
        return new Bitmap(b);
    });

    public static Icon AppIcon { get; } = new(Open("netsurfer.ico"));
}

/// <summary>The original artwork in the chosen skin, and the renderer that puts it on menus and toolbars.</summary>
sealed class SkinSet
{
    static readonly string[] PageAssets = ["star_small.png", "folder.png"];
    readonly byte[] _pageMarble;

    public SkinSet(Theme theme)
    {
        Theme = theme;
        if (theme.Classic is not { } skin)
        {
            Rgb back = theme.BackColor, surface = theme.SurfaceColor, text = theme.TextColor.ReadableOn(surface);
            (Back, Surface, Text) = (Paint_(back), Paint_(surface), Paint_(text));
            BarText = Paint_(theme.TextColor.ReadableOn(back));
            Dim = Paint_(text.Mix(surface, 0.3).ReadableOn(surface));
            Accent = Paint_(theme.AccentColor.ReadableOn(surface, 3));
            Line = Paint_(surface.Mix(text, 0.18));
            Face = Back;
            Field = Paint_(theme.IsDark ? surface.Mix(Rgb.Black, 0.28) : surface.Mix(text, 0.06));
            _pageMarble = [];
            Renderer = new ModernRenderer(this);
            return;
        }
        Text = BarText = SystemInformation.HighContrast ? SystemColors.ControlText : Color.Black;
        Surface = Field = Color.White;
        Dim = Color.FromArgb(70, 70, 70);
        Accent = Line = Color.FromArgb(0, 0, 110);
        Texture = skin switch
        {
            Skin.GreyMarble => Assets.Image("marble.jpg"),
            Skin.BlueSeaMarble => Tint(Assets.Image("marble.jpg"), Color.FromArgb(140, 196, 236), 0.62f),
            _ => null,
        };
        Back = SystemInformation.HighContrast ? SystemColors.Control : skin switch { Skin.GreyMarble => Color.FromArgb(188, 188, 188), Skin.BlueSeaMarble => Color.FromArgb(166, 203, 230), _ => WindowsFace };
        Face = SystemInformation.HighContrast ? SystemColors.Control : skin == Skin.BlueSeaMarble ? Color.FromArgb(202, 220, 234) : WindowsFace;
        using var light = Tint(Assets.Image("marble.jpg"), Color.White, 0.86f);
        _pageMarble = Png(light);
        Renderer = new NsRenderer(this);
    }

    public Bitmap? Texture { get; }
    public Theme Theme { get; }
    /// <summary>The layout with tabs in the title bar, as opposed to the bars of version 3.</summary>
    public bool Modern => Theme.Classic == null;
    public Color Back { get; }
    /// <summary>The parts without marble: the window frame, the status bar and the tabs.</summary>
    public Color Face { get; }
    /// <summary>The grey of Windows 2000.</summary>
    public static readonly Color WindowsFace = Color.FromArgb(212, 208, 200);
    public Color Surface { get; }
    public Color Text { get; }
    /// <summary>Text on the tab bar.</summary>
    public Color BarText { get; }
    public Color Dim { get; }
    public Color Accent { get; }
    public Color Line { get; }
    public Color Field { get; }

    static Color Paint_(Rgb c) => Color.FromArgb(c.R, c.G, c.B);
    public static Color Mix(Color a, Color b, double amount) => Paint_(new Rgb(a.R, a.G, a.B).Mix(new Rgb(b.R, b.G, b.B), amount));
    public static Color ReadableOn(Color c, Color back) => Paint_(new Rgb(c.R, c.G, c.B).ReadableOn(new Rgb(back.R, back.G, back.B)));

    public ToolStripRenderer Renderer { get; }

    public void Paint(Graphics g, Rectangle r)
    {
        if (Modern)
        {
            using var s = new SolidBrush(Surface);
            g.FillRectangle(s, r);
            return;
        }
        if (Texture == null || SystemInformation.HighContrast)
        {
            using var f = new SolidBrush(Face);
            g.FillRectangle(f, r);
            return;
        }
        using var b = new TextureBrush(Texture);
        g.FillRectangle(b, r);
    }

    public byte[]? PageAsset(string name) => name switch
    {
        "marble-light.png" => Texture == null ? null : _pageMarble,
        "gohome.jpg" or "cyber.gif" or "netsurfer.webp" => Bytes(name),
        _ => PageAssets.Contains(name) ? Png(Assets.Image(name)) : null,
    };

    static byte[] Bytes(string name)
    {
        using var s = Assets.Open(name);
        using var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }

    static byte[] Png(Bitmap b)
    {
        using var m = new MemoryStream();
        b.Save(m, ImageFormat.Png);
        return m.ToArray();
    }

    /// <summary>Blends the marble towards a colour. Blue-sea is recreated this way: its bitmap (rid_starmarble2) has not been found.</summary>
    static Bitmap Tint(Bitmap source, Color c, float amount)
    {
        var result = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(result);
        using var ia = new ImageAttributes();
        float k = 1 - amount;
        ia.SetColorMatrix(new ColorMatrix(
        [
            [k, 0, 0, 0, 0], [0, k, 0, 0, 0], [0, 0, k, 0, 0], [0, 0, 0, 1, 0],
            [c.R / 255f * amount, c.G / 255f * amount, c.B / 255f * amount, 0, 1],
        ]));
        g.DrawImage(source, new Rectangle(0, 0, source.Width, source.Height), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel, ia);
        return result;
    }
}

/// <summary>Marble background, blue gradient highlight, and stars that turn from blue to gold under the mouse.</summary>
sealed class NsRenderer(SkinSet skin) : ToolStripProfessionalRenderer
{
    static readonly Color HighlightFrom = Color.FromArgb(0, 0, 110), HighlightTo = Color.FromArgb(20, 100, 190);

    static bool Lit(ToolStripItem i) => i.Enabled && (i.Selected || i.Pressed);

    /// <summary>Marks a bar that fills a whole row, with ridges at its left.</summary>
    public static readonly object Band = new();

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        var bar = e.ToolStrip;
        if (bar is StatusStrip or TabStrip)
        {
            using var b = new SolidBrush(skin.Face);
            e.Graphics.FillRectangle(b, e.AffectedBounds);
            if (bar is StatusStrip && bar.FindForm() is { WindowState: FormWindowState.Normal }) SizeGrip(e.Graphics, bar);
            return;
        }
        skin.Paint(e.Graphics, e.AffectedBounds);
        if (bar.Tag == Band) Retro.Ridges(e.Graphics, bar.LogicalToDeviceUnits(3), 3, bar.Height - 4, bar is MenuStrip ? 1 : 2);
    }

    static void SizeGrip(Graphics g, ToolStrip bar)
    {
        int size = bar.LogicalToDeviceUnits(13), step = bar.LogicalToDeviceUnits(4), right = bar.Width - 2, bottom = bar.Height - 2;
        using var light = new Pen(Color.White);
        using var dark = new Pen(Color.FromArgb(128, 128, 128));
        for (int i = step; i <= size; i += step)
        {
            g.DrawLine(light, right - i, bottom, right, bottom - i);
            g.DrawLine(dark, right - i + 1, bottom, right, bottom - i + 1);
        }
    }

    /// <summary>The light line above a row and the dark one below it.</summary>
    public static void BandEdges(Graphics g, Rectangle r)
    {
        using var light = new Pen(Color.FromArgb(200, Color.White));
        using var dark = new Pen(Color.FromArgb(110, Color.Black));
        g.DrawLine(light, 0, 0, r.Right, 0);
        g.DrawLine(dark, 0, r.Bottom - 1, r.Right, r.Bottom - 1);
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        var r = new Rectangle(Point.Empty, e.ToolStrip.Size);
        if (e.ToolStrip is ToolStripDropDown) ControlPaint.DrawBorder(e.Graphics, r, Color.FromArgb(0, 0, 110), ButtonBorderStyle.Solid);
        else if (e.ToolStrip.Tag == Band) BandEdges(e.Graphics, r);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!Lit(e.Item)) return;
        var r = new Rectangle(1, 0, e.Item.Width - 2, e.Item.Height);
        if (r.Width <= 0 || r.Height <= 0) return;
        using var b = new LinearGradientBrush(r, HighlightFrom, HighlightTo, 0f);
        e.Graphics.FillRectangle(b, r);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        // The bar shows its shortcut letters all the time, as it did then.
        if (e.ToolStrip is MenuStrip) e.TextFormat &= ~TextFormatFlags.HidePrefix;
        if (!e.Item.Enabled && e.ToolStrip is not ToolStripDropDown)
            TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, new Rectangle(e.TextRectangle.X + 1, e.TextRectangle.Y + 1, e.TextRectangle.Width, e.TextRectangle.Height), Color.White, e.TextFormat);
        e.TextColor = !e.Item.Enabled ? Color.FromArgb(105, 105, 105)
            : e.Item is ToolStripMenuItem && Lit(e.Item) ? Color.White
            : e.Item is ToolStripStatusLabel { IsLink: true } l ? l.LinkColor : skin.Text;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = e.Item is ToolStripMenuItem && Lit(e.Item) ? Color.White : e.Item is { Enabled: false } ? Color.FromArgb(105, 105, 105) : skin.Text;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var color = Lit(e.Item) ? Color.White : skin.Text;
        TextRenderer.DrawText(e.Graphics, "\u2713", e.Item.Font, e.ImageRectangle, color, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e)
    {
        var image = e.Image;
        if (image == null) return;
        if (ReferenceEquals(image, Assets.Image("star_blue.png")) && Lit(e.Item)) image = Assets.Image("star_gold.png");
        e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        if (e.Item.Enabled) e.Graphics.DrawImage(image, e.ImageRectangle);
        else
        {
            using var ia = new ImageAttributes();
            ia.SetColorMatrix(new ColorMatrix([[.3f, .3f, .3f, 0, 0], [.4f, .4f, .4f, 0, 0], [.2f, .2f, .2f, 0, 0], [0, 0, 0, .45f, 0], [0, 0, 0, 0, 1]]));
            e.Graphics.DrawImage(image, e.ImageRectangle, 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, ia);
        }
    }

    protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
    {
        if (e.Item is TabItem tab) { tab.PaintTab(e.Graphics); return; }
        Edge(e.Graphics, new Rectangle(Point.Empty, e.Item.Size), e.Item, e.Item is ToolStripButton { Checked: true });
    }

    protected override void OnRenderDropDownButtonBackground(ToolStripItemRenderEventArgs e) =>
        Edge(e.Graphics, new Rectangle(Point.Empty, e.Item.Size), e.Item, false);

    protected override void OnRenderOverflowButtonBackground(ToolStripItemRenderEventArgs e)
    {
        var r = new Rectangle(Point.Empty, e.Item.Size);
        Edge(e.Graphics, r, e.Item, false);
        TextRenderer.DrawText(e.Graphics, "\u00BB", e.Item.Font, r, skin.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    protected override void OnRenderSplitButtonBackground(ToolStripItemRenderEventArgs e)
    {
        var s = (ToolStripSplitButton)e.Item;
        Edge(e.Graphics, new Rectangle(Point.Empty, s.Size), s, false);
        DrawArrow(new ToolStripArrowRenderEventArgs(e.Graphics, s, s.DropDownButtonBounds, s.Enabled ? skin.Text : Color.FromArgb(105, 105, 105), ArrowDirection.Down));
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using var light = new Pen(Color.FromArgb(190, Color.White));
        using var dark = new Pen(Color.FromArgb(120, Color.Black));
        var s = e.Item.Size;
        if (e.Vertical && e.ToolStrip?.Tag == Band) Retro.Ridges(e.Graphics, s.Width / 2 - 5, 4, s.Height - 5, 3);
        else if (e.Vertical)
        {
            e.Graphics.DrawLine(dark, s.Width / 2, 4, s.Width / 2, s.Height - 5);
            e.Graphics.DrawLine(light, s.Width / 2 + 1, 4, s.Width / 2 + 1, s.Height - 5);
        }
        else
        {
            e.Graphics.DrawLine(dark, 6, s.Height / 2, s.Width - 7, s.Height / 2);
            e.Graphics.DrawLine(light, 6, s.Height / 2 + 1, s.Width - 7, s.Height / 2 + 1);
        }
    }

    static void Edge(Graphics g, Rectangle r, ToolStripItem item, bool isChecked)
    {
        if (!item.Enabled || (!item.Selected && !item.Pressed && !isChecked)) return;
        bool down = item.Pressed || isChecked;
        using (var b = new SolidBrush(Color.FromArgb(down ? 130 : 60, Color.White))) g.FillRectangle(b, r);
        ControlPaint.DrawBorder3D(g, r, down ? Border3DStyle.SunkenOuter : Border3DStyle.RaisedInner);
    }
}

/// <summary>A panel with the skin as its background.</summary>
class MarblePanel : Panel
{
    readonly Func<SkinSet> _skin;
    public MarblePanel(Func<SkinSet> skin)
    {
        _skin = skin;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
    }
    protected override void OnPaintBackground(PaintEventArgs e) => _skin().Paint(e.Graphics, e.ClipRectangle);
}

/// <summary>The NetSurfer logo on a night-blue plate: still when idle, with a glow that comes and goes while a page loads.</summary>
sealed class LogoBox : Control
{
    const int Frames = 32;
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 60 };
    int _frame;

    public LogoBox()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        Cursor = Cursors.Hand;
        _timer.Tick += (_, _) => { _frame = (_frame + 1) % (_retro ? OldFrames : Frames); Invalidate(); };
    }

    /// <summary>Shows the pictures of the old browser instead: the pyramid, and "Downloading..." while a page loads.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Retro { get => _retro; set { _retro = value; _timer.Interval = value ? 100 : 60; _frame = 0; Invalidate(); } }
    bool _retro;
    const int OldFrames = 49;

    public bool Busy
    {
        get => _timer.Enabled;
        set { if (_timer.Enabled != value) { _timer.Enabled = value; _frame = 0; Invalidate(); } }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var all = ClientRectangle;
        if (all.Width == 0 || all.Height == 0) return;
        if (_retro)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using var ia = new ImageAttributes();
            ia.SetWrapMode(WrapMode.TileFlipXY);
            g.DrawImage(Assets.Image(Busy ? "retro_busy.jpg" : "retro_idle.jpg"), all, Busy ? _frame * 90 : 0, 0, 90, 46, GraphicsUnit.Pixel, ia);
            ControlPaint.DrawBorder3D(g, all, Border3DStyle.Sunken);
            return;
        }
        using (var night = new LinearGradientBrush(all, Color.FromArgb(18, 48, 104), Color.FromArgb(3, 9, 27), 45f)) g.FillRectangle(night, all);
        if (Busy)
        {
            using var path = new GraphicsPath();
            path.AddEllipse(Rectangle.Inflate(all, all.Width / 5, all.Height / 5));
            int strength = (int)(105 * (1 - Math.Cos(2 * Math.PI * _frame / Frames)));
            using var glow = new PathGradientBrush(path) { CenterColor = Color.FromArgb(strength, 28, 200, 255), SurroundColors = [Color.Transparent] };
            g.FillPath(glow, path);
        }
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        int size = Math.Min(all.Width, all.Height) * 9 / 10;
        g.DrawImage(Assets.Image("logo.png"), (all.Width - size) / 2, (all.Height - size) / 2, size, size);
    }

    protected override void Dispose(bool disposing) { if (disposing) _timer.Dispose(); base.Dispose(disposing); }
}

/// <summary>The blue wave in the status bar that moves while a page loads.</summary>
sealed class BusyLabel : ToolStripStatusLabel
{
    const int FrameWidth = 189, Frames = 32;
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 150 };
    int _frame;

    public BusyLabel()
    {
        AutoSize = false;
        _timer.Tick += (_, _) => { _frame = (_frame + 2) % Frames; Invalidate(); };
    }

    public bool Busy { get => _timer.Enabled; set { _timer.Enabled = value; if (!value) _frame = 0; Invalidate(); } }

    protected override void OnPaint(PaintEventArgs e)
    {
        var r = new Rectangle(2, 3, Width - 4, Height - 6);
        if (Busy) e.Graphics.DrawImage(Assets.Image("busy.jpg"), r, _frame * FrameWidth, 0, FrameWidth, 16, GraphicsUnit.Pixel);
        else if (r is { Width: > 0, Height: > 0 }) using (var b = new LinearGradientBrush(r, Color.Black, Color.FromArgb(0, 0, 160), 0f) { WrapMode = WrapMode.TileFlipX }) e.Graphics.FillRectangle(b, r);
        ControlPaint.DrawBorder3D(e.Graphics, r, Border3DStyle.SunkenOuter);
    }

    protected override void Dispose(bool disposing) { if (disposing) _timer.Dispose(); base.Dispose(disposing); }
}
