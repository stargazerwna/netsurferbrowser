using NetSurfer.Core;

namespace NetSurfer;

/// <summary>A named, coloured group of tabs. The tabs know their group, and the tabs of one group always stand together.</summary>
sealed class TabGroup
{
    public static readonly (string Name, Color Colour)[] Palette =
    [
        ("x.grp.blue", Color.FromArgb(26, 115, 232)), ("x.grp.red", Color.FromArgb(200, 48, 40)), ("x.grp.yellow", Color.FromArgb(242, 180, 0)), ("x.grp.green", Color.FromArgb(24, 128, 56)),
        ("x.grp.pink", Color.FromArgb(208, 24, 132)), ("x.grp.purple", Color.FromArgb(132, 60, 220)), ("x.grp.cyan", Color.FromArgb(0, 123, 131)), ("x.grp.grey", Color.FromArgb(110, 116, 124)),
    ];

    public string Name = "";
    public int ColourIndex;
    public bool Collapsed;
    public Color Colour => Palette[ColourIndex].Colour;
    public Color TextColour => SkinSet.ReadableOn(Color.White, Colour);
}

/// <summary>What both rows of tabs, the one at the top and the one at the side, tell the window.</summary>
/// <param name="Index">The place in the list of tabs before which the tab goes.</param>
readonly record struct TabDrop(BrowserTab Tab, int Index, TabGroup? Group)
{
    /// <summary>A tab was dropped on the first or the second half of another tab or of the name of a group. On anything else it goes to the end.</summary>
    public static TabDrop At(IReadOnlyList<BrowserTab> tabs, BrowserTab moved, object? target, bool after)
    {
        var all = tabs.ToList();
        switch (target)
        {
            case BrowserTab t when all.Contains(t): return new(moved, all.IndexOf(t) + (after ? 1 : 0), t.Group);
            case TabGroup g when all.Exists(t => t.Group == g):
                return after && g.Collapsed ? new(moved, all.FindLastIndex(t => t.Group == g) + 1, null) : new(moved, all.FindIndex(t => t.Group == g), after ? g : null);
            default: return new(moved, all.Count, null);
        }
    }
}

sealed partial class MainForm
{
    readonly TabList _tabList;
    readonly Splitter _tabSplit = new() { Dock = DockStyle.Left, Width = 5, MinExtra = 200, MinSize = 44, Visible = false };

    internal TabList SideTabs => _tabList;
    internal IEnumerable<TabGroup> Groups => _tabs.Select(t => t.Group).OfType<TabGroup>().Distinct();
    List<BrowserTab> TabsOf(TabGroup g) => _tabs.Where(t => t.Group == g).ToList();
    /// <summary>The tabs that can be seen. Those of a collapsed group can't.</summary>
    List<BrowserTab> ShownTabs => _tabs.Where(t => t.Group is not { Collapsed: true }).ToList();

    void HookTabs()
    {
        _tabBar.Chosen += t => { if (_tabs.Contains(t)) Activate(t); };
        _tabList.Chosen += t => { if (_tabs.Contains(t)) Activate(t); };
        _tabBar.CloseClicked += CloseTab;
        _tabList.CloseClicked += CloseTab;
        _tabBar.NewClicked += NewTab;
        _tabList.NewClicked += NewTab;
        _tabBar.GroupClicked += ToggleGroup;
        _tabList.GroupClicked += ToggleGroup;
        _tabBar.Dropped += d => BeginInvoke(() => MoveTab(d));
        _tabList.Dropped += d => BeginInvoke(() => MoveTab(d));
        _tabList.MenuWanted += (what, at) => ShowPopup(_tabList, at, what switch
        {
            BrowserTab t => TabItems(t),
            TabGroup g => GroupItems(g),
            _ => [Item(L["x.newTab"], NewTab, "Ctrl+T"), Reopen(), Sep(), .. BarItems()],
        });
        _tabSplit.SplitterMoved += (_, _) => S.VerticalTabsWidth = _tabList.Width * 96 / DeviceDpi;
    }

    /// <summary>Shows tabs and groups in the row that is in use.</summary>
    void SyncTabs()
    {
        _tabBar.Sync(S.VerticalTabs ? [] : _tabs, _active);
        _tabBar.Vertical = S.VerticalTabs;
        _tabList.Sync(S.VerticalTabs ? _tabs : [], _active);
    }

    internal TabGroup NewGroup(BrowserTab tab, string name)
    {
        var used = Groups.Select(x => x.ColourIndex).ToList();
        var g = new TabGroup { Name = name, ColourIndex = Enumerable.Range(0, TabGroup.Palette.Length).OrderBy(c => used.Count(u => u == c)).First() };
        SetGroup(tab, g);
        return g;
    }

    /// <summary>Puts a tab at the end of a group, or behind its old group when it leaves that.</summary>
    internal void SetGroup(BrowserTab tab, TabGroup? g)
    {
        if (!_tabs.Contains(tab) || tab.Group == g) return;
        int i = _tabs.IndexOf(tab);
        var old = tab.Group;
        _tabs.RemoveAt(i);
        var next = g != null && _tabs.Exists(t => t.Group == g) ? g : old;
        int last = next == null ? -1 : _tabs.FindLastIndex(t => t.Group == next);
        _tabs.Insert(last < 0 ? i : last + 1, tab);
        tab.Group = g;
        if (tab == _active && g != null) g.Collapsed = false;
        SyncTabs();
    }

    internal void MoveTab(TabDrop d)
    {
        int i = _tabs.IndexOf(d.Tab);
        if (i < 0) return;
        _tabs.RemoveAt(i);
        int at = Math.Clamp(d.Index > i ? d.Index - 1 : d.Index, 0, _tabs.Count);
        // Things may have changed since the tab was dropped. Never split a group.
        if (at > 0 && at < _tabs.Count && _tabs[at].Group is { } around && _tabs[at - 1].Group == around && d.Group != around) at = _tabs.FindLastIndex(t => t.Group == around) + 1;
        bool touches = d.Group == null || (at > 0 && _tabs[at - 1].Group == d.Group) || (at < _tabs.Count && _tabs[at].Group == d.Group) || !_tabs.Exists(t => t.Group == d.Group);
        _tabs.Insert(at, d.Tab);
        d.Tab.Group = touches ? d.Group : null;
        if (d.Tab == _active && d.Tab.Group is { } g) g.Collapsed = false;
        SyncTabs();
    }

    internal void ToggleGroup(TabGroup g)
    {
        if (!g.Collapsed && _active?.Group == g)
        {
            // The active tab can't be hidden, so the nearest one outside becomes active.
            int first = _tabs.FindIndex(t => t.Group == g);
            var shown = ShownTabs.Where(t => t.Group != g).ToList();
            var other = shown.FirstOrDefault(t => _tabs.IndexOf(t) > first) ?? shown.LastOrDefault();
            g.Collapsed = true;
            if (other != null) Activate(other); else OpenTab(AddressResolver.Start, true, false);
        }
        else g.Collapsed = !g.Collapsed;
        SyncTabs();
    }

    internal void Ungroup(TabGroup g)
    {
        foreach (var t in TabsOf(g)) t.Group = null;
        SyncTabs();
    }

    internal void CloseGroup(TabGroup g)
    {
        var tabs = TabsOf(g);
        if (tabs.Count == _tabs.Count) OpenTab(AddressResolver.Start, true, false);
        // The active one last, so that the others don't become active one after the other.
        foreach (var t in tabs.OrderBy(t => t == _active)) CloseTab(t);
    }

    string? AskGroupName(string old) => Prompt.Ask(this, L, L["x.grp.title"], L["x.grp.name"], old, false);

    string NameOf(TabGroup g) => g.Name.Length > 0 ? g.Name : L[TabGroup.Palette[g.ColourIndex].Name];

    ToolStripMenuItem VerticalItem() => Item(L["x.vertical"], () => BeginInvoke(() => ToggleBar(nameof(Settings.VerticalTabs))), "", () => S.VerticalTabs);

    Bitmap Dot(Color c)
    {
        int n = LogicalToDeviceUnits(16);
        var b = new Bitmap(n, n);
        using var g = Graphics.FromImage(b);
        g.Round(Rectangle.Inflate(new Rectangle(0, 0, n, n), -n / 8, -n / 8), n / 4, c);
        return b;
    }

    ToolStripItem[] GroupMenu(BrowserTab tab)
    {
        Action On(Action a) => () => { if (_tabs.Contains(tab)) a(); };
        var add = SubMenu(L["x.grp.add"], Item(L["x.grp.new"], On(() => { if (AskGroupName("") is { } name && _tabs.Contains(tab)) NewGroup(tab, name); })));
        var others = Groups.Where(g => g != tab.Group).ToList();
        if (others.Count > 0) add.DropDownItems.Add(Sep());
        foreach (var g in others)
        {
            var i = Item(Short(NameOf(g), 40), On(() => { if (Groups.Contains(g)) SetGroup(tab, g); }));
            i.Image = Dot(g.Colour);
            add.DropDownItems.Add(i);
        }
        return tab.Group == null ? [add] : [add, Item(L["x.grp.leave"], On(() => SetGroup(tab, null)))];
    }

    ToolStripItem[] GroupItems(TabGroup g)
    {
        Action On(Action a) => () => { if (Groups.Contains(g)) a(); };
        var colours = SubMenu(L["x.grp.colour"], [.. TabGroup.Palette.Select((p, n) =>
        {
            var i = Item(L[p.Name], On(() => { g.ColourIndex = n; SyncTabs(); }), "", () => g.ColourIndex == n);
            i.Image = Dot(p.Colour);
            return i;
        })]);
        return
        [
            Item(L[g.Collapsed ? "x.grp.expand" : "x.grp.collapse"], On(() => ToggleGroup(g))),
            Item(L["x.grp.newTab"], On(() =>
            {
                var tab = OpenTab(AddressResolver.Start, true, false);
                SetGroup(tab, g);
                _address.Focus();
            })),
            Sep(),
            Item(L["x.grp.rename"], On(() => { if (AskGroupName(g.Name) is { } name) { g.Name = name; SyncTabs(); } })),
            colours,
            Sep(),
            Item(L["x.grp.ungroup"], On(() => Ungroup(g))),
            Item(L["x.grp.close"], On(() => CloseGroup(g))),
        ];
    }

    // ---- Over a restart ----

    Session MakeSession()
    {
        var groups = Groups.ToList();
        var tabs = _tabs.Where(t => t.Url.Length > 0).ToList();
        return new()
        {
            Groups = groups.Select(g => new Session.Group { Name = g.Name, Colour = g.ColourIndex, Collapsed = g.Collapsed }).ToList(),
            Tabs = tabs.Select(t => new Session.Tab { Url = t.Url, Title = t.Title, Group = t.Group == null ? -1 : groups.IndexOf(t.Group) }).ToList(),
            Active = _active == null ? -1 : tabs.IndexOf(_active),
        };
    }

    /// <summary>Brings back the groups, or all tabs. A page loads when its tab is chosen, so many tabs cost little.</summary>
    /// <param name="first">The tab that the window opened with stands for the active one of the session.</param>
    internal void Restore(Session s, bool all, bool first)
    {
        var start = _tabs[0];
        var groups = s.Groups.Select(g => new TabGroup { Name = g.Name, ColourIndex = g.Colour, Collapsed = g.Collapsed }).ToList();
        var list = new List<BrowserTab>();
        for (int i = 0; i < s.Tabs.Count; i++)
        {
            var saved = s.Tabs[i];
            if (!all && saved.Group < 0) continue;
            var tab = first && i == s.Active ? start : MakeTab();
            tab.Group = saved.Group < 0 ? null : groups[saved.Group];
            if (tab != start) tab.Sleep(saved.Url, saved.Title);
            list.Add(tab);
        }
        if (!list.Contains(start)) list.Add(start);
        if (start.Group is { } g0) g0.Collapsed = false;
        _tabs.Clear();
        _tabs.AddRange(list);
        SyncTabs();
    }
}
