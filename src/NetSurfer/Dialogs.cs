using NetSurfer.Core;

namespace NetSurfer;

/// <summary>Common look and layout helpers for the dialogs.</summary>
class NsDialog : Form
{
    bool _built;

    /// <summary>Follows the theme.</summary>
    internal static bool ModernFont { get; set; }
    internal static bool Dark { get; set; }

    /// <summary>Opens a dialog that can change the theme. Windows gives a window its light or dark controls only once, so Apply opens it again.</summary>
    public static void ShowAgain(IWin32Window owner, Func<NsDialog> make)
    {
        for (var result = DialogResult.Retry; result == DialogResult.Retry;)
        {
            using var f = make();
            result = f.ShowDialog(owner);
        }
    }

    protected NsDialog(string title)
    {
        SuspendLayout(); // until the dialog has all its controls, so that they are scaled together with it
        Text = title;
        Font = new Font(ModernFont ? "Segoe UI" : "Tahoma", ModernFont ? 9f : 8.25f);
        if (Dark) (BackColor, ForeColor) = (Color.FromArgb(32, 32, 32), Color.FromArgb(240, 240, 240));
        Icon = Assets.AppIcon;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        Padding = new Padding(10);
    }

    protected override void CreateHandle()
    {
        if (!_built) { _built = true; ResumeLayout(true); }
        base.CreateHandle();
    }

    protected static Button MakeButton(string text, Action? click = null, DialogResult result = DialogResult.None)
    {
        var b = new Button { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowOnly, MinimumSize = new Size(78, 25), DialogResult = result };
        if (click != null) b.Click += (_, _) => click();
        return b;
    }

    protected FlowLayoutPanel Buttons(params Button[] buttons)
    {
        var p = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 8, 0, 0) };
        p.Controls.AddRange(buttons.Reverse().ToArray<Control>());
        return p;
    }

    protected void Error(string text) => MessageBox.Show(this, text, "NetSurfer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
}

/// <summary>Asks for one line of text, optionally with a Browse button (the original "Open Location").</summary>
sealed class Prompt : NsDialog
{
    readonly TextBox _text = new() { Dock = DockStyle.Top };

    Prompt(Lang l, string title, string question, string initial, bool browse) : base(title)
    {
        ClientSize = new Size(440, 122);
        _text.Text = initial;
        _text.AccessibleName = question;
        var ok = MakeButton(browse ? "GoNet!" : l["x.ok"], null, DialogResult.OK);
        var cancel = MakeButton(l["x.cancel"], null, DialogResult.Cancel);
        var row = Buttons(browse ? [MakeButton(l["x.browse"], Browse), ok, cancel] : [ok, cancel]);
        Controls.AddRange([_text, new Label { Text = question, Dock = DockStyle.Top, Height = 36 }, row]);
        AcceptButton = ok;
        CancelButton = cancel;
        Shown += (_, _) => { _text.Focus(); _text.Select(_text.TextLength, 0); };
    }

    void Browse()
    {
        using var d = new OpenFileDialog { Filter = "HTML|*.html;*.htm;*.xhtml;*.mhtml|PDF|*.pdf|*.*|*.*" };
        if (d.ShowDialog(this) == DialogResult.OK) _text.Text = d.FileName;
    }

    public static string? Ask(IWin32Window owner, Lang l, string title, string question, string initial, bool browse)
    {
        using var f = new Prompt(l, title, question, initial, browse);
        return f.ShowDialog(owner) == DialogResult.OK ? f._text.Text.Trim() : null;
    }
}

/// <summary>The -NetSurferProfiles window.</summary>
sealed class ProfileForm : NsDialog
{
    readonly ComboBox _name = new() { Dock = DockStyle.Top };

    ProfileForm(string folder, Lang l) : base(l["x.profiles"])
    {
        ClientSize = new Size(340, 116);
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = true;
        if (Directory.Exists(folder)) _name.Items.AddRange(Directory.GetDirectories(folder).Select(Path.GetFileName).ToArray()!);
        if (!_name.Items.Contains("Default")) _name.Items.Insert(0, "Default");
        _name.Text = "Default";
        var ok = MakeButton(l["x.ok"], () => { if (CommandLine.IsProfileName(_name.Text)) DialogResult = DialogResult.OK; else Error(l["x.profileBad"]); });
        var cancel = MakeButton(l["x.cancel"], null, DialogResult.Cancel);
        Controls.AddRange([_name, new Label { Text = l["x.profileAsk"], Dock = DockStyle.Top, Height = 26 }, Buttons(ok, cancel)]);
        AcceptButton = ok;
        CancelButton = cancel;
    }

    public static string? Choose(string folder)
    {
        var code = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        using var f = new ProfileForm(folder, new Lang(code));
        return f.ShowDialog() == DialogResult.OK ? f._name.Text : null;
    }
}

/// <summary>Chooses and orders the toolbar buttons.</summary>
sealed class ToolbarForm : NsDialog
{
    const string SeparatorText = "────────";
    readonly NsApp _app;
    readonly CheckedListBox _list = new() { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false };
    readonly ComboBox _style = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top };

    bool Modern => _app.Skin.Modern;

    sealed record Entry(string Key, string Text) { public override string ToString() => Text; }

    public ToolbarForm(NsApp app) : base(app.Lang["x.customize"])
    {
        _app = app;
        var l = app.Lang;
        ClientSize = new Size(360, 380);
        Fill(Modern ? app.Settings.ModernButtons : app.Settings.ToolbarButtons);
        _style.Enabled = !Modern;
        _style.Items.AddRange(Enum.GetNames<ButtonStyle>().Select(n => l["x.style." + n]).ToArray());
        _style.SelectedIndex = (int)app.Settings.ButtonStyle;
        _list.AccessibleName = l["x.shown"];
        _style.AccessibleName = l["x.style"];

        var side = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, FlowDirection = FlowDirection.TopDown, Padding = new Padding(8, 0, 0, 0) };
        side.Controls.AddRange([
            MakeButton(l["x.up"], () => MoveBy(-1)), MakeButton(l["x.down"], () => MoveBy(1)),
            MakeButton(l["x.separator"], () => _list.Items.Insert(Math.Max(0, _list.SelectedIndex), new Entry("|", SeparatorText))),
            MakeButton(l["x.reset"], () => Fill(Modern ? Settings.DefaultModernButtons : Settings.DefaultButtons))]);
        var top = new Panel { Dock = DockStyle.Top, Height = 66 };
        top.Controls.AddRange([new Label { Text = l["x.shown"], Dock = DockStyle.Bottom, Height = 18 }, _style, new Label { Text = l["x.style"], Dock = DockStyle.Top, Height = 18 }]);
        var ok = MakeButton(l["x.ok"], Save, DialogResult.OK);
        var cancel = MakeButton(l["x.cancel"], null, DialogResult.Cancel);
        Controls.AddRange([_list, side, top, Buttons(ok, cancel)]);
        AcceptButton = ok;
        CancelButton = cancel;
    }

    void Fill(IEnumerable<string> shown)
    {
        _list.Items.Clear();
        var keys = shown.ToList();
        foreach (var k in keys) _list.Items.Add(Make(k), true);
        foreach (var k in Settings.AllButtons.Where(k => k != "|" && !keys.Contains(k))) _list.Items.Add(Make(k), false);
        Entry Make(string k) => k == "|" ? new(k, SeparatorText) : new(k, MainForm.ButtonText(_app.Lang, k).Caption);
    }

    void MoveBy(int by)
    {
        int i = _list.SelectedIndex, j = i + by;
        if (i < 0 || j < 0 || j >= _list.Items.Count) return;
        var item = _list.Items[i];
        bool on = _list.GetItemChecked(i);
        _list.Items.RemoveAt(i);
        _list.Items.Insert(j, item);
        _list.SetItemChecked(j, on);
        _list.SelectedIndex = j;
    }

    void Save()
    {
        var keys = _list.CheckedItems.Cast<Entry>().Select(e => e.Key).ToList();
        if (keys.All(k => k == "|")) keys = [.. Modern ? Settings.DefaultModernButtons : Settings.DefaultButtons];
        if (Modern) _app.Settings.ModernButtons = keys; else _app.Settings.ToolbarButtons = keys;
        _app.Settings.ButtonStyle = (ButtonStyle)_style.SelectedIndex;
        _app.ApplySettings();
    }
}

/// <summary>NetSurfer Options.</summary>
sealed class OptionsForm : NsDialog
{
    readonly NsApp _app;
    readonly List<Action> _save = [];
    TableLayoutPanel _page = new();

    public OptionsForm(NsApp app, string currentUrl) : base($"{app.Lang["x.options"]} {app.UserName}")
    {
        _app = app;
        var (l, s) = (app.Lang, app.Settings);
        ClientSize = new Size(520, 420);
        var tabs = new TabControl { Dock = DockStyle.Fill };

        NewPage(tabs, l["x.tab.general"]);
        Row(l["x.default"], DefaultBrowser.IsDefault ? new Label { Text = l["x.default.yes"], AutoSize = true, Margin = new Padding(3, 6, 3, 6) } : MakeButton(l["x.default.make"], MakeDefault));
        Choice(l["x.startWith"], Enum.GetNames<StartWith>().Select(n => l["x.start." + n]), (int)s.StartWith, i => s.StartWith = (StartWith)i);
        var home = Line(l["x.homePage"], AddressResolver.ToDisplay(s.HomePage), t =>
        {
            var a = AddressResolver.Resolve(t);
            if (a.Kind == AddressKind.Navigate) s.HomePage = a.Value;
        });
        Row("", MakeButton(l["x.useCurrent"], () => { if (currentUrl.Length > 0) home.Text = AddressResolver.ToDisplay(currentUrl); }),
            MakeButton(l["x.useDefault"], () => home.Text = AddressResolver.ToDisplay(AddressResolver.Start)));
        Choice(l["x.searchEngine"], SearchEngine.All.Select(e => e.Name), Array.IndexOf(SearchEngine.All, app.Search), i => s.SearchEngine = SearchEngine.All[i].Name);
        var days = new NumericUpDown { Maximum = 3650, Value = s.HistoryDays, Width = 70, AccessibleName = l["x.historyDays"] };
        _save.Add(() => s.HistoryDays = (int)days.Value);
        Row(l["x.historyDays"], days);
        Row("", MakeButton(l["x.clearHistory"], ClearHistory), MakeButton(l["x.importHistory"], ImportHistory));
        Row("", MakeButton(l["x.clearData"], ClearData));
        Check(l["x.upd.auto"], s.CheckForUpdates, v => s.CheckForUpdates = v);

        NewPage(tabs, l["x.tab.appearance"]);
        Choice(l["x.language"], Lang.Available.Select(a => a.Name), Array.FindIndex(Lang.Available, a => a.Code == l.Code), i => s.Language = Lang.Available[i].Code);
        var themes = new[] { Theme.Automatic }.Concat(s.OwnThemes.Concat(Theme.BuiltIn).Select(t => t.Name).Distinct()).ToList();
        Choice(l["x.theme"], themes.Select(n => n == Theme.Automatic ? l["x.theme.auto"] : n), themes.IndexOf(s.Theme), i => s.Theme = themes[i]);
        Row("", MakeButton(l["x.themesEdit"], () => { ShowAgain(this, () => new ThemeForm(app)); DialogResult = DialogResult.Retry; }));
        Check(l["x.animateLogo"], s.AnimateLogo, v => s.AnimateLogo = v);
        Check(l["x.animateBusy"], s.AnimateBusy, v => s.AnimateBusy = v);

        NewPage(tabs, l["x.tab.browsing"]);
        Check(l["x.popups"], s.AllowPopups, v => s.AllowPopups = v);
        Check(l["x.sounds"], s.PlaySounds, v => s.PlaySounds = v);
        Check(l["x.pictures"], s.ShowPictures, v => s.ShowPictures = v);
        Check(l["x.scripts"], s.RunScripts, v => s.RunScripts = v);
        Check(l["x.autocomplete"], s.AutoComplete, v => s.AutoComplete = v);
        Line(l["x.userAgent"], s.UserAgent, t => s.UserAgent = t.ReplaceLineEndings("").Trim());

        NewPage(tabs, l["x.tab.protection"]);
        Check(l["x.https"], s.HttpsFirst, v => s.HttpsFirst = v);
        Check(l["x.cookies3"], s.BlockThirdPartyCookies, v => s.BlockThirdPartyCookies = v);
        Check(l["x.tracking"], s.StrictTracking, v => s.StrictTracking = v);
        Check(l["x.clean"], s.CleanLinks, v => s.CleanLinks = v);
        Check(l["x.gpc"], s.PrivacySignal, v => s.PrivacySignal = v);
        Check(l["x.smart"], s.SmartScreen, v => s.SmartScreen = v);
        var about = new LinkLabel { Text = l["x.smart.notice"] + " " + l["x.smart.privacy"], AutoSize = true, MaximumSize = new Size(LogicalToDeviceUnits(430), 0), Margin = new Padding(22, 2, 3, 8), LinkColor = app.Skin.Theme.IsDark ? Color.LightSkyBlue : Color.Blue };
        about.LinkArea = new LinkArea(l["x.smart.notice"].Length + 1, l["x.smart.privacy"].Length);
        about.LinkClicked += (_, _) => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://aka.ms/privacy") { UseShellExecute = true })?.Dispose(); } catch (System.ComponentModel.Win32Exception) { } };
        _page.Controls.Add(about);
        _page.SetColumnSpan(about, 2);

        var ok = MakeButton(l["x.ok"], Save, DialogResult.OK);
        var cancel = MakeButton(l["x.cancel"], null, DialogResult.Cancel);
        Controls.AddRange([tabs, Buttons(ok, cancel, MakeButton(l["x.apply"], Save, DialogResult.Retry))]);
        tabs.SelectedIndex = _lastPage;
        tabs.SelectedIndexChanged += (_, _) => _lastPage = tabs.SelectedIndex;
        AcceptButton = ok;
        CancelButton = cancel;
    }

    static int _lastPage;

    void MakeDefault()
    {
        var l = _app.Lang;
        try
        {
            if (DefaultBrowser.IsRegistered) { DefaultBrowser.OpenSettings(); return; }
            MessageBox.Show(this, l["x.default.install"], "NetSurfer", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (System.ComponentModel.Win32Exception e) { MessageBox.Show(this, e.Message, "NetSurfer", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    void Save()
    {
        foreach (var a in _save) a();
        _app.ApplySettings();
    }

    void NewPage(TabControl tabs, string title)
    {
        var p = new TabPage(title) { UseVisualStyleBackColor = !Dark, Padding = new Padding(8), AutoScroll = true };
        if (Dark) p.BackColor = Color.FromArgb(32, 32, 32);
        _page = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2 };
        _page.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190));
        _page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        p.Controls.Add(_page);
        tabs.TabPages.Add(p);
    }

    void Row(string label, params Control[] controls)
    {
        int row = _page.RowCount++;
        _page.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 3, 6) }, 0, row);
        if (controls.Length == 1 && controls[0] is TextBox or ComboBox) { controls[0].Dock = DockStyle.Fill; _page.Controls.Add(controls[0], 1, row); return; }
        var flow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
        flow.Controls.AddRange(controls);
        _page.Controls.Add(flow, 1, row);
    }

    void Choice(string label, IEnumerable<string> items, int selected, Action<int> save)
    {
        var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = label };
        if (Dark) (c.FlatStyle, c.BackColor, c.ForeColor) = (FlatStyle.Flat, Color.FromArgb(56, 56, 56), ForeColor);
        c.Items.AddRange(items.ToArray<object>());
        c.SelectedIndex = Math.Max(0, selected);
        _save.Add(() => save(c.SelectedIndex));
        Row(label, c);
    }

    TextBox Line(string label, string value, Action<string> save)
    {
        var t = new TextBox { Text = value, AccessibleName = label };
        _save.Add(() => save(t.Text));
        Row(label, t);
        return t;
    }

    void Check(string label, bool value, Action<bool> save)
    {
        var c = new CheckBox { Text = label, Checked = value, AutoSize = true, Margin = new Padding(3, 6, 3, 2) };
        // A long text goes on in a second line. A check box does that only when its size is fixed.
        const int room = 470; // the form is scaled later
        if (c.PreferredSize.Width > LogicalToDeviceUnits(room))
        {
            int height = TextRenderer.MeasureText(label, Font, new Size(LogicalToDeviceUnits(room - 30), 0), TextFormatFlags.WordBreak).Height * 96 / DeviceDpi + 6;
            (c.AutoSize, c.CheckAlign, c.TextAlign, c.MinimumSize) = (false, ContentAlignment.TopLeft, ContentAlignment.TopLeft, new Size(room, height));
        }
        _save.Add(() => save(c.Checked));
        _page.Controls.Add(c, 0, _page.RowCount++);
        _page.SetColumnSpan(c, 2);
    }

    bool Sure(string key) => MessageBox.Show(this, _app.Lang[key], "NetSurfer", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;

    void ClearHistory()
    {
        if (!Sure("x.clearHistoryAsk")) return;
        _app.History.Clear();
        _app.Icons.Clear();
        _app.TouchHistory();
        MessageBox.Show(this, _app.Lang["x.cleared"], "NetSurfer");
    }

    async void ClearData()
    {
        var profile = _app.Windows.SelectMany(w => w.IsPrivate ? [] : w.Tabs).Select(t => t.Core?.Profile).FirstOrDefault(p => p != null);
        if (profile == null || !Sure("x.clearDataAsk")) return;
        await profile.ClearBrowsingDataAsync(Microsoft.Web.WebView2.Core.CoreWebView2BrowsingDataKinds.AllSite
            | Microsoft.Web.WebView2.Core.CoreWebView2BrowsingDataKinds.DiskCache);
        _app.Settings.HttpSites.Clear();
        _app.SaveSettings();
        if (!IsDisposed) MessageBox.Show(this, _app.Lang["x.cleared"], "NetSurfer");
    }

    void ImportHistory()
    {
        using var d = new OpenFileDialog { Filter = _app.Lang["x.historyFilter"] };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            int n = _app.ImportHistory(File.ReadAllBytes(d.FileName));
            MessageBox.Show(this, string.Format(_app.Lang["x.imported"], n), "NetSurfer");
        }
        catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException) { Error(string.Format(_app.Lang["x.badFile"], e.Message)); }
    }
}
