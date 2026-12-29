using System.Globalization;
using System.Text.Json;

namespace NetSurfer.Core;

/// <summary>A colour as red, green and blue, so that this library needs no drawing library.</summary>
public readonly record struct Rgb(byte R, byte G, byte B)
{
    public static readonly Rgb Black = new(0, 0, 0), White = new(255, 255, 255);

    /// <summary>Reads #rgb or #rrggbb.</summary>
    public static Rgb? Parse(string? s)
    {
        s = s?.Trim().TrimStart('#');
        if (s is { Length: 3 }) s = string.Concat(s.Select(c => $"{c}{c}"));
        return s is { Length: 6 } && int.TryParse(s, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int n)
            ? new Rgb((byte)(n >> 16), (byte)(n >> 8), (byte)n) : null;
    }

    public override string ToString() => $"#{R:x2}{G:x2}{B:x2}";

    public Rgb Mix(Rgb other, double amount)
    {
        byte M(byte a, byte b) => (byte)Math.Round(a + (b - a) * amount);
        return new(M(R, other.R), M(G, other.G), M(B, other.B));
    }

    public double Luminance
    {
        get
        {
            static double L(byte v) { double x = v / 255.0; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
            return 0.2126 * L(R) + 0.7152 * L(G) + 0.0722 * L(B);
        }
    }

    /// <summary>Contrast ratio from 1 to 21, as in WCAG. Text needs 4.5.</summary>
    public double Contrast(Rgb other)
    {
        double a = Luminance, b = other.Luminance;
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    /// <summary>This colour, moved towards black or white until it can be read on the given background.</summary>
    public Rgb ReadableOn(Rgb back, double ratio = 4.5)
    {
        var target = White.Contrast(back) > Black.Contrast(back) ? White : Black;
        for (double t = 0; t < 1; t += 0.1) if (Mix(target, t) is var c && c.Contrast(back) >= ratio) return c;
        return target;
    }
}

/// <summary>The look of the whole browser. The classic themes use the bars and the marble of version 3, the others the modern layout.</summary>
public sealed record Theme
{
    public const string Automatic = "Automatic";

    public string Name { get; init; } = "";
    /// <summary>Window and tab bar.</summary>
    public string Back { get; init; } = "#dfe6f2";
    /// <summary>Address row, active tab, panels and menus.</summary>
    public string Surface { get; init; } = "#ffffff";
    public string Text { get; init; } = "#16213a";
    public string Accent { get; init; } = "#1a3fae";
    public int Radius { get; init; } = 9;
    /// <summary>Colours the tab bar with the main colour of the page's icon.</summary>
    public bool AccentFromPage { get; init; }
    /// <summary>File name of the start page picture, in the profile's Themes folder.</summary>
    public string Picture { get; init; } = "";
    /// <summary>Set for the three looks of version 3.</summary>
    public Skin? Classic { get; init; }

    static readonly Theme Light = new() { Name = "NetSurfer Light" };
    static readonly Theme Dark = new() { Name = "NetSurfer Dark", Back = "#10151f", Surface = "#1c2433", Text = "#e6ebf5", Accent = "#6ea0ff" };

    public static readonly Theme[] BuiltIn =
    [
        Light, Dark,
        new() { Name = "Deep Blue", Back = "#00004f", Surface = "#0b1a7a", Text = "#eef2ff", Accent = "#f0a83a" },
        new() { Name = "Aegean", Back = "#0d5c8c", Surface = "#f4fafd", Text = "#10303f", Accent = "#0b6ea8" },
        new() { Name = "Olive", Back = "#d9dec5", Surface = "#fafaf2", Text = "#2b3014", Accent = "#5d6b1f" },
        new() { Name = "Sunset", Back = "#3a1c2c", Surface = "#4c2638", Text = "#ffeee4", Accent = "#ff9b5e" },
        new() { Name = "Graphite", Back = "#202020", Surface = "#2d2d2d", Text = "#f0f0f0", Accent = "#ffb84d", Radius = 4 },
        new() { Name = "Rose", Back = "#f3d9e0", Surface = "#fffafb", Text = "#3f1a26", Accent = "#b3305a", Radius = 14 },
        new() { Name = "Page Colors", Back = "#dfe6f2", AccentFromPage = true },
        new() { Name = "Grey NS marble", Classic = Skin.GreyMarble },
        new() { Name = "Blue-sea NS marble", Classic = Skin.BlueSeaMarble },
        new() { Name = "Classic without marble", Classic = Skin.Plain },
    ];

    public bool IsDark => Classic == null && Color(Surface, Rgb.White).Luminance < 0.2;

    static Rgb Color(string s, Rgb other) => Rgb.Parse(s) ?? other;
    public Rgb BackColor => Color(Back, Rgb.White);
    public Rgb SurfaceColor => Color(Surface, Rgb.White);
    public Rgb TextColor => Color(Text, Rgb.Black);
    public Rgb AccentColor => Color(Accent, new(26, 63, 174));

    public static Theme Find(string name, IEnumerable<Theme> own, bool windowsIsDark) =>
        own.FirstOrDefault(t => t.Name == name) ?? BuiltIn.FirstOrDefault(t => t.Name == name) ?? (windowsIsDark ? Dark : Light);

    /// <summary>Makes any values from a file safe to use.</summary>
    public Theme Fix() => this with
    {
        Name = string.IsNullOrWhiteSpace(Name) ? "Theme" : new string(Name.Where(c => !char.IsControl(c)).Take(60).ToArray()).Trim(),
        Back = BackColor.ToString(), Surface = SurfaceColor.ToString(), Text = TextColor.ToString(), Accent = AccentColor.ToString(),
        Radius = Math.Clamp(Radius, 0, 14),
        Picture = Path.GetFileName(Picture ?? ""),
        Classic = null,
    };

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>A theme file: the colours, without the picture.</summary>
    public string Write() => JsonSerializer.Serialize(this with { Picture = "", Classic = null }, Json);

    public static Theme Read(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json, new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty(nameof(Accent), out _)) throw new FormatException("This is not a NetSurfer theme.");
            return ((doc.Deserialize<Theme>() ?? new()) with { Picture = "" }).Fix();
        }
        catch (JsonException e) { throw new FormatException(e.Message, e); }
    }

    /// <summary>Turns the colours of a Chrome theme into a NetSurfer theme.</summary>
    public static Theme FromChrome(string name, JsonElement theme)
    {
        Rgb? Get(string key)
        {
            if (!theme.TryGetProperty("colors", out var colors) || colors.ValueKind != JsonValueKind.Object || !colors.TryGetProperty(key, out var c)
                || c.ValueKind != JsonValueKind.Array || c.GetArrayLength() < 3) return null;
            var v = c.EnumerateArray().Take(3).Select(x => x.ValueKind == JsonValueKind.Number && x.TryGetDouble(out var d) ? (byte)Math.Clamp(d, 0, 255) : (byte)0).ToArray();
            return new(v[0], v[1], v[2]);
        }
        var back = Get("frame") ?? new(223, 230, 242);
        var surface = Get("toolbar") ?? back.Mix(Rgb.White, 0.6);
        var text = (Get("tab_text") ?? Get("bookmark_text") ?? surface.ReadableOn(surface)).ReadableOn(surface);
        var accent = (Get("ntp_link") ?? Get("button_background") ?? Get("ntp_header") ?? back).ReadableOn(surface, 3);
        return new Theme { Name = name, Back = back.ToString(), Surface = surface.ToString(), Text = text.ToString(), Accent = accent.ToString() }.Fix();
    }

    /// <summary>The colours of the built-in pages.</summary>
    public string Css()
    {
        if (Classic is { } c)
            return $"""
                --bg: #fff{(c == Skin.Plain ? "" : " url(/asset/marble-light.png)")}; --fg: #0000a0; --link: #000099; --hover: #3333ff; --focus: #e09020; --line: #a7d3f6; --bar: #7fb4e6; --barbg: #fff; --dim: #4a4a68;
                --field: #fff; --fieldfg: #000; --fieldline: #3333cc; --btn: #1a3fae; --btnhot: #2f62e8; --btnfg: #fff; --btnline: #000060; --code: #eef5fd; --r: 0; --font: 13px/1.55 Verdana, Arial, sans-serif; --card: transparent;
                """;
        Rgb s = SurfaceColor, t = TextColor.ReadableOn(s), a = AccentColor, page = IsDark ? BackColor : s, link = a.ReadableOn(page);
        return $"""
            color-scheme: {(IsDark ? "dark" : "light")}; --bg: {page}; --fg: {t}; --link: {link}; --hover: {link.Mix(t, 0.4)}; --focus: {a.ReadableOn(page, 3)}; --line: {page.Mix(t, 0.16)}; --bar: {page.Mix(t, 0.35)}; --barbg: {page};
            --dim: {t.Mix(page, 0.25).ReadableOn(page)}; --field: {(IsDark ? s : page.Mix(t, 0.04))}; --fieldfg: {t}; --fieldline: {page.Mix(t, 0.45)}; --btn: {a}; --btnhot: {a.Mix(t, 0.2)}; --btnfg: {Rgb.White.ReadableOn(a)}; --btnline: transparent;
            --code: {page.Mix(t, 0.07)}; --r: {Radius}px; --font: 14px/1.55 "Segoe UI Variable Text", "Segoe UI", Arial, sans-serif; --card: {(IsDark ? s : page.Mix(t, 0.045))};
            """;
    }
}
