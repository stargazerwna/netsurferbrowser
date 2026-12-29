using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using NetSurfer.Core;
using static NetSurfer.Tests.UiHost;

namespace NetSurfer.Tests;

/// <summary>The classic themes, which look like NetSurfer2000.</summary>
[Trait("Kind", "Window")]
public class RetroTests(UiHost ui) : IClassFixture<UiHost>
{
    [DllImport("user32")] static extern nint SendMessage(nint h, int message, nint w, nint l);
    static int Hit(Form f, int x, int y)
    {
        var p = f.PointToScreen(new Point(x, y));
        return (int)SendMessage(f.Handle, 0x84, 0, (p.Y << 16) | (p.X & 0xffff));
    }

    [Theory]
    [InlineData("en", "Grey NS marble")]
    [InlineData("el", "Blue-sea NS marble")]
    [InlineData("en", "Classic without marble")]
    public Task LooksLikeNetSurfer2000(string lang, string theme) => ui.Run(async () =>
    {
        var s = ui.App.Settings;
        try
        {
            s.Language = lang;
            s.Theme = theme;
            ui.App.ApplySettings();
            var w = await ui.Open("");
            w.Size = w.LogicalToDeviceUnits(new Size(980, 700));
            w.ShowInfo("info");
            await Until(() => w.Info.View.CoreWebView2?.Source.EndsWith("/info") == true, "WebInfo");
            await Task.Delay(600);
            Assert.StartsWith("NetSurfer Browser", w.Caption.Text);
            Assert.True(w.Caption.Visible && w.Caption.Top == w.Padding.Top);
            // Text buttons, and all of them fit.
            foreach (ToolStripItem i in w.NavBar.Items)
            {
                if (lang == "en") Assert.Equal(ToolStripItemPlacement.Main, i.Placement); // Greek words are longer; the rest goes behind the arrow
                if (i is not ToolStripSeparator) Assert.Equal(ToolStripItemDisplayStyle.Text, i.DisplayStyle);
            }
            Assert.True(w.AddressBox.Width > w.ModeBox.Width * 2);
            Assert.True(w.AddressBox.PointToScreen(Point.Empty).X < w.ModeBox.PointToScreen(Point.Empty).X);
            await ui.Shot(w, $"retro-{lang}-{theme}");
            w.Navigate("netsurfer:help");
            await Loaded(w, "/help");
            await Task.Delay(300);
            await ui.Shot(w, $"retro-help-{lang}-{theme}");
        }
        finally { s.Language = "en"; s.Theme = "Grey NS marble"; ui.App.ApplySettings(); }
    });

    [Fact]
    public Task TheFrameMovesAndSizesTheWindow() => ui.Run(async () =>
    {
        var w = await ui.Open(ui.Site + "one");
        w.WindowState = FormWindowState.Normal;
        Assert.Equal((13, 14, 16, 17), (Hit(w, 1, 1), Hit(w, w.ClientSize.Width - 2, 1), Hit(w, 1, w.ClientSize.Height - 2), Hit(w, w.ClientSize.Width - 2, w.ClientSize.Height - 2)));
        Assert.Equal(2, Hit(w, w.Width / 2, w.Caption.Bottom - 5));
        var keys = w.Caption.Controls.OfType<IButtonControl>().ToList();
        keys[1].PerformClick();
        Assert.Equal((FormWindowState.Maximized, 0), (w.WindowState, w.Padding.Left));
        await ui.Shot(w, "retro-maximized");
        keys[1].PerformClick();
        Assert.Equal(FormWindowState.Normal, w.WindowState);
        Assert.True(w.Padding.Left > 0);
        w.ToggleScreen(ScreenMode.FullScreen);
        Assert.False(w.Caption.Visible);
        Assert.Equal(0, w.Padding.Left);
        await ui.Shot(w, "retro-fullscreen");
        w.ToggleScreen(ScreenMode.FullScreen);
        Assert.True(w.Caption.Visible);
        // To the modern look and back.
        ui.App.UseTheme("NetSurfer Light");
        Assert.False(w.Caption.Visible);
        Assert.Equal(0, w.Padding.Left);
        await ui.Shot(w, "retro-to-modern");
        ui.App.UseTheme("Grey NS marble");
        Assert.True(w.Caption.Visible);
        w.ActiveTab!.Core!.Navigate(ui.Site + "one");
        keys[2].PerformClick();
        Assert.True(w.IsDisposed);
    });

    /// <summary>The rows from top to bottom, with the buttons in their row, whichever look the window started with.</summary>
    static void RowsAreInOrder(MainForm w)
    {
        var nav = w.NavBar;
        Assert.True(nav.Visible && nav.Width > w.Width / 2 && nav.Parent!.Visible, $"buttons: {nav.Visible} {nav.Bounds}");
        Control[] rows = [w.Caption, w.MainMenuStrip!, nav.Parent!, w.AddressBox.Parent!.Parent!.Parent!.Parent!, w.Controls.OfType<TabStrip>().Single()];
        Assert.Equal(rows.OrderBy(r => r.Top), rows);
        Assert.Equal(rows.Length, rows.Select(r => r.Top).Distinct().Count());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task FromTheModernLook(bool maximized) => ui.Run(async () =>
    {
        try
        {
            ui.App.UseTheme("NetSurfer Light");
            var w = await ui.Open("");
            w.WindowState = FormWindowState.Normal;
            w.Size = w.LogicalToDeviceUnits(new Size(980, 700));
            w.ShowInfo("info");
            if (maximized) w.WindowState = FormWindowState.Maximized;
            int n = 0;
            foreach (var theme in new[] { "Grey NS marble", "NetSurfer Dark", "Blue-sea NS marble", "NetSurfer Light", "Grey NS marble" })
            {
                ui.App.UseTheme(theme);
                await Task.Delay(400);
                await ui.Shot(w, $"switched-{maximized}-{++n}");
                if (ui.App.Skin.Modern) continue;
                RowsAreInOrder(w);
                // The buttons of the title bar are drawn: grey with a black sign.
                using var b = new Bitmap(w.Caption.Width, w.Caption.Height);
                w.Caption.DrawToBitmap(b, w.Caption.ClientRectangle);
                foreach (Control key in w.Caption.Controls)
                {
                    var inside = Rectangle.Inflate(key.Bounds, -3, -3);
                    var colours = Enumerable.Range(0, inside.Width * inside.Height).Select(i => b.GetPixel(inside.X + i % inside.Width, inside.Y + i / inside.Width)).ToList();
                    Assert.Contains(colours, c => c.ToArgb() == Color.FromArgb(212, 208, 200).ToArgb());
                    Assert.Contains(colours, c => c.GetBrightness() < 0.6);
                }
            }
        }
        finally { ui.App.UseTheme("Grey NS marble"); }
    });
}
