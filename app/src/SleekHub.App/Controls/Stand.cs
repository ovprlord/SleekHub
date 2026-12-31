using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace SleekHub.App.Controls;

/// <summary>
/// Draws what stands in for a missing picture: a coloured tile with a sign or the initials, or a whole cover with a small landscape.
/// The same name always gets the same picture. The signs of the mod loaders are our own drawings, not their logos.
/// </summary>
public static class Stand
{
    public static bool IsMark(string? s) => Core.Games.Marks.Is(s);

    private static readonly HashSet<string> Loaders = ["fabric", "forge", "neoforge", "quilt", "minecraft"];
    private static readonly Dictionary<string, (uint Light, uint Dark)> Colours = new()
    {
        ["fabric"] = (0xB09A72, 0x5E4C34), ["forge"] = (0x4F6B93, 0x202E47), ["neoforge"] = (0xE58A3C, 0x92401A), ["quilt"] = (0x9A5BD0, 0x46266F), ["minecraft"] = (0x6FA852, 0x2C5231), ["prism"] = (0x4C5BD4, 0x1C2466),
        ["steam"] = (0x2A6A9C, 0x14202E), ["epic"] = (0x4A4D50, 0x17181A), ["gog"] = (0xA24BD8, 0x4B1C78), ["ea"] = (0xF25A5A, 0xA01F2B), ["ubisoft"] = (0x2E7BEB, 0x123A85), ["battlenet"] = (0x1F9BFF, 0x0A4596), ["riot"] = (0xE2404C, 0x86131F),
        ["rockstar"] = (0xE0960F, 0x8A5200), ["itch"] = (0xF26565, 0xA12B3C), ["roblox"] = (0x50565E, 0x1D2024), ["modrinth"] = (0x1FB866, 0x0B5C35), ["curseforge"] = (0xF0703F, 0x97330F),
        ["netflix"] = (0xE01F27, 0x7D0A10), ["crunchyroll"] = (0xF47B28, 0xA84203), ["youtube"] = (0xF03A3A, 0x9E0F0F), ["twitch"] = (0x9C5BFF, 0x4E1FA3), ["spotify"] = (0x25B95B, 0x0E5F2C), ["discord"] = (0x6B76F5, 0x343DA8), ["reddit"] = (0xFA5A22, 0xA12E05),
        ["github"] = (0x4B535D, 0x1B1F24), ["kick"] = (0x35B012, 0x145705), ["hbomax"] = (0x44494F, 0x131518), ["plex"] = (0xDB9A0B, 0x80520A),
    };
    public static bool Known(string? mark) => Name(mark) is { } n && Colours.ContainsKey(n);
    private static readonly Dictionary<string, Geometry> Shapes = [];
    private static Geometry Shape(string data)
    {
        if (!Shapes.TryGetValue(data, out var g)) { g = Geometry.Parse(data); g.Freeze(); Shapes[data] = g; }
        return g;
    }

    /// <summary>"Fabric", "mark:fabric" and "No mod loader" are all names for a loader's sign. Anything else is an icon of the app.</summary>
    private static string? Name(string? mark)
    {
        if (string.IsNullOrEmpty(mark)) return null;
        var m = IsMark(mark) ? mark[Core.Games.Marks.Prefix.Length..] : mark.ToLowerInvariant();
        return m is "no mod loader" or "vanilla" ? "minecraft" : m;
    }

    private static uint Hash(string s)
    {
        var h = 2166136261u;
        foreach (var c in s) h = (h ^ char.ToLowerInvariant(c)) * 16777619;
        return h ^ h >> 15;
    }

    private static Color Rgb(uint c) => Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c);
    private static SolidColorBrush Solid(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    private static SolidColorBrush White(double a) => Solid(Color.FromArgb((byte)(255 * a), 255, 255, 255));
    private static LinearGradientBrush Fade(Color a, Color b, Point from, Point to) { var g = new LinearGradientBrush(a, b, from, to); g.Freeze(); return g; }
    private static Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    private static Color Hsl(double hue, double s, double l)
    {
        byte F(double n) { var k = (n + hue / 30) % 12; return (byte)Math.Round(255 * (l - s * Math.Min(l, 1 - l) * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1)))); }
        return Color.FromRgb(F(0), F(8), F(4));
    }

    /// <summary>Two shades close to the theme's own colour, so a list of them never turns into a rainbow.</summary>
    private static (Color Light, Color Dark) Shades(uint h, Color tone, bool light)
    {
        var accent = new Core.Rgb(tone.R, tone.G, tone.B);
        var hue = (accent.Hue + h % 110 + 305) % 360;
        var soft = Math.Min(1, (Math.Max(tone.R, Math.Max(tone.G, tone.B)) - Math.Min(tone.R, Math.Min(tone.G, tone.B))) / 90.0);
        return (Hsl(hue, 0.42 * soft, light ? 0.46 : 0.38), Hsl((hue + 26) % 360, 0.46 * soft, light ? 0.29 : 0.17));
    }

    /// <summary>The colour its tile has, for a glow around it.</summary>
    public static Color Tint(string title, string? mark, Color tone) => Name(mark) is { } n && Colours.TryGetValue(n, out var own) ? Rgb(own.Light) : Mix(Shades(Hash(title), tone, false).Light, Colors.White, 0.15);

    public static string Initials(string title) =>
        string.Concat(title.Split([' ', ':', '-', '_', '.'], StringSplitOptions.RemoveEmptyEntries).Where(w => char.IsLetterOrDigit(w[0])).Take(2).Select(w => char.ToUpper(w[0], CultureInfo.CurrentCulture)));

    /// <summary>A small tile, about as wide as it is high.</summary>
    public static void Tile(DrawingContext dc, Rect r, string title, string? mark, ImageSource? icon, Color tone, bool light, FontFamily font, double dip)
    {
        var name = Name(mark);
        var (a, b) = name is not null && Colours.TryGetValue(name, out var own) ? (Rgb(own.Light), Rgb(own.Dark)) : Shades(Hash(title), tone, light);
        dc.DrawRectangle(Fade(a, b, new(0.15, 0), new(0.85, 1)), null, r);
        dc.DrawRectangle(Fade(Color.FromArgb(38, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), new(0, 0), new(0, 0.6)), null, r);
        var side = Math.Min(r.Width, r.Height);
        Middle(dc, new Point(r.X + r.Width / 2, r.Y + r.Height / 2), side, title, name, icon, font, dip);
    }

    private static void Middle(DrawingContext dc, Point c, double side, string title, string? name, ImageSource? icon, FontFamily font, double dip)
    {
        if (icon is not null) { var k = side * 0.62; dc.DrawImage(icon, new Rect(c.X - k / 2, c.Y - k / 2, k, k)); return; }
        if (name is not null && Colours.ContainsKey(name)) { Sign(dc, name, c, side * (Loaders.Contains(name) || name == "prism" ? 0.64 : 0.56), Colors.White); return; }
        if (name is not null && Application.Current?.TryFindResource("Icon." + name) is Geometry g)
        {
            var s = side * 0.5 / 24;
            dc.PushTransform(new MatrixTransform(s, 0, 0, s, c.X - 12 * s, c.Y - 12 * s));
            dc.DrawGeometry(null, Pen(White(0.92), Math.Max(1.4, 1.75 * s) / s), g);
            dc.Pop();
            return;
        }
        var letters = Initials(title);
        if (letters.Length == 0) return;
        var t = Write(letters, Math.Max(9, side * (letters.Length == 1 ? 0.46 : 0.37)), White(0.94), font, dip, side * 2);
        dc.DrawText(t, new Point(c.X - t.WidthIncludingTrailingWhitespace / 2, c.Y - t.Height / 2));
    }

    private static Pen Pen(Brush b, double w) => new(b, w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
    private static FormattedText Write(string s, double size, Brush b, FontFamily font, double dip, double max) =>
        new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(font, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), size, b, dip) { MaxTextWidth = Math.Max(1, max) };

    /// <summary>A sign in one colour, without the tile behind it.</summary>
    public static void Plain(DrawingContext dc, string mark, Rect r, Color ink) { if (Name(mark) is { } n && Colours.ContainsKey(n)) Sign(dc, n, new Point(r.X + r.Width / 2, r.Y + r.Height / 2), Math.Min(r.Width, r.Height), ink); }

    private static void Sign(DrawingContext dc, string name, Point c, double size, Color ink)
    {
        var s = size / 24;
        dc.PushTransform(new MatrixTransform(s, 0, 0, s, c.X - 12 * s, c.Y - 12 * s));
        SolidColorBrush Ink(double a) => Solid(Color.FromArgb((byte)(ink.A * a), ink.R, ink.G, ink.B));
        Brush white = Ink(0.96), half = Ink(0.62), low = Ink(0.36);
        switch (name)
        {
            case "minecraft": // a block
                dc.DrawGeometry(white, null, Shape("M12 2L21 7L12 12L3 7Z"));
                dc.DrawGeometry(half, null, Shape("M3 8.2L11.4 12.9V22.4L3 17.7Z"));
                dc.DrawGeometry(low, null, Shape("M21 8.2L12.6 12.9V22.4L21 17.7Z"));
                break;
            case "fabric": // a spool of thread
                dc.DrawRoundedRectangle(white, null, new Rect(4.5, 2.4, 15, 3.8), 1.6, 1.6);
                dc.DrawRoundedRectangle(white, null, new Rect(4.5, 17.8, 15, 3.8), 1.6, 1.6);
                for (var i = 0; i < 3; i++) dc.DrawRoundedRectangle(i == 1 ? white : half, null, new Rect(7, 7.1 + i * 3.4, 10, 3), 1.2, 1.2);
                dc.DrawGeometry(null, Pen(half, 1.3), Shape("M17 15.2C20.2 15.2 18.6 10.6 22.2 11.2"));
                break;
            case "quilt": // four patches with a seam
                for (var i = 0; i < 4; i++) dc.DrawRoundedRectangle(i is 0 or 3 ? white : half, null, new Rect(2.5 + i % 2 * 9.9, 2.5 + i / 2 * 9.9, 9.1, 9.1), 2, 2);
                var seam = new Pen(Solid(Rgb(0x6B3FA0)), 1) { DashStyle = new DashStyle([1.6, 1.4], 0), DashCap = PenLineCap.Round };
                dc.DrawLine(seam, new Point(4.6, 7), new Point(9.6, 7));
                dc.DrawLine(seam, new Point(17, 14.6), new Point(17, 19.6));
                break;
            case "prism": // light goes in, colours come out
                dc.DrawLine(Pen(half, 1.5), new Point(1.2, 14.6), new Point(8.4, 11.8));
                for (var i = 0; i < 3; i++) dc.DrawLine(Pen(i == 1 ? white : half, 1.5), new Point(15.6 + i * 0.5, 11.6 + i * 1.6), new Point(22.8, 10.4 + i * 3.6));
                dc.DrawGeometry(low, Pen(white, 1.7), Shape("M12 4L19 18.6H5Z"));
                break;
            case "forge" or "neoforge": // an anvil; NeoForge's is hot
                if (name == "neoforge") dc.DrawGeometry(white, null, Shape("M12 0.6C13.8 2.6 14.6 3.8 14.6 5.2A2.6 2.6 0 0 1 9.4 5.2C9.4 4.2 10 3.5 10.6 3.1C10.8 3.9 11.2 4.1 11.5 4.1C12 3.4 12.2 2 12 0.6Z"));
                dc.PushTransform(new TranslateTransform(0, name == "neoforge" ? 2.4 : 0));
                dc.DrawGeometry(white, null, Shape("M7.4 6.5H22V9.2C18.4 9.4 16 11 15.4 13.4V14.6L18.4 17.2V19.5H6.6V17.2L9.6 14.6V13.4C9.4 12.6 8.6 12 7.4 11.8Z"));
                dc.DrawGeometry(half, null, Shape("M6.4 7.4V11.4C3.8 10.9 2 9.6 1.4 7.4Z"));
                dc.Pop();
                break;
            default:
                if (Application.Current?.TryFindResource("Logo." + name) is Geometry g) dc.DrawGeometry(white, null, g);
                break;
        }
        dc.Pop();
    }

    /// <summary>A whole cover, higher than wide.</summary>
    public static void Cover(DrawingContext dc, Rect r, string title, string? mark, ImageSource? icon, bool showTitle, Color tone, bool light, FontFamily font, double dip)
    {
        var name = Name(mark);
        var blocks = name is not null && Loaders.Contains(name);
        var h = Hash(title);
        var (a, b) = blocks ? (Rgb(Colours[name!].Light), Rgb(Colours[name!].Dark)) : Shades(h, tone, light);
        var dark = Mix(b, Colors.Black, 0.45);
        dc.DrawRectangle(Fade(b, a, new(0.5, 0), new(0.5, 0.78)), null, r);
        Point At(double x, double y) => new(r.X + x * r.Width, r.Y + y * r.Height);
        var rnd = new Random((int)(h & 0x7fffffff));

        // A sun or moon with a soft ring, always beside the middle.
        var sun = At(rnd.Next(2) == 0 ? 0.76 : 0.24, 0.16 + rnd.NextDouble() * 0.08);
        var size = r.Width * (0.07 + rnd.NextDouble() * 0.04);
        if (blocks) (sun, size) = (new Point(sun.X < r.X + r.Width / 2 ? r.X + r.Width * 0.17 : r.X + r.Width * 0.83, r.Y + r.Width * 0.17), r.Width * 0.05); // clear of the sign
        if (blocks) { dc.DrawRectangle(White(0.12), null, new Rect(sun.X - size * 1.5, sun.Y - size * 1.5, size * 3, size * 3)); dc.DrawRectangle(White(0.55), null, new Rect(sun.X - size, sun.Y - size, size * 2, size * 2)); }
        else { dc.DrawEllipse(White(0.07), null, sun, size * 2.6, size * 2.6); dc.DrawEllipse(White(0.1), null, sun, size * 1.7, size * 1.7); dc.DrawEllipse(White(0.6), null, sun, size, size); }

        var kind = blocks ? 3 : (int)(h >> 8) % 3;
        for (var layer = 0; layer < 3; layer++)
        {
            var top = 0.52 + layer * 0.13;
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(At(0, 1), true, true);
                var phase = rnd.NextDouble() * 6.28;
                if (kind == 0) // hills
                    for (var i = 0; i <= 28; i++) c.LineTo(At(i / 28.0, top + 0.045 * Math.Sin(phase + i * 0.23) + 0.02 * Math.Sin(phase * 2 + i * 0.51)), false, true);
                else if (kind == 1) // mountains
                {
                    double x = -0.1 - rnd.NextDouble() * 0.1, up = 0;
                    c.LineTo(At(0, top + 0.02), false, true);
                    while (x < 1) { x += 0.13 + rnd.NextDouble() * 0.12; up = up > 0 ? -0.02 - rnd.NextDouble() * 0.03 : 0.05 + rnd.NextDouble() * 0.07; c.LineTo(At(Math.Clamp(x, 0, 1), top - up), false, true); }
                }
                else // houses, or steps of blocks
                {
                    var n = kind == 3 ? 10 : 11 + layer * 2;
                    var y = 0.0;
                    for (var i = 0; i < n; i++)
                    {
                        y = kind == 3 ? Math.Clamp(y + rnd.Next(-1, 2) * 0.0333, -0.07, 0.07) : rnd.NextDouble() * 0.13 - 0.06;
                        c.LineTo(At(i / (double)n, top + y), false, true); c.LineTo(At((i + 1) / (double)n, top + y), false, true);
                    }
                }
                c.LineTo(At(1, 1), false, true);
            }
            g.Freeze();
            dc.DrawGeometry(Solid(Mix(Mix(a, b, 0.35 + layer * 0.3), dark, layer * 0.35)), null, g);
        }
        dc.DrawRectangle(Fade(Color.FromArgb(0, dark.R, dark.G, dark.B), Color.FromArgb(235, dark.R, dark.G, dark.B), new(0, 0.5), new(0, 1)), null, r);

        var words = showTitle && r.Width > 90;
        // Initials would only repeat a title that is already written out.
        if (icon is not null || name is not null || !words) Middle(dc, At(0.5, words ? 0.37 : 0.46), r.Width * (words ? 0.5 : 0.62), title, name, icon, font, dip);
        if (!words) return;
        var pad = r.Width * 0.09;
        var t = Write(title, Math.Clamp(r.Width * 0.125, 13.5, 30), White(0.97), font, dip, r.Width - 2 * pad);
        t.MaxLineCount = icon is null && name is null ? 5 : 3;
        t.Trimming = TextTrimming.CharacterEllipsis;
        dc.DrawText(t, new Point(r.X + pad, r.Bottom - pad - t.Height));
    }
}
