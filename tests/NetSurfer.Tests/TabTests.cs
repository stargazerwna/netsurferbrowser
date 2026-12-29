using System.Reflection;
using System.Windows.Forms;
using NetSurfer.Core;
using static NetSurfer.Tests.UiHost;

namespace NetSurfer.Tests;

/// <summary>Tab groups and the tabs at the side.</summary>
public class TabTests(ModernHost ui) : IClassFixture<ModernHost>
{
    static string Titles(MainForm w) => string.Join(" ", w.Tabs.Select(t => (t.Group == null ? "" : t.Group.Name + ":") + t.Url[(t.Url.LastIndexOf('/') + 1)..]));
    static TabStrip Bar(MainForm w) => w.Controls.OfType<TabStrip>().Single();

    async Task<MainForm> Three()
    {
        ui.App.Settings.Session = new();
        var w = await ui.Open(ui.Site + "one");
        w.OpenTab(ui.Site + "two", true);
        await Loaded(w, "/two");
        w.OpenTab(ui.Site + "edit", true);
        await Loaded(w, "/edit");
        Assert.Equal("one two edit", Titles(w));
        return w;
    }

    static void Mouse(Control c, string what, Point p, MouseButtons b = MouseButtons.Left) =>
        c.GetType().GetMethod("OnMouse" + what, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(c, [new MouseEventArgs(b, 1, p.X, p.Y, 0)]);

    static async Task Drag(Control c, Point from, Point to)
    {
        Mouse(c, "Down", from);
        Mouse(c, "Move", new((from.X + to.X) / 2, (from.Y + to.Y) / 2));
        Mouse(c, "Move", to);
        Mouse(c, "Up", to);
        await Task.Delay(50);
    }

    void Clean()
    {
        ui.App.Settings.Session = new();
        ui.App.Settings.VerticalTabs = false;
        ui.App.Settings.StartWith = StartWith.HomePage;
    }

    [Fact]
    public Task GroupsKeepTogether() => ui.Run(async () =>
    {
        try
        {
            var w = await Three();
            var (one, two, edit) = (w.Tabs[0], w.Tabs[1], w.Tabs[2]);
            var g = w.NewGroup(one, "News");
            w.SetGroup(edit, g);
            Assert.Equal("News:one News:edit two", Titles(w));
            var h = w.NewGroup(two, "Work");
            Assert.NotEqual(g.ColourIndex, h.ColourIndex);
            Assert.Equal(["News", "Work"], w.Groups.Select(x => x.Name));
            Assert.Equal([g, h], Bar(w).Items.OfType<GroupItem>().Select(i => i.Group));
            await ui.Shot(w, "groups");

            // A page that a grouped tab opens goes into its group. One from another program does not.
            w.Activate(one);
            var child = w.OpenTab(ui.Site + "nic", false);
            Assert.Equal("News:one News:nic News:edit Work:two", Titles(w));
            ui.App.OpenFromOutside(ui.Site + "popup", false);
            Assert.Equal("News:one News:nic News:edit popup Work:two", Titles(w));
            w.CloseTab(w.ActiveTab!);
            w.CloseTab(child);

            // Collapsing hides the tabs and leaves the group for the nearest tab outside.
            w.Activate(edit);
            Bar(w).Items.OfType<GroupItem>().First().PerformClick();
            Assert.True(g.Collapsed);
            Assert.Equal(two, w.ActiveTab);
            Assert.Equal([two], Bar(w).TabItems.Where(i => i.Available).Select(i => i.Tab));
            await ui.Shot(w, "groups-collapsed");
            w.HandleKey(Keys.Control | Keys.Tab);
            Assert.Equal(two, w.ActiveTab);
            w.Activate(edit);
            Assert.False(g.Collapsed);

            // Ctrl+T is a tab of its own, behind the group.
            w.HandleKey(Keys.Control | Keys.T);
            Assert.Null(w.ActiveTab!.Group);
            Assert.Equal("News:one News:edit start Work:two", Titles(w));
            w.CloseTab(w.ActiveTab);

            // Leaving, ungrouping and closing.
            w.SetGroup(one, null);
            Assert.Equal("News:edit one Work:two", Titles(w));
            w.Ungroup(g);
            Assert.Equal("edit one Work:two", Titles(w));
            w.CloseGroup(h);
            Assert.Equal("edit one", Titles(w));
            // Closing or collapsing a group with all tabs in it leaves the window open.
            g = w.NewGroup(edit, "");
            w.SetGroup(one, g);
            w.ToggleGroup(g);
            Assert.Equal(3, w.Tabs.Count);
            Assert.Null(w.ActiveTab!.Group);
            w.CloseTab(w.ActiveTab);
            Assert.False(g.Collapsed);
            w.CloseGroup(g);
            Assert.False(w.IsDisposed);
            Assert.Single(w.Tabs);
            Assert.Empty(Bar(w).Items.OfType<GroupItem>());
        }
        finally { Clean(); }
    });

    [Fact]
    public Task GroupsHaveMenus() => ui.Run(async () =>
    {
        try
        {
            foreach (var language in new[] { "en", "el" })
            {
                ui.App.Settings.Language = language;
                ui.App.ApplySettings();
                var L = ui.App.Lang;
                var w = await Three();
                var g = w.NewGroup(w.Tabs[0], "News");
                async Task<ContextMenuStrip> Right(ToolStripItem i)
                {
                    var before = w.Popup;
                    var p = new Point(i.Bounds.Left + 6, i.Bounds.Top + i.Bounds.Height / 2);
                    PostMessage(Bar(w).Handle, 0x205, 0, (p.Y << 16) | p.X);
                    await Until(() => w.Popup is { Visible: true } m && m != before, "a menu");
                    return w.Popup!;
                }
                ToolStripMenuItem In(ToolStripItemCollection c, string key) => c.OfType<ToolStripMenuItem>().Single(x => x.Text == L[key]);
                async Task Pick(ContextMenuStrip m, ToolStripMenuItem i) { i.PerformClick(); m.Close(); await Task.Delay(50); }

                // A tab joins the group and leaves it.
                var menu = await Right(Bar(w).TabItems.Last());
                Assert.DoesNotContain(menu.Items.OfType<ToolStripMenuItem>(), x => x.Text == L["x.grp.leave"]);
                await Pick(menu, In(menu.Items, "x.grp.add").DropDownItems.OfType<ToolStripMenuItem>().Single(x => x.Text == "News"));
                Assert.Equal("News:one News:edit two", Titles(w));
                menu = await Right(Bar(w).TabItems.First());
                await Pick(menu, In(menu.Items, "x.grp.leave"));
                Assert.Equal("News:edit one two", Titles(w));

                // The name of the group: another colour, a new tab, collapse, ungroup.
                GroupItem Name() => Bar(w).Items.OfType<GroupItem>().Single();
                menu = await Right(Name());
                await ui.Shot(w, "group-menu-" + language);
                await Pick(menu, In(In(menu.Items, "x.grp.colour").DropDownItems, "x.grp.green"));
                Assert.Equal(3, g.ColourIndex);
                menu = await Right(Name());
                await Pick(menu, In(menu.Items, "x.grp.newTab"));
                Assert.Equal("News:edit News:start one two", Titles(w));
                menu = await Right(Name());
                await Pick(menu, In(menu.Items, "x.grp.collapse"));
                Assert.True(g.Collapsed);
                menu = await Right(Name());
                await Pick(menu, In(menu.Items, "x.grp.expand"));
                Assert.False(g.Collapsed);
                menu = await Right(Name());
                await Pick(menu, In(menu.Items, "x.grp.ungroup"));
                Assert.Empty(w.Groups);
                Assert.Equal(4, w.Tabs.Count);
                w.Close();
            }
        }
        finally { Clean(); ui.App.Settings.Language = "en"; ui.App.ApplySettings(); }
    });

    [System.Runtime.InteropServices.DllImport("user32")] static extern bool PostMessage(nint h, int m, nint a, nint b);

    [Fact]
    public Task TabsMoveWithTheMouse() => ui.Run(async () =>
    {
        try
        {
            var w = await Three();
            var bar = Bar(w);
            Rectangle Of(int i) => bar.TabItems.Single(x => x.Tab == w.Tabs[i]).Bounds;
            Point Left(Rectangle r) => new(r.Left + 8, r.Top + r.Height / 2);
            Point Right(Rectangle r) => new(r.Left + r.Width / 2 + 8, r.Top + r.Height / 2);
            var active = w.ActiveTab;
            await Drag(bar, Left(Of(2)), Left(Of(0)));
            Assert.Equal("edit one two", Titles(w));
            Assert.Equal(active, w.ActiveTab);
            await Drag(bar, Left(Of(0)), Right(Of(1)));
            Assert.Equal("one edit two", Titles(w));
            var g = w.NewGroup(w.Tabs[0], "G");
            await Drag(bar, Left(Of(2)), Right(Of(0)));
            Assert.Equal("G:one G:two edit", Titles(w));
            // To the front of the name of the group: out of it. Behind it: the first in it.
            var name = bar.Items.OfType<GroupItem>().Single();
            await Drag(bar, Left(Of(1)), new(name.Bounds.Left + 1, 20));
            Assert.Equal("two G:one edit", Titles(w));
            await Drag(bar, Left(Of(2)), new(name.Bounds.Right - 1, 20));
            Assert.Equal("two G:edit G:one", Titles(w));
            // To the free part: to the end, out of the group.
            await Drag(bar, Left(Of(1)), new(Of(2).Right + 60, 20));
            Assert.Equal("two G:one edit", Titles(w));
            // A click without moving still chooses.
            bar.TabItems.First().PerformClick();
            Assert.Equal(w.Tabs[0], w.ActiveTab);
        }
        finally { Clean(); }
    });

    [Fact]
    public Task GroupsComeBack() => ui.Run(async () =>
    {
        try
        {
            var w = await Three();
            var g = w.NewGroup(w.Tabs[0], "Ταξίδια");
            w.SetGroup(w.Tabs[1], g);
            g.ColourIndex = 5;
            w.ToggleGroup(g);
            Assert.Equal("edit", Titles(w).Split(' ')[2]);
            w.Close();
            // As after a restart: from the file.
            var file = Path.Combine(ui.Folder, "settings.json");
            ui.App.Settings.Session = Settings.Load(file).Session;
            lock (ui.Requests) ui.Requests.Clear();

            // With the home page as the start: the group, and the start page next to it.
            w = ui.App.NewWindow(false, ui.Site + "nic");
            await Loaded(w, "/nic");
            Assert.Equal("Ταξίδια:one Ταξίδια:two nic", Titles(w));
            g = w.Groups.Single();
            Assert.Equal((true, 5), (g.Collapsed, g.ColourIndex));
            Assert.Equal(["Page One", "Page Two"], w.Tabs.Take(2).Select(t => t.Title));
            await Task.Delay(300);
            lock (ui.Requests) Assert.DoesNotContain("/one", ui.Requests); // not loaded until it is chosen
            w.Activate(w.Tabs[1]);
            await Loaded(w, "/two");
            Assert.False(g.Collapsed);
            Assert.Equal("Page Two", await Js(w.ActiveTab!.Core!, "document.title"));
            // A second window has no copies, and neither has a private one.
            var second = await ui.Open(ui.Site + "one");
            Assert.Single(second.Tabs);
            var hidden = await ui.Open(ui.Site + "one", true);
            hidden.NewGroup(hidden.Tabs[0], "Secret");
            second.NewGroup(second.Tabs[0], "Second");
            // All windows end together: the groups of both are kept, and nothing of the private one.
            ui.App.ExitAll();
            var s = ui.App.Settings.Session;
            Assert.Equal(["Second", "Ταξίδια"], s.Groups.Select(x => x.Name).Order(StringComparer.Ordinal));

            // With "the tabs of the last time": all of them, in their order.
            ui.App.Settings.Session = new() { Groups = [new() { Name = "A" }], Tabs = [new() { Url = ui.Site + "one" }, new() { Url = ui.Site + "two", Group = 0 }, new() { Url = ui.Site + "edit" }], Active = 1 };
            ui.App.Settings.StartWith = StartWith.LastTabs;
            ui.App.OpenFirstWindow(CommandLine.Parse([]));
            w = ui.App.Windows.Single();
            await Loaded(w, "/two");
            Assert.Equal("one A:two edit", Titles(w));
            Assert.Equal(w.Tabs[1], w.ActiveTab);
        }
        finally { Clean(); }
    });

    [Theory]
    [InlineData("NetSurfer Light")]
    [InlineData("NetSurfer Dark")]
    [InlineData("Grey NS marble")]
    public Task TabsAtTheSide(string theme) => ui.Run(async () =>
    {
        try
        {
            {
                ui.App.UseTheme(theme);
                var w = await Three();
                var g = w.NewGroup(w.Tabs[0], "News");
                w.SetGroup(w.Tabs[1], g);
                w.ToggleBar(nameof(Settings.VerticalTabs));
                var list = w.SideTabs;
                Assert.True(list.Visible);
                Assert.Empty(Bar(w).TabItems);
                Assert.Equal(theme != "Grey NS marble", Bar(w).Visible);
                Assert.Equal([g, w.Tabs[0], w.Tabs[1], w.Tabs[2], list], list.Rows);
                await ui.Shot(w, "vertical-" + theme.Replace(' ', '-'));
                Point At(int row, bool low = false) { var r = list.RowBounds(row); return new(r.Left + 40, low ? r.Bottom - 3 : r.Top + 3); }
                async Task Press(Point p) { Mouse(list, "Down", p); Mouse(list, "Up", p); await Task.Delay(30); }
                await Press(At(1));
                Assert.Equal(w.Tabs[0], w.ActiveTab);
                await Drag(list, At(3), At(1, true));
                Assert.Equal("News:one News:edit News:two", Titles(w));
                await Drag(list, At(1), At(0));
                Assert.Equal("one News:edit News:two", Titles(w));
                await Press(At(1));
                Assert.True(g.Collapsed);
                Assert.Equal([w.Tabs[0], g, list], list.Rows);
                Assert.Equal(3, list.AccessibilityObject.GetChildCount());
                Assert.Equal("News", list.AccessibilityObject.GetChild(1)!.Name);
                await Press(At(2));
                Assert.Equal(4, w.Tabs.Count);
                Assert.Equal("one start News:edit News:two", Titles(w));
                // The menu of a tab, and the cross.
                Mouse(list, "Down", At(0), MouseButtons.Right);
                Mouse(list, "Up", At(0), MouseButtons.Right);
                await Until(() => w.Popup is { Visible: true }, "the menu");
                w.Popup!.Close();
                var first = list.RowBounds(0);
                await Press(new(first.Right - first.Height / 2, first.Top + first.Height / 2));
                Assert.Equal("start News:edit News:two", Titles(w));
                // Very many tabs scroll, and the active one can be seen.
                w.Close();
                ui.App.Settings.Session = new() { Groups = [new() { Name = "Many" }], Tabs = Enumerable.Range(0, 60).Select(i => new Session.Tab { Url = ui.Site + "two", Title = "Tab " + i, Group = i < 5 ? 0 : -1 }).ToList(), Active = 50 };
                w = ui.App.NewWindow(false, ui.Site + "two", true);
                await Loaded(w, "/two");
                list = w.SideTabs;
                Assert.Equal(60, w.Tabs.Count);
                int at = list.Rows.ToList().IndexOf(w.ActiveTab!);
                Assert.InRange(list.RowBounds(at).Top, 0, list.Height - list.RowBounds(at).Height);
                list.Width = 44;
                await ui.Shot(w, "vertical-slim-" + theme.Replace(' ', '-'));
                w.ToggleBar(nameof(Settings.VerticalTabs));
                Assert.False(list.Visible);
                Assert.Equal(w.Tabs, Bar(w).TabItems.Select(i => i.Tab));
                w.Close();
                Clean();
            }
        }
        finally { Clean(); ui.App.UseTheme("NetSurfer Light"); }
    });
}
