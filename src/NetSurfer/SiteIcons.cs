using System.Collections.Concurrent;
using System.Drawing.Imaging;
using System.Security.Cryptography;
using System.Text;
using NetSurfer.Core;

namespace NetSurfer;

/// <summary>The icons of visited sites, kept for the start page, the links and the side panel. Cleared together with the history.</summary>
sealed class SiteIcons(string folder, Func<bool> mayKeep)
{
    readonly ConcurrentDictionary<string, Bitmap?> _images = new();

    string PathOf(string host) => Path.Combine(folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(host.ToLowerInvariant())))[..32] + ".png");
    static string HostOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : "";

    public void Keep(string url, Bitmap icon)
    {
        if (!mayKeep() || !AddressResolver.IsWeb(url) || AddressResolver.IsInternal(url) || HostOf(url) is not { Length: > 0 } host) return;
        if (_images.TryGetValue(host, out var old) && old != null && old.Width >= icon.Width) return;
        _images[host] = icon;
        try { Directory.CreateDirectory(folder); icon.Save(PathOf(host), ImageFormat.Png); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException) { }
    }

    Bitmap? Find(string host) => _images.GetOrAdd(host, h =>
    {
        try
        {
            if (!File.Exists(PathOf(h))) return null;
            using var s = new MemoryStream(File.ReadAllBytes(PathOf(h)));
            using var b = new Bitmap(s);
            return new Bitmap(b);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    });

    /// <summary>The icon of a site, or a coloured tile with its first letter.</summary>
    public Bitmap For(string url) => ForHost(HostOf(url));

    readonly ConcurrentDictionary<string, Bitmap> _letters = new();
    Bitmap ForHost(string host) => Find(host) ?? _letters.GetOrAdd(host, Letter);

    static Bitmap Letter(string host)
    {
        var name = host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(name));
        Color[] colours = [Color.FromArgb(26, 63, 174), Color.FromArgb(11, 110, 120), Color.FromArgb(176, 88, 0), Color.FromArgb(140, 40, 90), Color.FromArgb(70, 100, 20), Color.FromArgb(95, 60, 160)];
        var b = new Bitmap(64, 64, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(b);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        g.Round(new Rectangle(0, 0, 64, 64), 14, colours[hash[0] % colours.Length]);
        using var f = new Font("Segoe UI Semibold", 36, GraphicsUnit.Pixel);
        using var c = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(name.Length > 0 ? name[..1].ToUpperInvariant() : "?", f, Brushes.White, new RectangleF(0, 2, 64, 62), c);
        return b;
    }

    public byte[] Png(string host)
    {
        using var m = new MemoryStream();
        lock (this) ForHost(host).Save(m, ImageFormat.Png);
        return m.ToArray();
    }

    public void Clear()
    {
        _images.Clear();
        try { if (Directory.Exists(folder)) foreach (var f in Directory.EnumerateFiles(folder, "*.png")) File.Delete(f); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>White on nothing, such as the globe that the engine gives for a site without an icon. It can't be seen on a light bar.</summary>
    public static bool IsWhite(Bitmap icon)
    {
        int step = Math.Max(1, icon.Width / 32);
        for (int y = 0; y < icon.Height; y += step)
            for (int x = 0; x < icon.Width; x += step)
                if (icon.GetPixel(x, y) is { A: > 60 } c && c.GetBrightness() < 0.85) return false;
        return true;
    }

    /// <summary>The strongest colour of an icon, or null when it is grey.</summary>
    public static Color? MainColor(Bitmap icon)
    {
        double r = 0, g = 0, b = 0, all = 0;
        int step = Math.Max(1, icon.Width / 32);
        for (int y = 0; y < icon.Height; y += step)
            for (int x = 0; x < icon.Width; x += step)
            {
                var c = icon.GetPixel(x, y);
                double weight = c.A / 255.0 * Math.Pow(c.GetSaturation(), 2) * (1 - Math.Abs(c.GetBrightness() - 0.5) * 1.6);
                if (weight <= 0.02) continue;
                r += c.R * weight; g += c.G * weight; b += c.B * weight; all += weight;
            }
        return all < 3 ? null : Color.FromArgb((int)(r / all), (int)(g / all), (int)(b / all));
    }
}
