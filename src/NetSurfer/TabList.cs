using System.Drawing.Drawing2D;
using NetSurfer.Core;

namespace NetSurfer;

/// <summary>The tabs as a list at the side, for View, Toolbars, Vertical tabs.</summary>
sealed class TabList : Control
{
    readonly Func<SkinSet> _skin;
    readonly Func<TabGroup, string> _name;
    readonly string _new;
    readonly ToolTip _tip = new();
    readonly System.Windows.Forms.Timer _turn = new() { Interval = 40 };
    /// <summary>What a row shows: a BrowserTab, a TabGroup, or this list itself for "new tab".</summary>
    readonly List<object> _rows = [];
    IReadOnlyList<BrowserTab> _tabs = [];
    BrowserTab? _active;
    object? _hot, _pressed;
    Point _down;
    bool _dragging;
    int _scroll, _angle, _drop = -1;

    public event Action<BrowserTab>? Chosen, CloseClicked;
    public event Action<TabGroup>? GroupClicked;
    public event Action? NewClicked;
    public event Action<TabDrop>? Dropped;
    public event Action<object?, Point>? MenuWanted;

    public TabList(Func<SkinSet> skin, Func<TabGroup, string> name, string newTab)
    {
        (_skin, _name, _new) = (skin, name, newTab);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false); // the page keeps the keyboard
        AccessibleRole = AccessibleRole.PageTabList;
        _turn.Tick += (_, _) => { _angle = (_angle + 14) % 360; if (_tabs.Any(t => t.Busy)) Invalidate(); else _turn.Stop(); };
    }

    internal IReadOnlyList<object> Rows => _rows;
    int U(int n) => LogicalToDeviceUnits(n);
    int RowHeight => U(_skin().Modern ? 34 : 24);
    bool Slim => Width < U(90);
    int Longest => Math.Max(0, _rows.Count * RowHeight + 2 * U(4) - Height);
    internal Rectangle RowBounds(int i) => new(0, U(4) + i * RowHeight - _scroll, Width, RowHeight);
    Rectangle Cross(Rectangle row) => new(row.Right - row.Height + U(2), row.Top + (row.Height - U(20)) / 2, U(20), U(20));

    public void Sync(IReadOnlyList<BrowserTab> tabs, BrowserTab? active)
    {
        bool moved = _active != active || _tabs.Count != tabs.Count;
        _tabs = [.. tabs];
        _active = active;
        _rows.Clear();
        TabGroup? last = null;
        foreach (var t in tabs)
        {
            if (t.Group is { } g && g != last) _rows.Add(g);
            last = t.Group;
            if (last is not { Collapsed: true }) _rows.Add(t);
        }
        if (tabs.Count > 0) _rows.Add(this);
        if (moved && active != null && _rows.IndexOf(active) is >= 0 and var i)
        {
            var r = RowBounds(i);
            if (r.Top < 0) _scroll += r.Top; else if (r.Bottom > Height) _scroll += r.Bottom - Height;
        }
        _scroll = Math.Clamp(_scroll, 0, Longest);
        Changed();
    }

    public void Changed()
    {
        if (_tabs.Any(t => t.Busy) && Visible) _turn.Start();
        Invalidate();
    }

    int IndexAt(Point p)
    {
        for (int i = 0; i < _rows.Count; i++) if (RowBounds(i).Contains(p)) return i;
        return -1;
    }

    object? RowAt(Point p) => IndexAt(p) is >= 0 and var i ? _rows[i] : null;

    // ---- Mouse ----

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        (_pressed, _down, _dragging) = (RowAt(e.Location), e.Location, false);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (e.Button == MouseButtons.Left && _pressed is BrowserTab && (_dragging || Math.Abs(e.Y - _down.Y) > SystemInformation.DragSize.Height * 2))
        {
            _dragging = true;
            int i = IndexAt(e.Location);
            _drop = i < 0 || _rows[i] == this ? _rows.Count - 1 : After(i, e.Y) ? i + 1 : i;
            Invalidate();
            return;
        }
        var row = RowAt(e.Location);
        if (row != _hot)
        {
            _hot = row;
            _tip.SetToolTip(this, row switch { BrowserTab t => t.Title.Replace("&", "&&"), TabGroup g => _name(g), _ => row == null ? "" : _new });
        }
        Invalidate();
    }

    bool After(int row, int y) => y > RowBounds(row).Top + RowHeight / 2;

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        var (pressed, dragged) = (_pressed, _dragging);
        (_pressed, _dragging, _drop) = (null, false, -1);
        Invalidate();
        int i = IndexAt(e.Location);
        var row = i < 0 ? null : _rows[i];
        if (dragged)
        {
            if (pressed is BrowserTab moved && _tabs.Contains(moved) && row != moved) Dropped?.Invoke(TabDrop.At(_tabs, moved, row, i >= 0 && After(i, e.Y)));
            return;
        }
        if (e.Button == MouseButtons.Right) { MenuWanted?.Invoke(row == this ? null : row, e.Location); return; }
        if (row != pressed) return;
        switch (row)
        {
            case BrowserTab t when e.Button == MouseButtons.Middle || (e.Button == MouseButtons.Left && !Slim && Cross(RowBounds(i)).Contains(e.Location)): CloseClicked?.Invoke(t); break;
            case BrowserTab t when e.Button == MouseButtons.Left: Chosen?.Invoke(t); break;
            case TabGroup g when e.Button == MouseButtons.Left: GroupClicked?.Invoke(g); break;
            case TabList when e.Button == MouseButtons.Left: NewClicked?.Invoke(); break;
        }
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hot = null; Invalidate(); }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        _scroll = Math.Clamp(_scroll - e.Delta * RowHeight * 3 / 120, 0, Longest);
        Invalidate();
    }

    protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); _scroll = Math.Clamp(_scroll, 0, Longest); }

    // ---- Painting ----

    protected override void OnPaint(PaintEventArgs e)
    {
        var (g, skin) = (e.Graphics, _skin());
        var bar = skin.Modern ? skin.Back : skin.Face;
        g.Clear(bar);
        for (int i = 0; i < _rows.Count; i++)
            if (RowBounds(i) is var r && r.IntersectsWith(e.ClipRectangle)) PaintRow(g, skin, bar, _rows[i], r);
        if (_drop >= 0)
        {
            int y = Math.Max(U(2), RowBounds(_drop).Top);
            using var p = new Pen(skin.Modern ? SkinSet.ReadableOn(skin.Accent, bar) : skin.Accent, U(2));
            g.DrawLine(p, U(6), y, Width - U(6), y);
        }
        if (Longest > 0)
        {
            int all = Longest + Height, h = Math.Max(U(24), Height * Height / all);
            g.Round(new Rectangle(Width - U(4), (Height - h) * _scroll / Longest, U(3), h), U(1), SkinSet.Mix(bar, skin.BarText, 0.35));
        }
    }

    void PaintRow(Graphics g, SkinSet skin, Color bar, object row, Rectangle r)
    {
        const TextFormatFlags Line = TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        var text = SkinSet.ReadableOn(skin.BarText, bar);
        bool hot = row == _hot;
        int radius = skin.Modern ? U(skin.Theme.Radius) : 0, size = U(16);
        var box = Rectangle.FromLTRB(r.Left + U(4), r.Top + U(1), r.Right - U(5), r.Bottom - U(1));

        if (row is TabGroup group)
        {
            var chip = Rectangle.Inflate(box, 0, -U(3));
            g.Round(chip, Math.Max(radius, U(3)), hot ? SkinSet.Mix(group.Colour, group.TextColour, 0.12) : group.Colour);
            int count = _tabs.Count(t => t.Group == group);
            var label = Slim ? count.ToString() : (group.Collapsed ? "\u25B8  " : "\u25BE  ") + group.Name + (group.Collapsed ? $"  ({count})" : "");
            TextRenderer.DrawText(g, label, Font, Rectangle.Inflate(chip, -U(Slim ? 0 : 8), 0), group.TextColour, Line | (Slim ? TextFormatFlags.HorizontalCenter : 0));
            return;
        }

        var tab = row as BrowserTab;
        if (tab?.Group is { } mine)
        {
            using var b = new SolidBrush(mine.Colour);
            g.FillRectangle(b, r.Left + U(4), r.Top, U(3), r.Height);
            box = Rectangle.FromLTRB(box.Left + U(Slim ? 5 : 10), box.Top, box.Right, box.Bottom);
        }
        bool active = tab != null && tab == _active;
        if (active)
        {
            g.Round(box, radius, skin.Surface);
            text = SkinSet.ReadableOn(skin.Text, skin.Surface);
            if (!skin.Modern) using (var p = new Pen(Color.FromArgb(128, 128, 128))) g.DrawRectangle(p, box.X, box.Y, box.Width - 1, box.Height - 1);
        }
        else if (hot) g.Round(box, radius, SkinSet.Mix(bar, text, 0.12));

        var at = new Rectangle(Slim ? box.Left + (box.Width - size) / 2 : box.Left + U(8), r.Top + (r.Height - size) / 2, size, size);
        if (tab == null) Glyph.Draw(g, Glyph.Add, at, text, U(13));
        else if (tab.Busy)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new Pen(active ? skin.Accent : text, U(2))) g.DrawArc(p, Rectangle.Inflate(at, -U(1), -U(1)), _angle, 260);
            g.SmoothingMode = SmoothingMode.Default;
        }
        else
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            if (tab is { Icon: not null, IconIsWhite: true }) Glyph.Draw(g, Glyph.Globe, at, text, U(15));
            else g.DrawImage(tab.Icon ?? Assets.Image("ns.png"), at);
        }
        if (Slim) return;
        bool cross = tab != null && (hot || active);
        var x = Cross(r);
        TextRenderer.DrawText(g, tab?.Title ?? _new, Font, Rectangle.FromLTRB(at.Right + U(8), r.Top, cross ? x.Left : box.Right - U(4), r.Bottom), text, Line);
        if (!cross) return;
        if (hot && x.Contains(PointToClient(Cursor.Position))) g.Round(x, U(4), SkinSet.Mix(active ? skin.Surface : bar, text, 0.18));
        Glyph.Draw(g, Glyph.Close, x, text, U(9));
    }

    // ---- For screen readers ----

    protected override AccessibleObject CreateAccessibilityInstance() => new ListObject(this);

    sealed class ListObject(TabList list) : ControlAccessibleObject(list)
    {
        public override int GetChildCount() => list._rows.Count;
        public override AccessibleObject? GetChild(int i) => i >= 0 && i < list._rows.Count ? new RowObject(list, list._rows[i]) : null;
        public override AccessibleObject? HitTest(int x, int y) => list.IndexAt(list.PointToClient(new Point(x, y))) is >= 0 and var i ? GetChild(i) : this;
    }

    sealed class RowObject(TabList list, object row) : AccessibleObject
    {
        public override AccessibleObject Parent => list.AccessibilityObject;
        public override string Name => row switch { BrowserTab t => t.Title, TabGroup g => list._name(g), _ => list._new };
        public override AccessibleRole Role => row is BrowserTab ? AccessibleRole.PageTab : AccessibleRole.PushButton;
        public override AccessibleStates State => row is TabGroup g ? g.Collapsed ? AccessibleStates.Collapsed : AccessibleStates.Expanded
            : AccessibleStates.Selectable | (row == list._active ? AccessibleStates.Selected : 0);
        public override Rectangle Bounds => list._rows.IndexOf(row) is >= 0 and var i ? list.RectangleToScreen(list.RowBounds(i)) : Rectangle.Empty;
        public override string DefaultAction => "Press";
        public override void DoDefaultAction()
        {
            if (row is BrowserTab t) list.Chosen?.Invoke(t); else if (row is TabGroup g) list.GroupClicked?.Invoke(g); else list.NewClicked?.Invoke();
        }
    }

    protected override void Dispose(bool disposing) { if (disposing) { _turn.Dispose(); _tip.Dispose(); } base.Dispose(disposing); }
}
