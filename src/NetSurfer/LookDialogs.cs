using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using NetSurfer.Core;

namespace NetSurfer;

/// <summary>Chooses a theme, and makes, changes, imports and exports the user's own.</summary>
sealed class ThemeForm : NsDialog
{
    readonly NsApp _app;
    readonly Lang L;
    readonly ListBox _list = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    readonly PreviewBox _preview = new() { Width = 340, Height = 170, Margin = new Padding(3, 3, 3, 10) };
    readonly TextBox _name = new() { Width = 200, MaxLength = 60 };
    readonly Dictionary<string, Button> _colours = [];
    readonly TrackBar _radius = new() { Minimum = 0, Maximum = 14, Width = 200, TickStyle = TickStyle.None, AutoSize = false, Height = 26 };
    readonly CheckBox _fromPage;
    readonly Button _picture, _noPicture, _delete, _export;
    readonly Label _hint = new() { AutoSize = true, MaximumSize = new Size(340, 0), Margin = new Padding(3, 0, 3, 8) };
    readonly List<Theme> _own;
    bool _filling;

    sealed record Entry(string Name, string Text) { public override string ToString() => Text; }

    public ThemeForm(NsApp app) : base(app.Lang["x.themes"])
    {
        (_app, L) = (app, app.Lang);
        _own = [.. app.Settings.OwnThemes];
        ClientSize = new Size(760, 580);
        _list.AccessibleName = L["x.themes"];
        _name.AccessibleName = L["x.name"];
        _fromPage = new CheckBox { Text = L["x.theme.page"], AutoSize = true };
        _picture = MakeButton(L["x.theme.picture"], ChoosePicture);
        _noPicture = MakeButton(L["x.theme.noPicture"], () => Change(t => t with { Picture = "" }));
        _delete = MakeButton(L["x.delete"], Delete);
        _export = MakeButton(L["x.export"], Export);

        var grid = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Margin = Padding.Empty };
        void Row(string label, params Control[] c)
        {
            var row = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty, WrapContents = false };
            row.Controls.AddRange(c);
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 8, 6) });
            grid.Controls.Add(row);
        }
        Row(L["x.name"], _name);
        foreach (var (key, text) in new[] { ("Back", "x.theme.back"), ("Surface", "x.theme.surface"), ("Text", "x.theme.text"), ("Accent", "x.theme.accent") })
        {
            var b = MakeButton("", () => ChooseColour(key));
            b.FlatStyle = FlatStyle.Flat;
            b.AccessibleName = L[text];
            b.EnabledChanged += (_, _) => b.UseVisualStyleBackColor = false;
            _colours[key] = b;
            Row(L[text], b);
        }
        Row(L["x.theme.radius"], _radius);
        _radius.AccessibleName = L["x.theme.radius"];
        Row("", _fromPage);
        Row(L["x.theme.start"], _picture, _noPicture);

        var right = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(10, 0, 0, 0), AutoScroll = true };
        right.Controls.AddRange([_preview, _hint, grid]);
        var under = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
        under.Controls.AddRange([MakeButton(L["x.theme.copy"], Copy), _delete, MakeButton(L["x.import"], Import), _export]);
        var left = new Panel { Dock = DockStyle.Left, Width = 265 };
        left.Controls.AddRange([_list, under]);
        var ok = MakeButton(L["x.ok"], Save, DialogResult.OK);
        var cancel = MakeButton(L["x.cancel"], null, DialogResult.Cancel);
        Controls.AddRange([right, left, Buttons(ok, cancel, MakeButton(L["x.apply"], Save, DialogResult.Retry))]);
        AcceptButton = ok;
        CancelButton = cancel;

        _list.SelectedIndexChanged += (_, _) => { if (!_filling) ShowTheme(); };
        _radius.ValueChanged += (_, _) => Change(t => t with { Radius = _radius.Value });
        _fromPage.CheckedChanged += (_, _) => Change(t => t with { AccentFromPage = _fromPage.Checked });
        _name.Leave += (_, _) => Rename();
        Fill(app.Settings.Theme);
    }

    void Fill(string choose)
    {
        _filling = true;
        _list.Items.Clear();
        _list.Items.Add(new Entry(Theme.Automatic, L["x.theme.auto"]));
        foreach (var t in _own) _list.Items.Add(new Entry(t.Name, t.Name));
        foreach (var t in Theme.BuiltIn.Where(t => _own.All(o => o.Name != t.Name))) _list.Items.Add(new Entry(t.Name, t.Name));
        _list.SelectedItem = _list.Items.Cast<Entry>().FirstOrDefault(e => e.Name == choose) ?? _list.Items[0];
        _filling = false;
        ShowTheme();
    }

    string Chosen => ((Entry)_list.SelectedItem!).Name;
    int OwnIndex => _own.FindIndex(t => t.Name == Chosen);
    Theme Current => Theme.Find(Chosen, _own, _app.WindowsUsesDark);

    void ShowTheme()
    {
        _filling = true;
        var t = Current;
        bool own = OwnIndex >= 0;
        _preview.Theme = t;
        _name.Text = own ? t.Name : ((Entry)_list.SelectedItem!).Text;
        foreach (var (key, b) in _colours)
        {
            var c = key switch { "Back" => t.BackColor, "Surface" => t.SurfaceColor, "Text" => t.TextColor, _ => t.AccentColor };
            b.BackColor = Color.FromArgb(c.R, c.G, c.B);
            b.Text = c.ToString();
            b.ForeColor = Rgb.White.Contrast(c) > Rgb.Black.Contrast(c) ? Color.White : Color.Black;
        }
        _radius.Value = t.Radius;
        _fromPage.Checked = t.AccentFromPage;
        foreach (Control c in _colours.Values.Concat<Control>([_name, _radius, _fromPage, _picture])) c.Enabled = own;
        _noPicture.Enabled = own && t.Picture.Length > 0;
        _delete.Enabled = own;
        _export.Enabled = t.Classic == null;
        _hint.Text = Chosen == Theme.Automatic ? L["x.theme.autoHint"] : t.Classic != null ? L["x.theme.classicHint"] : own ? L["x.theme.ownHint"] : L["x.theme.copyHint"];
        _filling = false;
    }

    void Change(Func<Theme, Theme> change)
    {
        if (_filling || OwnIndex is not (>= 0 and var i)) return;
        _own[i] = change(_own[i]).Fix();
        ShowTheme();
    }

    string FreeName(string name)
    {
        var all = _own.Concat(Theme.BuiltIn).Select(t => t.Name).Append(Theme.Automatic).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!all.Contains(name)) return name;
        for (int i = 2; ; i++) if (!all.Contains($"{name} {i}")) return $"{name} {i}";
    }

    void Rename()
    {
        if (_filling || OwnIndex is not (>= 0 and var i) || _name.Text.Trim() is not { Length: > 0 } name || name == _own[i].Name) return;
        _own[i] = (_own[i] with { Name = FreeName(name) }).Fix();
        Fill(_own[i].Name);
    }

    internal void Copy()
    {
        var t = Current;
        // The classic looks have no colours of their own to start from.
        t = (t.Classic != null ? new Theme() : t) with { Name = FreeName(L["x.theme.mine"]) };
        _own.Add(t.Fix());
        Fill(t.Name);
    }

    void Delete()
    {
        if (OwnIndex is not (>= 0 and var i)) return;
        _own.RemoveAt(i);
        Fill(Theme.Automatic);
    }

    void ChooseColour(string key)
    {
        using var d = new ColorDialog { Color = _colours[key].BackColor, FullOpen = true };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        var c = new Rgb(d.Color.R, d.Color.G, d.Color.B).ToString();
        Change(t => key switch { "Back" => t with { Back = c }, "Surface" => t with { Surface = c }, "Text" => t with { Text = c }, _ => t with { Accent = c } });
    }

    void ChoosePicture()
    {
        using var d = new OpenFileDialog { Filter = "*.jpg;*.png;*.webp;*.gif|*.jpg;*.jpeg;*.png;*.webp;*.gif" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try { var name = _app.KeepPicture(d.FileName); Change(t => t with { Picture = name }); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error(e.Message); }
    }

    void Import()
    {
        using var d = new OpenFileDialog { Filter = $"{L["x.theme.files"]}|*.nstheme;*.json|*.*|*.*" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var t = Theme.Read(File.ReadAllText(d.FileName));
            t = t with { Name = FreeName(t.Name) };
            _own.Add(t);
            Fill(t.Name);
        }
        catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException) { Error(string.Format(L["x.badFile"], e.Message)); }
    }

    void Export()
    {
        var t = Current;
        using var d = new SaveFileDialog { Filter = $"{L["x.theme.files"]}|*.nstheme", FileName = string.Concat(t.Name.Split(Path.GetInvalidFileNameChars())) + ".nstheme" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try { File.WriteAllText(d.FileName, t.Write()); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error(e.Message); }
    }

    internal void Save()
    {
        Rename();
        _app.Settings.OwnThemes = [.. _own];
        _app.UseTheme(Chosen);
    }

    internal ListBox List => _list;

    /// <summary>A small drawing of the window in the colours of the theme.</summary>
    sealed class PreviewBox : Control
    {
        Theme _theme = new();
        public PreviewBox() => SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        public Theme Theme { set { _theme = value; Invalidate(); } }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            int U(int n) => LogicalToDeviceUnits(n);
            var skin = new SkinSet(_theme);
            var all = ClientRectangle;
            if (!skin.Modern)
            {
                skin.Paint(g, all);
                using var f = new Font("Tahoma", 8.25f);
                using var bold = new Font(f, FontStyle.Bold);
                var title = new Rectangle(U(3), U(3), Width - U(6), U(18));
                using (var b = new LinearGradientBrush(title, Color.FromArgb(10, 36, 106), Color.FromArgb(166, 202, 240), 0f)) g.FillRectangle(b, title);
                TextRenderer.DrawText(g, "NetSurfer", bold, title, Color.White, TextFormatFlags.VerticalCenter);
                Retro.Ridges(g, U(6), U(26), U(50), 2);
                int x = U(18);
                foreach (var word in new[] { "Back", "Forward", "Stop", "Reload", "Home" })
                {
                    TextRenderer.DrawText(g, word, f, new Rectangle(x, U(24), U(60), U(28)), Color.Black, TextFormatFlags.VerticalCenter);
                    x += TextRenderer.MeasureText(word, f).Width + U(3);
                }
                g.DrawImage(Assets.Image("retro_idle.jpg"), new Rectangle(Width - U(64), U(24), U(58), U(29)));
                var page = new Rectangle(U(4), U(57), Width - U(8), Height - U(62));
                g.FillRectangle(Brushes.White, page);
                Retro.Edge(g, page, Border3DStyle.Sunken);
                Retro.Edge(g, all, Border3DStyle.Raised);
                return;
            }
            g.Round(all, U(6), skin.Back, skin.Line);
            var tab = new Rectangle(U(10), U(7), U(120), U(26));
            g.Round(tab, U(Math.Min(_theme.Radius, 12)), skin.Surface);
            g.DrawImage(Assets.Image("ns.png"), new Rectangle(tab.X + U(8), tab.Y + U(6), U(14), U(14)));
            TextRenderer.DrawText(g, "NetSurfer", Font, new Rectangle(tab.X + U(26), tab.Y, tab.Width, tab.Height), skin.Text, TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, "netsurferbrowser.com", Font, new Rectangle(tab.Right + U(10), tab.Y, U(170), tab.Height), skin.BarText, TextFormatFlags.VerticalCenter);
            var row = new Rectangle(1, U(38), Width - 2, U(36));
            using (var b = new SolidBrush(skin.Surface)) g.FillRectangle(b, row);
            Glyph.Draw(g, Glyph.Back, new RectangleF(U(8), row.Y, U(20), row.Height), skin.Text, U(13));
            Glyph.Draw(g, Glyph.Reload, new RectangleF(U(34), row.Y, U(20), row.Height), skin.Text, U(13));
            var field = new Rectangle(U(64), row.Y + U(5), Width - U(76), U(26));
            g.Round(field, U(Math.Min(_theme.Radius + 4, 13)), skin.Field, skin.Accent);
            TextRenderer.DrawText(g, "netsurferbrowser.com", Font, new Rectangle(field.X + U(12), field.Y, field.Width, field.Height), SkinSet.ReadableOn(skin.Text, skin.Field), TextFormatFlags.VerticalCenter);
            using (var b = new SolidBrush(_theme.IsDark ? skin.Back : skin.Surface)) g.FillRectangle(b, U(34), row.Bottom, Width - U(35), Height - row.Bottom - U(6));
            for (int i = 0; i < 4; i++) g.Round(new Rectangle(U(56) + i * U(66), row.Bottom + U(22), U(54), U(44)), U(_theme.Radius), i == 0 ? skin.Accent : skin.Field);
        }
    }
}

/// <summary>The installed extensions: add, turn off, update, remove.</summary>
sealed class ExtensionsForm : NsDialog
{
    readonly NsApp _app;
    readonly MainForm _window;
    readonly Lang L;
    readonly ListBox _list = new() { Dock = DockStyle.Fill, IntegralHeight = false, DrawMode = DrawMode.OwnerDrawFixed };
    readonly TextBox _link = new() { Width = 390 };
    readonly Label _title = new() { AutoSize = true, MaximumSize = new Size(330, 0), UseMnemonic = false }, _text = new() { AutoSize = true, MaximumSize = new Size(330, 0), UseMnemonic = false, Margin = new Padding(3, 6, 3, 8) };
    readonly Label _status = new() { AutoSize = true, MaximumSize = new Size(600, 0), Dock = DockStyle.Bottom, Padding = new Padding(0, 8, 0, 0), UseMnemonic = false };
    readonly CheckBox _on, _button;
    readonly Button _options, _remove, _restore, _reload;
    bool _filling, _working;

    public ExtensionsForm(NsApp app, MainForm window) : base(app.Lang["x.extensions"])
    {
        (_app, _window, L) = (app, window, app.Lang);
        ClientSize = new Size(620, 470);
        _list.ItemHeight = 34;
        _list.AccessibleName = L["x.extensions"];
        _on = new CheckBox { Text = L["x.ext.on"], AutoSize = true };
        _button = new CheckBox { Text = L["x.ext.show"], AutoSize = true };
        _options = MakeButton(L["x.ext.options"], () => { if (Chosen is { } x) { Close(); _window.OpenPage(x.Page(x.Options)); } });
        _remove = MakeButton(L["x.ext.remove"], Remove);
        _reload = MakeButton(L["x.ext.reload"], () => { if (Chosen is { } x) Run(() => _app.Extensions.InstallFolderAsync(x.Source)); });
        _restore = MakeButton(L["x.ext.restore"], () => Run(async () => { await _app.Extensions.RestoreIncludedAsync(); return ""; }));

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, 0, 0, 8) };
        var hint = new Label { Text = L["x.ext.linkHint"], AutoSize = true, MaximumSize = new Size(590, 0), Margin = new Padding(3, 0, 3, 6) };
        _link.AccessibleName = L["x.ext.linkHint"];
        top.Controls.AddRange([hint, _link, MakeButton(L["x.ext.add"], () => Run(() => _app.Extensions.InstallFromStoreAsync(_link.Text.Trim()))),
            MakeButton(L["x.ext.store"], () => { Close(); _window.OpenPage("https://chromewebstore.google.com/category/extensions"); }),
            MakeButton(L["x.ext.file"], FromFile), MakeButton(L["x.ext.folder"], FromFolder), MakeButton(L["x.ext.update"], Update_)]);
        top.SetFlowBreak(hint, true);

        var right = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(10, 0, 0, 0) };
        var actions = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
        actions.Controls.AddRange([_options, _reload, _remove]);
        right.Controls.AddRange([_title, _text, _on, _button, actions]);
        var left = new Panel { Dock = DockStyle.Left, Width = 235 };
        left.Controls.Add(_list);
        var close = MakeButton(L["x.close"], null, DialogResult.Cancel);
        Controls.AddRange([right, left, top, _status, Buttons(_restore, close)]);
        CancelButton = close;
        _title.Font = new Font(Font.FontFamily, 11f, FontStyle.Bold);

        _list.DrawItem += DrawItem;
        _list.SelectedIndexChanged += (_, _) => ShowChosen();
        _on.CheckedChanged += (_, _) => { if (!_filling && Chosen is { } x) Run(async () => { await _app.Extensions.EnableAsync(x, _on.Checked); return ""; }); };
        _button.CheckedChanged += (_, _) => { if (!_filling && Chosen is { } x) _app.Extensions.ShowButton(x, _button.Checked); };
        _app.Extensions.Changed += Fill;
        Disposed += (_, _) => _app.Extensions.Changed -= Fill;
        _status.Text = window.IsPrivate ? L["x.ext.private"] : _app.Extensions.Problem.Length > 0 ? string.Format(L["x.ext.failed"], _app.Extensions.Problem) : "";
        Fill();
    }

    Extension? Chosen => _list.SelectedItem as Extension;

    void Fill()
    {
        if (IsDisposed) return;
        var id = Chosen?.Id;
        _filling = true;
        _list.BeginUpdate();
        _list.Items.Clear();
        _list.Items.AddRange(_app.Extensions.Items.ToArray<object>());
        _list.EndUpdate();
        if (_list.Items.Count > 0) _list.SelectedItem = _app.Extensions.Items.FirstOrDefault(x => x.Id == id) ?? _app.Extensions.Items[0];
        _filling = false;
        ShowChosen();
    }

    void ShowChosen()
    {
        bool was = _filling;
        _filling = true;
        var x = Chosen;
        _title.Text = x?.Name ?? L["x.ext.none"];
        _text.Text = x == null ? "" : $"{x.Version}  \u2022  {(x.From switch { "chrome" => "Chrome Web Store", "edge" => "Edge Add-ons", "file" => L["x.ext.fromFile"], "folder" => x.Source, _ => L["x.ext.included"] })}\n\n{x.Description}";
        foreach (Control c in new Control[] { _on, _button, _options, _remove, _reload }) c.Visible = x != null;
        _reload.Visible = x?.From == "folder";
        _on.Checked = x?.Enabled ?? false;
        _button.Checked = x?.ShowButton ?? false;
        _options.Enabled = x is { Enabled: true, Options.Length: > 0 };
        _restore.Visible = _app.Extensions.CanRestore;
        foreach (Control c in new Control[] { _on, _remove, _reload, _restore, _link }) c.Enabled = !_working;
        _filling = was;
    }

    void DrawItem(object? sender, DrawItemEventArgs e)
    {
        e.DrawBackground();
        if (e.Index < 0 || _list.Items[e.Index] is not Extension x) return;
        int s = LogicalToDeviceUnits(20), gap = LogicalToDeviceUnits(7);
        e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        e.Graphics.DrawImage(x.Icon ?? Assets.Image("star_blue.png"), new Rectangle(e.Bounds.X + gap, e.Bounds.Y + (e.Bounds.Height - s) / 2, s, s));
        var r = Rectangle.FromLTRB(e.Bounds.X + s + 2 * gap, e.Bounds.Y, e.Bounds.Right, e.Bounds.Bottom);
        TextRenderer.DrawText(e.Graphics, x.Enabled ? x.Name : $"{x.Name} ({L["x.ext.off"]})", Font, r, SkinSet.ReadableOn(e.ForeColor, e.BackColor), TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        e.DrawFocusRectangle();
    }

    /// <summary>One thing at a time, with its result under the list.</summary>
    async void Run(Func<Task<string?>> work)
    {
        if (_working) return;
        _working = true;
        ShowChosen();
        _status.Text = L["x.ext.loading"];
        string text;
        try
        {
            var name = await work();
            text = string.IsNullOrEmpty(name) ? "" : name.EndsWith('.') ? name : string.Format(L["x.ext.added"], name);
            if (text.Length > 0) _link.Text = "";
        }
        catch (Exception e) when (e is FormatException or IOException or HttpRequestException or TaskCanceledException or UnauthorizedAccessException or COMException or InvalidOperationException or ArgumentException)
        { text = string.Format(L["x.ext.failed"], e.Message); }
        _working = false;
        if (IsDisposed) return;
        _status.Text = text;
        Fill();
    }

    void FromFile()
    {
        using var d = new OpenFileDialog { Filter = "*.crx;*.zip|*.crx;*.zip" };
        if (d.ShowDialog(this) == DialogResult.OK) Run(() => _app.Extensions.InstallFileAsync(d.FileName));
    }

    void FromFolder()
    {
        using var d = new FolderBrowserDialog();
        if (d.ShowDialog(this) == DialogResult.OK) Run(() => _app.Extensions.InstallFolderAsync(d.SelectedPath));
    }

    void Update_() => Run(async () =>
    {
        var done = await _app.Extensions.UpdateAsync();
        return done.Count == 0 ? L["x.ext.upToDate"] : string.Format(L["x.ext.updated"], string.Join(", ", done));
    });

    void Remove()
    {
        if (Chosen is not { } x || MessageBox.Show(this, string.Format(L["x.ext.removeAsk"], x.Name), "NetSurfer", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        Run(async () => { await _app.Extensions.RemoveAsync(x); return ""; });
    }
}
