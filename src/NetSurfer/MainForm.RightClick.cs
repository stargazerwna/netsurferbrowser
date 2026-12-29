using System.Runtime.InteropServices;
using NetSurfer.Core;

namespace NetSurfer;

/// <summary>Right-click menus of the bars, tabs, links and bookmarks. Pages have the engine's own menu.</summary>
sealed partial class MainForm
{
    /// <summary>The right-click menu that was opened last.</summary>
    internal ContextMenuStrip? Popup { get; private set; }

    readonly HashSet<Control> _barsWithMenu = [];

    void HookRightClicks()
    {
        foreach (var bar in new ToolStrip[] { _menu, _nav, _go, _browse, _links, _full, _tabBar, _status, _ext, _rail })
        {
            _barsWithMenu.Add(bar);
            if (bar is not MenuStrip and not StatusStrip) _barsWithMenu.Add(bar.OverflowButton.DropDown);
        }
        foreach (var c in new Control[] { _navRow, _addressRow, _grid, _addressLabel, _field, _logo, _fullRow, _fullLogo, _info.Head })
            c.MouseUp += (_, e) => { if (e.Button == MouseButtons.Right) ShowPopup(c, e.Location, BarItems()); };
        var filter = new RightClickFilter(this);
        Application.AddMessageFilter(filter);
        Disposed += (_, _) => Application.RemoveMessageFilter(filter);
    }

    /// <summary>A bar raises no event of its own for a click on one of its items, and a disabled item raises none at all, so the message is read first.</summary>
    sealed class RightClickFilter(MainForm form) : IMessageFilter
    {
        public bool PreFilterMessage(ref Message m)
        {
            const int RightButtonUp = 0x205;
            if (m.Msg == RightButtonUp && FromHandle(m.HWnd) is ToolStrip bar && form._barsWithMenu.Contains(bar))
            {
                long at = m.LParam;
                var p = new Point((short)at, (short)(at >> 16));
                form.BeginInvoke(() => BarClicked(bar, p));
            }
            return false;
        }

        void BarClicked(ToolStrip bar, Point p)
        {
            if (!bar.IsDisposed && bar.Visible) form.BarRightClicked(bar, p);
        }
    }

    void BarRightClicked(ToolStrip bar, Point p)
    {
        var item = bar.GetItemAt(p);
        Control on = bar;
        if (bar is ToolStripDropDown overflow)
        {
            // The overflow list closes when another menu opens, so the menu belongs to the window instead.
            p = PointToClient(bar.PointToScreen(p));
            on = this;
            overflow.Close(ToolStripDropDownCloseReason.ItemClicked);
        }
        switch (item)
        {
            case TabItem t: ShowPopup(on, p, TabItems(t.Tab)); break;
            case GroupItem g: ShowPopup(on, p, GroupItems(g.Group)); break;
            case { Tag: Link link }:
                ShowPopup(on, p, AddressItems(link.Url, () => _app.SetLinks(_app.Links.Where(x => !ReferenceEquals(x, link)).ToList())),
                    Sep(), Item(L["f0mnuView13"], EditLinks));
                break;
            case ExtensionButton { Extension: var x }: ShowPopup(on, p, ExtensionItems(x)); break;
            case { Name: var name, Tag: string url } when name == "web:" + url:
                ShowPopup(on, p, [Item(L["x.openNewTab"], () => OpenTab(url, true)), Sep(), Item(L["x.delete"], () => { S.WebPanels.Remove(url); if (_info.Page == name) ShowWebInfo(false); PanelsChanged(); })]);
                break;
            case ToolStripSplitButton { Name: "Back" or "Forward", Enabled: true } b when on == bar: b.ShowDropDown(); break;
            default: ShowPopup(on, p, bar == _links ? [Item(L["f0mnuBmk3"], AddLink, "Ctrl+L"), Sep(), .. BarItems()]
                : bar == _tabBar ? [Item(L["x.newTab"], NewTab, "Ctrl+T"), Reopen(), Sep(), .. BarItems()] : BarItems()); break;
        }
    }

    void ShowPopup(Control on, Point at, ToolStripItem[] items, params ToolStripItem[] more)
    {
        var menu = NewPopup(_app);
        menu.Items.AddRange([.. items, .. more]);
        foreach (var i in menu.Items.OfType<ToolStripMenuItem>()) if (i.Tag is Func<bool> f) i.Checked = f();
        // The clicked item still needs the menu when it closes, so it is disposed a moment later.
        menu.Closed += (_, _) => { if (IsHandleCreated) BeginInvoke(menu.Dispose); };
        Popup = menu;
        menu.Show(on, at);
    }

    ToolStripItem[] ExtensionItems(Extension x)
    {
        var options = Item(L["x.ext.options"], () => OpenPage(x.Page(x.Options)));
        options.Enabled = x.Options.Length > 0;
        return [new ToolStripMenuItem(Short(x.Name, 50)) { Enabled = false }, Sep(), options, Item(L["x.ext.hide"], () => _app.Extensions.ShowButton(x, false)), Sep(), Item(L["x.extensions"], ShowExtensions)];
    }

    internal static ContextMenuStrip NewPopup(NsApp app) => new() { Renderer = app.Skin.Renderer, ShowCheckMargin = false, ShowImageMargin = true };

    ToolStripMenuItem Reopen()
    {
        var i = Item(L["x.reopenTab"], ReopenTab, "Ctrl+Shift+T");
        i.Enabled = _closed.Count > 0;
        return i;
    }

    ToolStripItem[] TabItems(BrowserTab tab)
    {
        // The page may be gone by the time an item is chosen.
        Action On(Action a) => () => { if (_tabs.Contains(tab)) a(); };
        var others = Item(L["x.closeOthers"], On(() => { Activate(tab); foreach (var t in _tabs.Where(t => t != tab).ToList()) CloseTab(t); }));
        others.Enabled = _tabs.Count > 1;
        return
        [
            Item(L["x.newTab"], NewTab, "Ctrl+T"),
            Item(L["mstb7"], On(() => tab.Reload(false)), tab == _active ? "F5" : ""),
            Item(L["x.duplicateTab"], On(() => OpenTab(tab.Url, true))),
            Item(L["x.copyAddress"], On(() => CopyText(AddressResolver.ToDisplay(tab.Url)))),
            Sep(),
            .. GroupMenu(tab),
            Sep(),
            Item(L["f0mnuBmk1"], On(() => { Activate(tab); AddBookmark(); }), tab == _active ? "Ctrl+D" : ""),
            Item(L["f0mnuBmk3"], On(() => { Activate(tab); AddLink(); }), tab == _active ? "Ctrl+L" : ""),
            Sep(),
            Item(L["x.closeTab"], On(() => CloseTab(tab)), tab == _active ? "Ctrl+W" : ""),
            others,
            Reopen(),
            Sep(),
            VerticalItem(),
        ];
    }

    ToolStripItem[] AddressItems(string url, Action? delete)
    {
        List<ToolStripItem> items = [Item(L["x.open"], () => Navigate(url)), Item(L["x.openNewTab"], () => OpenTab(url, true)), Item(L["x.copyAddress"], () => CopyText(url))];
        if (delete != null) items.AddRange([Sep(), Item(L["x.delete"], delete)]);
        return [.. items];
    }

    /// <summary>Right-click on a page in a menu. The menu closes first, because two open menus close each other.</summary>
    void HookPageItem(ToolStripMenuItem item, string url, Action? delete) => item.MouseUp += (_, e) =>
    {
        if (e.Button != MouseButtons.Right) return;
        var at = PointToClient(item.Owner!.PointToScreen(item.Bounds.Location + new Size(e.Location)));
        for (ToolStripItem? i = item; i?.Owner is ToolStripDropDown d; i = d.OwnerItem) d.Close(ToolStripDropDownCloseReason.ItemClicked);
        BeginInvoke(() => ShowPopup(this, at, AddressItems(url, delete)));
    };

    static void CopyText(string text)
    {
        try { if (text.Length > 0) Clipboard.SetText(text); }
        catch (ExternalException) { } // another program is using the clipboard
    }
}
