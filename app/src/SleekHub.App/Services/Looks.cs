using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SleekHub.App.Controls;
using SleekHub.Core;
using SleekHub.Core.Data;

namespace SleekHub.App.Services;

/// <summary>Lays the user's colours, font and picture over the plain dark or light look.</summary>
public sealed class Looks(AppServices s)
{
    private static readonly string[] SeeThrough = ["Surface", "Sidebar"];
    private readonly Dictionary<bool, IReadOnlyDictionary<string, Rgb>> _basis = [];
    private ResourceDictionary? _own;
    private string? _applied, _shown;
    private int _turn;

    public string Folder => Path.Combine(s.DataDir, "look");
    /// <summary>The picture, ready to be shown as it is, or null.</summary>
    public BitmapSource? Picture { get; private set; }
    /// <summary>How much of the background colour had to lie over the picture.</summary>
    public int Cover { get; private set; }
    public string? Problem { get; private set; }
    public bool Dark { get; private set; } = true;
    public event Action? PictureChanged;

    public IReadOnlyDictionary<string, Rgb> Basis(bool dark)
    {
        if (_basis.TryGetValue(dark, out var b)) return b;
        var d = new ResourceDictionary { Source = new Uri($"Themes/{(dark ? "Dark" : "Light")}.xaml", UriKind.Relative) };
        return _basis[dark] = d.Keys.OfType<string>().Where(k => d[k] is SolidColorBrush { Color.A: 255 }).ToDictionary(k => k, k => ((SolidColorBrush)d[k]).Color is var c ? new Rgb(c.R, c.G, c.B) : default);
    }

    private string? LastCover => s.Library.Games.Where(g => !g.Hidden && g.EffectiveCover is not null && g.LastPlayedUtc is not null).MaxBy(g => g.LastPlayedUtc)?.EffectiveCover;

    private (string Key, Rgb? Color)? _game;
    private string? _asked;
    /// <summary>The look with the colours of the game played last. Finding them takes a moment, so the first time it is painted twice.</summary>
    private Look WithGame(Look l, bool dark, bool plain, bool visible)
    {
        if (!l.GameColors || LastCover is not { } file) return l;
        var key = $"{file} {Stamp(file)}";
        if (_game?.Key != key && _asked != key)
        {
            _asked = key;
            _ = Find();
            async Task Find() { var c = await Task.Run(() => AccentOf(file)); _game = (key, c); Apply(dark, plain, visible); }
        }
        // The colours before stay until the new ones are there. A cover without a strong colour leaves the user's own.
        return _game?.Color is not { } c ? l : new Look { Accent = c.ToString(), Tint = c.ToString(), TintStrength = l.TintStrength, Picture = l.Picture, File = l.File, Blur = l.Blur, Cover = l.Cover, Glass = l.Glass, Scale = l.Scale, Font = l.Font };
    }

    public string? Source(Look l) => l.Picture switch
    {
        "File" when l.File is { } f => Path.Combine(Folder, f),
        "Game" => LastCover,
        _ => null,
    };

    /// <param name="plain">Windows' high contrast is on. Nothing may get in its way.</param>
    /// <param name="visible">False while the window is hidden: the picture is let go then.</param>
    public void Apply(bool dark, bool plain, bool visible)
    {
        var l = plain ? new Look() : WithGame(s.Settings.Current.Look, dark, plain, visible);
        Dark = dark;
        var basis = Basis(dark);
        var made = LookColors.Make(l, dark, basis);
        Rgb C(string k) => made.TryGetValue(k, out var c) ? c : basis[k];
        var source = Source(l);
        var see = source is not null && Problem is null;

        var key = $"{dark} {l.Accent} {l.Tint} {l.TintStrength} {l.Font} {(see ? l.Glass : -1)}";
        if (key != _applied)
        {
            _applied = key;
            var own = new ResourceDictionary();
            void Put(string k, Rgb c, double alpha = 1) { var b = new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * alpha), c.R, c.G, c.B)); b.Freeze(); own[k] = b; }
            foreach (var (k, c) in made) Put(k, c);
            if (made.ContainsKey("Surface")) Put("Solid", C("Surface"));
            if (made.ContainsKey("Accent")) Put("AccentWash", C("Accent"), 0.13);
            if (see) foreach (var k in SeeThrough) Put(k, C(k), 1 - l.Glass / 100.0);
            if (l.Font.Length > 0) own["Font"] = own["FontDisplay"] = new FontFamily(l.Font + ", Segoe UI Variable Text, Segoe UI");
            var all = Application.Current.Resources.MergedDictionaries;
            if (_own is not null) all.Remove(_own);
            _own = own.Count > 0 ? own : null;
            if (_own is not null) all.Add(_own); // the last one wins
        }

        var want = source is null || !visible ? null : $"{source} {Stamp(source)} {l.Blur} {l.Cover} {l.Glass} {key} {s.Settings.Current.SaveResources}";
        if (want == _shown) return;
        _shown = want;
        var turn = ++_turn;
        if (want is null) { (Picture, Problem) = (null, null); PictureChanged?.Invoke(); return; }
        var copy = new Look { Blur = l.Blur, Cover = l.Cover, Glass = l.Glass };
        var colors = new[] { "Bg", "Surface", "Text2", "Text3" }.ToDictionary(k => k, C);
        // A soft picture has no fine detail left, so it needs fewer pixels.
        var most = Math.Min(l.Blur >= 8 ? 1280 : s.Settings.Current.SaveResources ? 1600 : 2560, (int)(SystemParameters.PrimaryScreenWidth * 1.5));
        _ = Make();
        async Task Make()
        {
            var r = await Task.Run(() => Prepare(source!, copy, most, k => colors[k]));
            if (turn != _turn) return; // something else was chosen meanwhile
            (Picture, Cover, Problem) = (r?.Picture, r?.Cover ?? 0, r is null ? "This picture could not be opened." : null);
            if (r is null) { _applied = null; Apply(dark, plain, visible); }
            PictureChanged?.Invoke();
        }
    }
    /// <summary>Big picture mode is dark whatever the theme: it shows pictures from edge to edge, in a room that often is dark too.</summary>
    public ResourceDictionary ForTheSofa()
    {
        var own = new ResourceDictionary();
        if (Dark || SystemParameters.HighContrast) return own;
        own.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("Themes/Dark.xaml", UriKind.Relative) });
        foreach (var (k, c) in LookColors.Make(s.Settings.Current.Look, true, Basis(true))) { var b = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)); b.Freeze(); own[k] = b; }
        return own;
    }
    private static long Stamp(string f) { try { return File.Exists(f) ? File.GetLastWriteTimeUtc(f).Ticks : 0; } catch (Exception e) when (SafeIo.IsExpected(e)) { return 0; } }

    private (BitmapSource Picture, int Cover)? Prepare(string source, Look l, int width, Func<string, Rgb> color)
    {
        try
        {
            if (Pixels(source, width) is not var (px, w, h)) return null;
            LookPicture.Blur(px, w, h, l.Blur * w / 1280);
            var cover = LookPicture.CoverFor(l, LookPicture.Ends(px, w, h), color);
            LookPicture.Shade(px, color("Bg"), cover);
            var b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, w * 4);
            b.Freeze();
            return (b, cover);
        }
        catch (Exception e) when (Bad(e)) { s.Log.Error("Background picture", e); return null; }
    }
    private static bool Bad(Exception e) => SafeIo.IsExpected(e) || e is InvalidOperationException or System.Runtime.InteropServices.COMException or OverflowException or FileFormatException or InvalidDataException or OutOfMemoryException;

    /// <summary>The picture in plain pixels, at most this wide.</summary>
    public static (byte[] Pixels, int Width, int Height)? Pixels(string file, int width)
    {
        if (!File.Exists(file)) return null;
        BitmapSource b = ImageLoader.Decode(File.ReadAllBytes(file), width);
        if (b.PixelWidth > width) b = new TransformedBitmap(b, new ScaleTransform((double)width / b.PixelWidth, (double)width / b.PixelWidth));
        if (b.Format != PixelFormats.Bgr32) b = new FormatConvertedBitmap(b, PixelFormats.Bgr32, null, 0);
        var px = new byte[b.PixelWidth * 4 * b.PixelHeight];
        b.CopyPixels(px, b.PixelWidth * 4, 0);
        return (px, b.PixelWidth, b.PixelHeight);
    }
    public static Rgb? AccentOf(string file)
    {
        try { return Pixels(file, 400) is var (px, _, _) ? LookPicture.Accent(px) : null; }
        catch (Exception e) when (Bad(e)) { return null; }
    }

    /// <summary>Copies the picture next to SleekHub's own data, so it stays when the original is moved.</summary>
    /// <exception cref="InvalidDataException">Not a picture.</exception>
    public string Keep(string file)
    {
        try { if (Pixels(file, 64) is null) throw new InvalidDataException("That file is gone."); }
        catch (Exception e) when (Bad(e) && e is not UnauthorizedAccessException) { throw new InvalidDataException("Windows cannot open this as a picture. JPG and PNG always work.", e); }
        Directory.CreateDirectory(Folder);
        var name = $"background-{Guid.NewGuid():N}{Path.GetExtension(file).ToLowerInvariant()}";
        File.Copy(file, Path.Combine(Folder, name));
        return name;
    }
    /// <summary>Copies that no longer belong to the look. Only files this class named are touched.</summary>
    public void Tidy()
    {
        foreach (var f in SafeIo.Files(Folder, "background-*"))
            if (Path.GetFileName(f) != s.Settings.Current.Look.File) try { File.Delete(f); } catch (Exception e) when (SafeIo.IsExpected(e)) { }
    }
}
