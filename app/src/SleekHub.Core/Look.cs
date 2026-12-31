namespace SleekHub.Core;

/// <summary>How the user wants SleekHub to look. Everything here is optional; the plain look is the default.</summary>
public sealed class Look
{
    /// <summary>Such as "#3DDC84". Empty is SleekHub's own green.</summary>
    public string Accent { get; set; } = "";
    /// <summary>Colours the dark or light background a little. Empty is neutral.</summary>
    public string Tint { get; set; } = "";
    /// <summary>0 to 100: how much of the tint shows.</summary>
    public int TintStrength { get; set; } = 50;
    /// <summary>Buttons and backgrounds take the strongest colour of the game played last. The two colours above come back when it is off.</summary>
    public bool GameColors { get; set; }
    /// <summary>"None", "File" or "Game", which shows the cover of the game played last.</summary>
    public string Picture { get; set; } = "None";
    /// <summary>The copy in SleekHub's own folder, by name alone, so it still fits when that folder moves.</summary>
    public string? File { get; set; }
    /// <summary>0 to 40.</summary>
    public int Blur { get; set; } = 12;
    /// <summary>0 to 90: how much the background colour covers the picture.</summary>
    public int Cover { get; set; } = 45;
    /// <summary>0 to 70: how much of the picture shows through cards and the sidebar.</summary>
    public int Glass { get; set; } = 25;
    /// <summary>80 to 140 percent: how big everything is.</summary>
    public int Scale { get; set; } = 100;
    /// <summary>A font on this PC. Empty is the usual one.</summary>
    public string Font { get; set; } = "";
    /// <summary>Only in theme files: "Dark" or "Light", when the theme was made for one of them.</summary>
    public string? Mode { get; set; }

    /// <summary>A plain name and nothing else. Windows would also take a path, even one to another computer, and themes come from strangers.</summary>
    public static bool IsFontName(string? s) => s is { Length: <= 60 } && s.All(c => char.IsLetterOrDigit(c) || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.SpacingCombiningMark || c is ' ' or '-' or '_' or '.' or '&' or '\'' or '(' or ')' or '+');

    public void Tidy()
    {
        (TintStrength, Blur, Cover, Glass) = (Math.Clamp(TintStrength, 0, 100), Math.Clamp(Blur, 0, 40), Math.Clamp(Cover, 0, 90), Math.Clamp(Glass, 0, 70));
        Scale = Math.Clamp(Scale, 80, 140);
        if (Rgb.Parse(Accent) is null) Accent = "";
        if (Rgb.Parse(Tint) is null) Tint = "";
        if (Picture is not ("File" or "Game")) Picture = "None";
        if (File is not null && File != Path.GetFileName(File)) File = null;
        if (!IsFontName(Font)) Font = "";
        if (Mode is not ("Dark" or "Light")) Mode = null;
    }
}

/// <summary>Light by day, dark at night.</summary>
public static class ThemeClock
{
    private const int Day = 24 * 60;
    /// <param name="now">Minutes after midnight, as are the other two.</param>
    public static bool IsDark(int now, int lightFrom, int darkFrom) => lightFrom == darkFrom || (lightFrom < darkFrom ? now < lightFrom || now >= darkFrom : now >= darkFrom && now < lightFrom);
    /// <summary>How long until it changes, so that nothing has to look at the clock in between.</summary>
    public static TimeSpan Next(TimeSpan now, int lightFrom, int darkFrom)
    {
        double Until(int at) { var d = at - now.TotalMinutes; return d <= 0 ? d + Day : d; }
        return TimeSpan.FromMinutes(Math.Min(Until(lightFrom), Until(darkFrom)));
    }
}

public readonly record struct Rgb(byte R, byte G, byte B)
{
    public static Rgb? Parse(string? s)
    {
        s = s?.Trim().TrimStart('#') ?? "";
        if (s.Length == 3) s = string.Concat(s.Select(c => $"{c}{c}"));
        return s.Length == 6 && uint.TryParse(s, System.Globalization.NumberStyles.AllowHexSpecifier, null, out var v) ? new((byte)(v >> 16), (byte)(v >> 8), (byte)v) : null;
    }
    public override string ToString() => $"#{R:X2}{G:X2}{B:X2}";
    public Rgb Mix(Rgb o, double part) => new((byte)Math.Round(R + (o.R - R) * part), (byte)Math.Round(G + (o.G - G) * part), (byte)Math.Round(B + (o.B - B) * part));
    /// <summary>How bright it looks, as WCAG defines it.</summary>
    public double Light { get { static double L(byte c) { var v = c / 255.0; return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); } return 0.2126 * L(R) + 0.7152 * L(G) + 0.0722 * L(B); } }
    /// <summary>A strong colour of this hue, 0 to 360.</summary>
    public static Rgb FromHue(double h)
    {
        byte C(double shift) { var k = (shift + h / 30) % 12; return (byte)Math.Round(255 * (0.58 - 0.3 * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1)))); }
        return new(C(0), C(8), C(4));
    }
    public double Hue
    {
        get
        {
            double max = Math.Max(R, Math.Max(G, B)), d = max - Math.Min(R, Math.Min(G, B));
            return d == 0 ? 0 : 60 * (max == R ? ((G - B) / d + 6) % 6 : max == G ? (B - R) / d + 2 : (R - G) / d + 4);
        }
    }
    public double Contrast(Rgb o) { var (a, b) = (Light, o.Light); return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05); }
}

/// <summary>Turns two chosen colours into all the ones the app draws with, and keeps everything readable whatever was chosen.</summary>
public static class LookColors
{
    private static readonly Rgb White = new(255, 255, 255), Black = new(0, 0, 0);

    /// <param name="basis">The colours of the plain dark or light look, by name.</param>
    /// <returns>Only what is different.</returns>
    public static IReadOnlyDictionary<string, Rgb> Make(Look look, bool dark, IReadOnlyDictionary<string, Rgb> basis)
    {
        var o = new Dictionary<string, Rgb>();
        if (Rgb.Parse(look.Tint) is { } tint && look.TintStrength > 0)
        {
            // Surfaces keep their own brightness and only take on the colour, so the steps between them stay.
            foreach (var k in new[] { "Bg", "Sidebar", "Surface", "Raised", "Hover", "Border", "BorderStrong", "Chrome" })
                if (basis.TryGetValue(k, out var c)) o[k] = Tinted(c, tint, look.TintStrength / 100.0 * (dark ? 0.9 : 0.6));
        }
        if (Rgb.Parse(look.Accent) is { } a)
        {
            var back = o.GetValueOrDefault("Surface", basis["Surface"]);
            var lift = dark ? White : Black;
            for (var i = 0; i < 20 && a.Contrast(back) < (dark ? 4.5 : 4.0); i++) a = a.Mix(lift, 0.08);
            o["Accent"] = a;
            o["AccentStrong"] = a.Mix(Black, dark ? 0.14 : 0.05);
            o["OnAccent"] = Black.Mix(a, 0.08) is var ink && ink.Contrast(o["AccentStrong"]) >= White.Contrast(o["AccentStrong"]) ? ink : White;
            o["AccentSoft"] = back.Mix(a, 0.14);
            o["Series1"] = dark ? a.Mix(Black, 0.24) : a;
            // The second line in a chart must not look like the first.
            if (basis.TryGetValue("Series2", out var two) && Far(two, o["Series1"]) < 110) o["Series2"] = dark ? new(0xE0, 0x9A, 0x3E) : new(0xB0, 0x60, 0x08);
        }
        // Text is only touched when a tint made it hard to read.
        foreach (var t in new[] { "Text", "Text2", "Text3" })
            if (basis.TryGetValue(t, out var c) && o.TryGetValue("Surface", out var s))
            {
                var need = t == "Text3" ? 4.5 : 6.0;
                for (var i = 0; i < 20 && c.Contrast(s) < need; i++) c = c.Mix(dark ? White : Black, 0.08);
                if (c != basis[t]) o[t] = c;
            }
        return o;
    }

    private static double Far(Rgb a, Rgb b) => Math.Sqrt(Math.Pow(a.R - b.R, 2) + Math.Pow(a.G - b.G, 2) + Math.Pow(a.B - b.B, 2));

    private static Rgb Tinted(Rgb c, Rgb tint, double part)
    {
        var want = c.Light;
        var m = c.Mix(tint, part * 0.35);
        // Back to the brightness it had, a little more for dark ones so that the colour can be seen at all.
        var goal = want < 0.2 ? want * 1.35 : want;
        for (var i = 0; i < 40 && Math.Abs(m.Light - goal) > 0.0015; i++) m = m.Light > goal ? m.Mix(Black, 0.06) : m.Mix(White, 0.03);
        return m;
    }
}

/// <summary>Works on the pixels of a background picture, four bytes each: blue, green, red and one that is not used.</summary>
public static class LookPicture
{
    /// <summary>Three quick passes that together look like a soft blur. Done once when the picture is chosen, so it costs nothing afterwards.</summary>
    public static void Blur(byte[] px, int w, int h, int radius)
    {
        if (radius < 1 || w < 2 || h < 2) return;
        var line = new byte[Math.Max(w, h) * 4];
        for (var pass = 0; pass < 3; pass++)
        {
            for (var y = 0; y < h; y++) Line(px, y * w * 4, 4, w, Math.Min(radius, w - 1), line);
            for (var x = 0; x < w; x++) Line(px, x * 4, w * 4, h, Math.Min(radius, h - 1), line);
        }
    }
    private static void Line(byte[] px, int start, int step, int n, int r, byte[] line)
    {
        for (var i = 0; i < n; i++) { var p = start + i * step; line[i * 4] = px[p]; line[i * 4 + 1] = px[p + 1]; line[i * 4 + 2] = px[p + 2]; }
        for (var c = 0; c < 3; c++)
        {
            // The edge counts on beyond itself, so the rim does not turn dark.
            int sum = line[c] * (r + 1), size = 2 * r + 1;
            for (var i = 1; i <= r; i++) sum += line[Math.Min(i, n - 1) * 4 + c];
            for (var i = 0; i < n; i++)
            {
                px[start + i * step + c] = (byte)(sum / size);
                sum += line[Math.Min(i + r + 1, n - 1) * 4 + c] - line[Math.Max(i - r, 0) * 4 + c];
            }
        }
    }

    /// <summary>The brightest and the darkest spot about as big as a few letters.</summary>
    public static (Rgb Bright, Rgb Dark) Ends(byte[] px, int w, int h)
    {
        Rgb bright = new(0, 0, 0), dark = new(255, 255, 255);
        const int size = 24;
        for (var y = 0; y < h; y += size)
        for (var x = 0; x < w; x += size)
        {
            long r = 0, g = 0, b = 0, n = 0;
            for (var j = y; j < Math.Min(h, y + size); j += 2)
            for (var i = x; i < Math.Min(w, x + size); i += 2) { var p = (j * w + i) * 4; b += px[p]; g += px[p + 1]; r += px[p + 2]; n++; }
            var c = new Rgb((byte)(r / n), (byte)(g / n), (byte)(b / n));
            if (c.Light > bright.Light) bright = c;
            if (c.Light < dark.Light) dark = c;
        }
        return (bright, dark);
    }

    /// <summary>How much of the background colour has to lie over the picture so that everything written on it can be read. At least what was asked for.</summary>
    public static int CoverFor(Look look, (Rgb Bright, Rgb Dark) ends, Func<string, Rgb> color)
    {
        for (var cover = look.Cover; ; cover++)
        {
            bool Fine(Rgb spot)
            {
                var page = spot.Mix(color("Bg"), cover / 100.0);
                var card = page.Mix(color("Surface"), 1 - look.Glass / 100.0);
                return color("Text2").Contrast(page) >= 4.5 && color("Text3").Contrast(page) >= 3 && color("Text2").Contrast(card) >= 4.5 && color("Text3").Contrast(card) >= 3.6;
            }
            if (cover >= 97 || Fine(ends.Bright) && Fine(ends.Dark)) return cover;
        }
    }
    public static void Shade(byte[] px, Rgb with, int cover)
    {
        // Every result is known beforehand: 256 for each colour.
        byte[] Table(byte c) => [.. Enumerable.Range(0, 256).Select(v => (byte)Math.Round(v + (c - v) * cover / 100.0))];
        var (b, g, r) = (Table(with.B), Table(with.G), Table(with.R));
        for (var i = 0; i + 3 < px.Length; i += 4) (px[i], px[i + 1], px[i + 2], px[i + 3]) = (b[px[i]], g[px[i + 1]], r[px[i + 2]], 255);
    }

    /// <summary>The strongest colour in the picture, or null for a grey one.</summary>
    public static Rgb? Accent(byte[] px)
    {
        var bins = new (double W, double R, double G, double B)[24];
        for (var i = 0; i + 3 < px.Length; i += 4 * 7)
        {
            double r = px[i + 2], g = px[i + 1], b = px[i], max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            if (max < 50 || max - min < 40) continue;
            var hue = max == r ? (g - b) / (max - min) + 6 : max == g ? (b - r) / (max - min) + 2 : (r - g) / (max - min) + 4;
            var w = (max - min) / max * max / 255;
            ref var q = ref bins[(int)(hue * 4) % 24];
            q = (q.W + w, q.R + r * w, q.G + g * w, q.B + b * w);
        }
        var best = bins.MaxBy(b => b.W);
        return best.W <= px.Length / 4.0 / 7 * 0.004 ? null : new((byte)(best.R / best.W), (byte)(best.G / best.W), (byte)(best.B / best.W));
    }
}

/// <summary>A theme as one file to share: the choices and the picture.</summary>
public static class LookFile
{
    public const string Extension = ".sleektheme";
    private const int Largest = 30_000_000;

    /// <param name="mode">"Dark" or "Light": what it looks right in.</param>
    public static void Save(string to, Look look, string? picture, string? mode = null)
    {
        var tmp = to + ".part";
        try
        {
            using (var z = System.IO.Compression.ZipFile.Open(tmp, System.IO.Compression.ZipArchiveMode.Create))
            {
                using (var w = new StreamWriter(z.CreateEntry("theme.json").Open())) 
                {
                    var o = System.Text.Json.JsonSerializer.SerializeToNode(look, Data.Json.Default.Look)!.AsObject();
                    o["Mode"] = mode;
                    w.Write(o.ToJsonString());
                }
                if (picture is not null && look.Picture == "File")
                {
                    using var i = System.IO.File.OpenRead(picture);
                    using var o = z.CreateEntry("picture" + Path.GetExtension(picture).ToLowerInvariant(), System.IO.Compression.CompressionLevel.NoCompression).Open();
                    i.CopyTo(o);
                }
            }
            System.IO.File.Move(tmp, to, true);
        }
        finally { System.IO.File.Delete(tmp); }
    }

    /// <param name="folder">Where the picture goes, under a new name.</param>
    /// <exception cref="InvalidDataException">Not a theme.</exception>
    public static Look Open(string file, string folder)
    {
        using var z = System.IO.Compression.ZipFile.OpenRead(file);
        var e = z.GetEntry("theme.json") ?? throw new InvalidDataException("This is not a SleekHub theme.");
        Look? l;
        using (var s = e.Open())
            try { l = System.Text.Json.JsonSerializer.Deserialize(SafeIo.ReadAtMost(s, 20_000, 2000), Data.Json.Default.Look); }
            catch (System.Text.Json.JsonException) { throw new InvalidDataException("This is not a SleekHub theme."); }
        if (l is null) throw new InvalidDataException("This is not a SleekHub theme.");
        l.File = null;
        l.Tidy();
        if (l.Picture != "File") return l;
        var p = z.Entries.FirstOrDefault(x => x.FullName is "picture.png" or "picture.jpg" or "picture.jpeg" or "picture.bmp" or "picture.webp");
        if (p is null) { l.Picture = "None"; return l; }
        byte[] b;
        using (var s = p.Open()) b = SafeIo.ReadAtMost(s, Largest, 1_000_000);
        Directory.CreateDirectory(folder);
        l.File = $"background-{Guid.NewGuid():N}{Path.GetExtension(p.FullName)}";
        System.IO.File.WriteAllBytes(Path.Combine(folder, l.File), b);
        return l;
    }
}

/// <summary>A theme from SleekHub's own page, as the list there describes it.</summary>
public sealed record GalleryTheme(string Id, string Name, string By, bool Dark, string Accent, string Tint, int Strength, bool Picture, int Bytes);

public static class ThemeGallery
{
    public const string Site = "https://ovprlord.github.io/SleekHub/themes/", SendIn = "https://github.com/ovprlord/SleekHub/issues/new?title=Theme%3A%20&body=";
    public static string FileOf(string id) => $"{Site}{id}{LookFile.Extension}";
    public static string PreviewOf(string id) => $"{Site}{id}.jpg";

    /// <summary>Anything in the list that is not as it should be is left out.</summary>
    /// <exception cref="InvalidDataException">Not the list at all.</exception>
    public static IReadOnlyList<GalleryTheme> Parse(string json)
    {
        try
        {
            using var d = System.Text.Json.JsonDocument.Parse(json, new() { MaxDepth = 8 });
            if (d.RootElement.ValueKind != System.Text.Json.JsonValueKind.Array) throw new InvalidDataException("The list of themes could not be read.");
            var l = new List<GalleryTheme>();
            foreach (var e in d.RootElement.EnumerateArray().Take(500))
            {
                if (e.ValueKind != System.Text.Json.JsonValueKind.Object) continue;
                string S(string n) => e.TryGetProperty(n, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString()! : "";
                int N(string n) => e.TryGetProperty(n, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Number && v.TryGetInt32(out var i) ? i : 0;
                bool B(string n) => e.TryGetProperty(n, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.True;
                var (id, name) = (S("id"), S("name"));
                if (id.Length is 0 or > 60 || !id.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-') || name.Length is 0 or > 60) continue;
                if ((S("accent") is { Length: > 0 } a && Rgb.Parse(a) is null) || (S("tint") is { Length: > 0 } t && Rgb.Parse(t) is null)) continue;
                l.Add(new(id, name, S("by") is { Length: > 0 and <= 60 } by ? by : "", B("dark"), S("accent"), S("tint"), Math.Clamp(N("strength"), 0, 100), B("picture"), Math.Max(0, N("bytes"))));
            }
            return [.. l.DistinctBy(x => x.Id)];
        }
        catch (System.Text.Json.JsonException e) { throw new InvalidDataException("The list of themes could not be read.", e); }
    }

    private static async Task<byte[]> GetAsync(HttpClient http, string url, int max, CancellationToken ct)
    {
        try
        {
            using var r = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!r.IsSuccessStatusCode) throw new IOException($"SleekHub's website did not answer as expected (error {(int)r.StatusCode}). Try again later.");
            using var ms = new MemoryStream();
            if (!await Mods.Http.CopyAsync(r.Content, ms, max, null, ct)) throw new IOException("The file on the website is too large.");
            return ms.ToArray();
        }
        catch (HttpRequestException e) { throw new IOException("SleekHub's website could not be reached. Check your internet connection.", e); }
        catch (OperationCanceledException e) when (!ct.IsCancellationRequested) { throw new IOException("SleekHub's website took too long to answer.", e); }
    }
    public static async Task<IReadOnlyList<GalleryTheme>> ListAsync(HttpClient http, CancellationToken ct) => Parse(System.Text.Encoding.UTF8.GetString(await GetAsync(http, Site + "index.json", 1 << 20, ct)));

    /// <summary>Fetches one theme. Its picture goes into the user's own folder, as with a theme from a friend.</summary>
    public static async Task<Look> FetchAsync(HttpClient http, GalleryTheme t, string folder, CancellationToken ct)
    {
        var bytes = await GetAsync(http, FileOf(t.Id), 32 << 20, ct);
        var tmp = Path.Combine(Path.GetTempPath(), $"sleekhub-{Guid.NewGuid():N}{LookFile.Extension}");
        try
        {
            await System.IO.File.WriteAllBytesAsync(tmp, bytes, ct);
            var l = await Task.Run(() => LookFile.Open(tmp, folder), ct);
            l.Mode ??= t.Dark ? "Dark" : "Light";
            return l;
        }
        finally { System.IO.File.Delete(tmp); }
    }
}
