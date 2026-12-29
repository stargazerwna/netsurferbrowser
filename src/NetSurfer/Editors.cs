using System.Text;
using NetSurfer.Core;

namespace NetSurfer;

static class CsrDialogs
{
    /// <summary>Lets the user pick a file and reads it, or explains why it can't be read.</summary>
    public static T? Import<T>(Form owner, Lang l, string filterKey, Func<string, T> parse) where T : class
    {
        using var d = new OpenFileDialog { Filter = l[filterKey] };
        if (d.ShowDialog(owner) != DialogResult.OK) return null;
        string? problem = null;
        try
        {
            // The encrypted forms of version 3 had an extra "s" in the extension.
            if (d.FileName.EndsWith(".ndf3s", StringComparison.OrdinalIgnoreCase) || d.FileName.EndsWith(".ndf4s", StringComparison.OrdinalIgnoreCase)) problem = l["x.encrypted"];
            else return parse(CsrFile.Decode(File.ReadAllBytes(d.FileName)));
        }
        catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException) { problem = string.Format(l["x.badFile"], e.Message); }
        MessageBox.Show(owner, problem, "NetSurfer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return null;
    }

    public static void Export(Form owner, Lang l, string filterKey, string name, Func<string, string> write)
    {
        using var d = new SaveFileDialog { Filter = l[filterKey], FileName = name };
        if (d.ShowDialog(owner) != DialogResult.OK) return;
        try { File.WriteAllText(d.FileName, write(d.FileName), new UTF8Encoding(false)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { MessageBox.Show(owner, e.Message, "NetSurfer", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }
}

/// <summary>Bookmark editor: a tree on the left, the fields of the selected entry on the right.</summary>
sealed class BookmarkEditor : NsDialog
{
    readonly NsApp _app;
    readonly TreeView _tree = new() { Dock = DockStyle.Fill, HideSelection = false, AllowDrop = true };
    readonly TextBox _title = new() { Dock = DockStyle.Top }, _url = new() { Dock = DockStyle.Top };
    readonly TextBox _comment = new() { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical };
    TreeNode? _cut;
    bool _filling;

    internal TreeView Tree => _tree;

    public BookmarkEditor(NsApp app) : base(app.Lang["x.bmkEditor"])
    {
        _app = app;
        var l = app.Lang;
        FormBorderStyle = FormBorderStyle.Sizable;
        ClientSize = new Size(640, 440);
        MinimumSize = new Size(520, 360);
        _tree.ImageList = new ImageList { ColorDepth = ColorDepth.Depth32Bit };
        foreach (var i in new[] { "star_small.png", "folder.png", "page.png" }) _tree.ImageList.Images.Add(Assets.Image(i));
        _tree.AccessibleName = l["x.bmkEditor"];
        Load_(app.Bookmarks);

        Label Caption(string key, DockStyle dock = DockStyle.Top) => new() { Text = l[key], Dock = dock, Height = 20, TextAlign = ContentAlignment.BottomLeft };
        _title.AccessibleName = l["x.name"];
        _url.AccessibleName = l["x.address"];
        _comment.AccessibleName = l["x.comment"];
        var fields = new Panel { Dock = DockStyle.Right, Width = 270, Padding = new Padding(10, 0, 0, 0) };
        fields.Controls.AddRange([_comment, Caption("x.comment"), _url, Caption("x.address"), _title, Caption("x.name")]);

        var tools = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
        tools.Controls.AddRange([
            MakeButton(l["x.bookmark"], NewBookmark),
            MakeButton(l["x.newFolder"], NewFolder),
            MakeButton(l["x.separator"], NewSeparator),
            MakeButton(l["x.delete"], Delete),
            MakeButton(l["x.up"], () => Shift(-1)), MakeButton(l["x.down"], () => Shift(1)),
            MakeButton(l["x.left"], MoveOut), MakeButton(l["x.right"], MoveIn),
            MakeButton(l["x.import"], Import), MakeButton(l["x.export"], Export), MakeButton(l["x.goto"], Visit)]);
        var ok = MakeButton(l["x.ok"], () => _app.SetBookmarks(Collect()), DialogResult.OK);
        var cancel = MakeButton(l["x.cancel"], null, DialogResult.Cancel);
        Controls.AddRange([_tree, fields, tools, Buttons(ok, cancel)]);
        CancelButton = cancel;

        _tree.MouseDown += (_, e) => { if (e.Button == MouseButtons.Right && _tree.GetNodeAt(e.Location) is { } n) _tree.SelectedNode = n; };
        _tree.ContextMenuStrip = MainForm.NewPopup(app);
        _tree.ContextMenuStrip.Opening += (_, e) => { FillMenu(_tree.ContextMenuStrip.Items); e.Cancel = false; };
        _tree.AfterSelect += (_, _) => ShowFields();
        _tree.NodeMouseDoubleClick += (_, _) => Visit();
        _tree.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete) { Delete(); e.Handled = true; } };
        _title.TextChanged += (_, _) => Edit(b => b.Title = _title.Text);
        _url.TextChanged += (_, _) => Edit(b => b.Url = _url.Text.Trim());
        _comment.TextChanged += (_, _) => Edit(b => b.Comment = _comment.Text);
        _tree.ItemDrag += (_, e) => _tree.DoDragDrop(e.Item!, DragDropEffects.Move);
        _tree.DragOver += (_, e) => e.Effect = e.Data!.GetDataPresent(typeof(TreeNode)) ? DragDropEffects.Move : DragDropEffects.None;
        _tree.DragDrop += (_, e) => Drop((TreeNode)e.Data!.GetData(typeof(TreeNode))!, _tree.GetNodeAt(_tree.PointToClient(new Point(e.X, e.Y))));
        if (_tree.Nodes.Count > 0) _tree.SelectedNode = _tree.Nodes[0];
        ShowFields();
    }

    /// <summary>Set when the user chose to visit a bookmark.</summary>
    public string? GoTo { get; private set; }

    static Bookmark Of(TreeNode n) => (Bookmark)n.Tag!;

    static TreeNode Node(Bookmark b)
    {
        var n = new TreeNode { Tag = b };
        Refresh(n);
        return n;
    }

    static void Refresh(TreeNode n)
    {
        var b = Of(n);
        n.Text = b.IsSeparator ? $"──── {b.Title}" : b.Title.Length > 0 ? b.Title : b.Url;
        n.ImageIndex = n.SelectedImageIndex = b.IsFolder ? 1 : b.IsSeparator ? 2 : 0;
    }

    /// <summary>The right-click menu of version 3.</summary>
    void FillMenu(ToolStripItemCollection menu)
    {
        var l = _app.Lang;
        var at = _tree.SelectedNode;
        void Add_(string key, Action click, bool on = true) => menu.Add(new ToolStripMenuItem(l[key].Trim(), null, (_, _) => click()) { Enabled = on });
        menu.Clear();
        if (at != null && Of(at).IsFolder) Add_(at.IsExpanded ? "f2mnuItem4" : "f2mnuItem3", at.Toggle, at.Nodes.Count > 0);
        else Add_("f2mnuItem2", Visit, at != null && !Of(at).IsSeparator);
        menu.Add(new ToolStripSeparator());
        Add_("f2mnuEdit3", () => { _cut = Copy(at!); Delete(); }, at != null);
        Add_("f2mnuEdit4", () => _cut = Copy(at!), at != null);
        Add_("f2mnuEdit5", () => Insert(Copy(_cut!)), _cut != null);
        Add_("f2mnuEdit6", Delete, at != null);
        menu.Add(new ToolStripSeparator());
        Add_("f2mnuItem5", NewBookmark);
        Add_("f2mnuItem6", NewFolder);
        Add_("f2mnuItem7", NewSeparator);
        menu.Add(new ToolStripSeparator());
        Add_("x.up", () => Shift(-1), at?.PrevNode != null);
        Add_("x.down", () => Shift(1), at?.NextNode != null);
    }

    static TreeNode Copy(TreeNode n)
    {
        var c = Node(Of(n).Clone());
        foreach (TreeNode child in n.Nodes) c.Nodes.Add(Copy(child));
        return c;
    }

    void NewBookmark() => Add(new Bookmark { Title = _app.Lang["x.bookmark"], Url = "https://" });
    void NewFolder() => Add(new Bookmark { Title = _app.Lang["x.newFolder"], Url = Bookmark.FolderUrl });
    void NewSeparator() => Add(new Bookmark { Url = Bookmark.SeparatorUrl });

    void Load_(IEnumerable<Bookmark> items)
    {
        var parents = new TreeNodeCollection[CsrFile.MaxLevel + 2];
        parents[1] = _tree.Nodes;
        foreach (var item in items)
        {
            var b = item.Clone();
            var n = Node(b);
            parents[b.Level].Add(n);
            if (b.IsFolder) parents[b.Level + 1] = n.Nodes;
        }
        _tree.ExpandAll();
    }

    internal List<Bookmark> Collect()
    {
        var list = new List<Bookmark>();
        void Walk(TreeNodeCollection nodes, int level)
        {
            foreach (TreeNode n in nodes)
            {
                var b = Of(n);
                b.Level = Math.Min(level, CsrFile.MaxLevel);
                if (!b.IsFolder && !b.IsSeparator && !AddressResolver.IsSafeToStore(b.Url))
                {
                    var a = AddressResolver.Resolve(b.Url);
                    if (a.Kind != AddressKind.Navigate || b.Url.Length == 0 || !AddressResolver.IsSafeToStore(a.Value)) continue;
                    b.Url = a.Value;
                }
                list.Add(b);
                if (b.IsFolder) Walk(n.Nodes, level + 1);
            }
        }
        Walk(_tree.Nodes, 1);
        return list;
    }

    void ShowFields()
    {
        _filling = true;
        var b = _tree.SelectedNode is { } n ? Of(n) : null;
        _title.Enabled = b != null;
        _url.Enabled = b is { IsFolder: false, IsSeparator: false };
        _comment.Enabled = b is { IsSeparator: false };
        _title.Text = b?.Title ?? "";
        _url.Text = _url.Enabled ? b!.Url : "";
        _comment.Text = b?.Comment ?? "";
        _filling = false;
    }

    void Edit(Action<Bookmark> change)
    {
        if (_filling || _tree.SelectedNode is not { } n) return;
        var b = Of(n);
        var kind = (b.IsFolder, b.IsSeparator);
        var old = b.Url;
        change(b);
        // Typing "<folder>" as an address must not turn a bookmark into a folder.
        if (kind != (b.IsFolder, b.IsSeparator)) b.Url = old;
        Refresh(n);
    }

    static TreeNodeCollection Siblings(TreeNode n) => n.Parent?.Nodes ?? n.TreeView!.Nodes;
    static int Depth(TreeNode n) => 1 + (n.Nodes.Count == 0 ? 0 : n.Nodes.Cast<TreeNode>().Max(Depth));

    void Add(Bookmark b)
    {
        Insert(Node(b));
        if (!b.IsSeparator) { _title.Focus(); _title.SelectAll(); }
    }

    void Insert(TreeNode n)
    {
        if (_tree.SelectedNode is not { } at || at.Level + Depth(n) > CsrFile.MaxLevel) _tree.Nodes.Add(n);
        else if (Of(at).IsFolder && at.Level + 1 + Depth(n) <= CsrFile.MaxLevel) { at.Nodes.Add(n); at.Expand(); }
        else Siblings(at).Insert(at.Index + 1, n);
        _tree.SelectedNode = n;
    }

    void Delete()
    {
        _tree.SelectedNode?.Remove();
        ShowFields();
    }

    void Place(TreeNode n, TreeNodeCollection into, int index)
    {
        n.Remove();
        into.Insert(Math.Min(index, into.Count), n);
        _tree.SelectedNode = n;
    }

    void Shift(int by)
    {
        if (_tree.SelectedNode is not { } n) return;
        var s = Siblings(n);
        int to = n.Index + by;
        if (to >= 0 && to < s.Count) Place(n, s, to);
    }

    void MoveOut()
    {
        if (_tree.SelectedNode is { Parent: { } p } n) Place(n, Siblings(p), p.Index + 1);
    }

    void MoveIn()
    {
        if (_tree.SelectedNode is not { PrevNode: { } prev } n || !Of(prev).IsFolder || prev.Level + 1 + Depth(n) > CsrFile.MaxLevel) return;
        Place(n, prev.Nodes, prev.Nodes.Count);
    }

    void Drop(TreeNode n, TreeNode? on)
    {
        for (var p = on; p != null; p = p.Parent) if (p == n) return;
        if (on == null) Place(n, _tree.Nodes, _tree.Nodes.Count);
        else if (Of(on).IsFolder && on.Level + 1 + Depth(n) <= CsrFile.MaxLevel) Place(n, on.Nodes, on.Nodes.Count);
        else if (on.Level + Depth(n) <= CsrFile.MaxLevel) Place(n, Siblings(on), on.Index + 1);
    }

    void Visit()
    {
        if (_tree.SelectedNode is not { } n || Of(n) is not { IsFolder: false, IsSeparator: false } b) return;
        GoTo = b.Url;
        _app.SetBookmarks(Collect());
        DialogResult = DialogResult.OK;
    }

    void Import()
    {
        var items = CsrDialogs.Import(this, _app.Lang, "x.importFilter", t =>
            t.Contains("<a ", StringComparison.OrdinalIgnoreCase) && !t.StartsWith("CyberStar", StringComparison.Ordinal) ? BookmarkHtml.Parse(t) : CsrFile.ParseBookmarks(t));
        if (items == null) return;
        Load_(items);
        MessageBox.Show(this, string.Format(_app.Lang["x.imported"], items.Count), "NetSurfer");
    }

    void Export() => CsrDialogs.Export(this, _app.Lang, "x.exportFilter", "nsbmk_NetSurfer", file =>
        file.EndsWith(".csr", StringComparison.OrdinalIgnoreCase)
            ? CsrFile.WriteBookmarks(Collect(), _app.UserName)
            : BookmarkHtml.Write(Collect(), $"{_app.Lang["x.bookmarksFor"]} {_app.UserName}"));
}

/// <summary>Editor for the links bar.</summary>
sealed class LinkEditor : NsDialog
{
    readonly NsApp _app;
    readonly DataGridView _grid = new()
    {
        Dock = DockStyle.Fill, BackgroundColor = SystemColors.Window, RowHeadersWidth = 28, SelectionMode = DataGridViewSelectionMode.RowHeaderSelect,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, AllowUserToResizeRows = false, MultiSelect = false,
    };

    public LinkEditor(NsApp app) : base(app.Lang["x.lnkEditor"])
    {
        _app = app;
        var l = app.Lang;
        FormBorderStyle = FormBorderStyle.Sizable;
        ClientSize = new Size(620, 340);
        MinimumSize = new Size(460, 260);
        foreach (var key in new[] { "x.name", "x.address", "x.tip" }) _grid.Columns.Add(key, l[key].TrimEnd(':'));
        foreach (DataGridViewColumn c in _grid.Columns) c.SortMode = DataGridViewColumnSortMode.NotSortable;
        _grid.Columns[1].FillWeight = 170;
        _grid.AccessibleName = l["x.lnkEditor"];
        Fill(app.Links);

        var tools = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
        tools.Controls.AddRange([
            MakeButton(l["x.delete"], Delete),
            MakeButton(l["x.up"], () => MoveBy(-1)), MakeButton(l["x.down"], () => MoveBy(1)),
            MakeButton(l["x.import"], () => { if (CsrDialogs.Import(this, l, "x.importLinksFilter", CsrFile.ParseLinks) is { } links) Fill(links); }),
            MakeButton(l["x.export"], () => CsrDialogs.Export(this, l, "x.exportLinksFilter", "nslnk_NetSurfer", _ => CsrFile.WriteLinks(Collect(), app.UserName)))]);
        var ok = MakeButton(l["x.ok"], () => { _grid.EndEdit(); app.SetLinks(Collect()); }, DialogResult.OK);
        var cancel = MakeButton(l["x.cancel"], null, DialogResult.Cancel);
        Controls.AddRange([_grid, tools, Buttons(ok, cancel)]);
        CancelButton = cancel;

        _grid.CellMouseDown += (_, e) => { if (e is { Button: MouseButtons.Right, RowIndex: >= 0 }) _grid.CurrentCell = _grid[Math.Max(0, e.ColumnIndex), e.RowIndex]; };
        var menu = _grid.ContextMenuStrip = MainForm.NewPopup(app);
        menu.Items.Add(l["x.delete"], null, (_, _) => Delete());
        menu.Items.Add(l["x.up"], null, (_, _) => MoveBy(-1));
        menu.Items.Add(l["x.down"], null, (_, _) => MoveBy(1));
    }

    internal DataGridView Grid => _grid;

    void Delete() { if (_grid.CurrentRow is { IsNewRow: false } r) _grid.Rows.Remove(r); }

    void Fill(IEnumerable<Link> links)
    {
        foreach (var x in links) _grid.Rows.Add(x.Name, x.Url, x.Tip);
    }

    void MoveBy(int by)
    {
        if (_grid.CurrentRow is not { IsNewRow: false } r) return;
        int to = r.Index + by, column = _grid.CurrentCell!.ColumnIndex;
        if (to < 0 || to >= _grid.Rows.Count - 1) return;
        _grid.Rows.Remove(r);
        _grid.Rows.Insert(to, r);
        _grid.CurrentCell = r.Cells[column];
    }

    internal List<Link> Collect()
    {
        var list = new List<Link>();
        foreach (DataGridViewRow r in _grid.Rows)
        {
            if (r.IsNewRow) continue;
            string Cell(int i) => (r.Cells[i].Value as string ?? "").Trim();
            var url = Cell(1);
            if (!AddressResolver.IsSafeToStore(url))
            {
                var a = AddressResolver.Resolve(url);
                if (url.Length == 0 || a.Kind != AddressKind.Navigate || !AddressResolver.IsSafeToStore(a.Value)) continue;
                url = a.Value;
            }
            list.Add(new Link(Cell(0).Length > 0 ? Cell(0) : url, url, Cell(2)));
        }
        return list;
    }
}
