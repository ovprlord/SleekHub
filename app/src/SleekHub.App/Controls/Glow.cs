using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using SleekHub.Core;

namespace SleekHub.App.Controls;

/// <summary>Something with a picture whose colours can be borrowed.</summary>
public interface IPictured : INotifyPropertyChanged
{
    string? Cover { get; }
    string? Icon { get; }
    string Title { get; }
}

/// <summary>
/// The light a picture throws around itself: a very small, blurred copy of it, stretched around the edge, so every side glows in the colours that are there.
/// It is worked out once per picture and then is a picture like any other. There is no effect that the graphics card would have to repeat.
/// </summary>
public sealed class Glow : FrameworkElement
{
    private static readonly PropertyChangedCallback Again = (o, _) => ((Glow)o).Find();
    public static readonly DependencyProperty OfProperty = DependencyProperty.Register(nameof(Of), typeof(IPictured), typeof(Glow), new FrameworkPropertyMetadata(null, (o, e) => ((Glow)o).Follow(e.OldValue as IPictured, e.NewValue as IPictured)));
    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(nameof(Source), typeof(string), typeof(Glow), new FrameworkPropertyMetadata(null, Again));
    private static readonly DependencyProperty Back = DependencyProperty.Register("Back", typeof(Brush), typeof(Glow), new FrameworkPropertyMetadata(null, Again));
    public IPictured? Of { get => (IPictured?)GetValue(OfProperty); set => SetValue(OfProperty, value); }
    /// <summary>Another picture than the cover, when that is what is on show.</summary>
    public string? Source { get => (string?)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    /// <summary>How far the light reaches.</summary>
    public double Spread { get; set; } = 26;
    public double Radius { get; set; } = 12;

    private const int Pad = 7, Strip = 10;
    private static readonly Dictionary<string, ImageSource> Made = [];
    private ImageSource? _light;
    private string? _key;
    private int _gen;

    public Glow()
    {
        IsHitTestVisible = false;
        SetResourceReference(Back, "Surface");
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Linear);
        Loaded += (_, _) => Find();
    }

    private void Follow(IPictured? was, IPictured? now)
    {
        if (was is not null) PropertyChangedEventManager.RemoveHandler(was, OnChanged, string.Empty);
        if (now is not null) PropertyChangedEventManager.AddHandler(now, OnChanged, string.Empty);
        Find();
    }
    private void OnChanged(object? s, PropertyChangedEventArgs e) { if (e.PropertyName is null or "" or nameof(IPictured.Cover)) Find(); }
    protected override void OnRenderSizeChanged(SizeChangedInfo i) { base.OnRenderSizeChanged(i); Find(); }

    private async void Find()
    {
        double w = ActualWidth, h = ActualHeight;
        if (!IsLoaded || w < 8 || h < 8) return;
        // The size in dots of the light. Steps of four, so a window being pulled wider does not ask for a new one all the time.
        var dot = Spread / Pad;
        int dw = Math.Clamp((int)(w / dot / 4) * 4, 8, 200), dh = Math.Clamp((int)(h / dot / 4) * 4, 8, 120);
        var path = Source ?? Of?.Cover;
        var key = $"{path ?? Of?.Icon + "|" + Of?.Title}|{dw}x{dh}";
        if (key == _key) return;
        var gen = ++_gen;
        if (!Made.TryGetValue(key, out var light))
        {
            var (px, tone) = await Colours(path, Of);
            if (gen != _gen || tone is not { } t) return;
            light = await Task.Run(() => Light(px, t, dw, dh));
            if (gen != _gen) return;
            if (Made.Count > 300) Made.Clear();
            Made[key] = light;
        }
        var first = _light is null;
        (_light, _key) = (light, key);
        InvalidateVisual();
        if (first && !Ui.ReduceMotion && ReadLocalValue(OpacityProperty) == DependencyProperty.UnsetValue) BeginAnimation(OpacityProperty, new DoubleAnimation(0, Opacity, TimeSpan.FromMilliseconds(320)) { FillBehavior = FillBehavior.Stop });
    }

    /// <summary>A small copy of the picture and its strongest colour. A drawn cover has only the colour.</summary>
    internal static async Task<(BitmapSource? Picture, Color? Tone)> Colours(string? path, IPictured? of)
    {
        BitmapSource? b = null;
        try { if (!string.IsNullOrEmpty(path)) b = await ImageLoader.LoadAsync(path, 128) as BitmapSource; }
        catch (OperationCanceledException) { }
        if (b is not null)
        {
            var flat = new FormatConvertedBitmap(b, PixelFormats.Bgr32, null, 0);
            var px = new byte[flat.PixelWidth * 4 * flat.PixelHeight];
            flat.CopyPixels(px, flat.PixelWidth * 4, 0);
            return (b, LookPicture.Accent(px) is { } a ? Vivid(a) : Color.FromRgb(176, 182, 190));
        }
        return (null, of is null ? null : Stand.Tint(of.Title, Stand.IsMark(of.Icon) ? of.Icon : null, Application.Current.TryFindResource("Accent") is SolidColorBrush t ? t.Color : Colors.Gray));
    }

    /// <summary>The colour the way it looks as light: as bright as it gets and not washed out. An average over many dots is always duller than what people see.</summary>
    private static Color Vivid(Rgb c)
    {
        double max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B)), was = (max - min) / Math.Max(1, max), want = Math.Min(0.85, was * 1.35);
        byte V(double v) => (byte)Math.Clamp(240 * (1 - (max - v) / Math.Max(1, max - min) * want), 0, 255);
        return Color.FromRgb(V(c.R), V(c.G), V(c.B));
    }

    private static BitmapSource Light(BitmapSource? picture, Color tone, int dw, int dh)
    {
        int w = dw + Pad * 2, h = dh + Pad * 2;
        var a = new float[w * h * 4];
        byte[]? px = null;
        if (picture is not null)
        {
            var small = new FormatConvertedBitmap(new TransformedBitmap(picture, new ScaleTransform((double)dw / picture.PixelWidth, (double)dh / picture.PixelHeight)), PixelFormats.Bgr32, null, 0);
            if (small.PixelWidth == dw && small.PixelHeight == dh) { px = new byte[dw * dh * 4]; small.CopyPixels(px, dw * 4, 0); }
        }
        for (var y = 0; y < dh; y++)
            for (var x = 0; x < dw; x++)
            {
                var o = ((y + Pad) * w + x + Pad) * 4;
                float b = tone.B, g = tone.G, r = tone.R;
                if (px is not null)
                {
                    // Each side shines in what is at that side: the average of the strip along the edge, colourful dots first.
                    // Only where that is black does the picture's strongest colour fill in.
                    double sb = 0, sg = 0, sr = 0, sum = 0.001, seen = 0;
                    int left = x, right = dw - 1 - x, top = y, low = dh - 1 - y, near = Math.Min(Math.Min(left, right), Math.Min(top, low));
                    if (near > Pad) near = Pad;
                    var (sx, sy) = near == left ? (1, 0) : near == right ? (-1, 0) : near == top ? (0, 1) : (0, -1);
                    for (var k = 0; k < Strip; k++)
                    {
                        int qx = Math.Clamp(x + sx * (k - near), 0, dw - 1), qy = Math.Clamp(y + sy * (k - near), 0, dh - 1), i = (qy * dw + qx) * 4;
                        int max = Math.Max(px[i], Math.Max(px[i + 1], px[i + 2])), min = Math.Min(px[i], Math.Min(px[i + 1], px[i + 2]));
                        double v = (max - min + 12) * (max + 1.0) / (k + 3);
                        (sb, sg, sr, sum, seen) = (sb + px[i] * v, sg + px[i + 1] * v, sr + px[i + 2] * v, sum + v, Math.Max(seen, max));
                    }
                    var own = Vivid(new Rgb((byte)(sr / sum), (byte)(sg / sum), (byte)(sb / sum)));
                    var part = (float)Math.Clamp((seen - 20) / 70, 0, 1);
                    (b, g, r) = (b + (own.B - b) * part, g + (own.G - g) * part, r + (own.R - r) * part);
                }
                var up = 225 / Math.Max(60, Math.Max(b, Math.Max(g, r)));
                (a[o], a[o + 1], a[o + 2], a[o + 3]) = (Math.Min(255, b * up), Math.Min(255, g * up), Math.Min(255, r * up), 255);
            }
        a = Blur(Blur(a, w, h, 4, w * 4), h, w, w * 4, 4);
        var to = new byte[a.Length];
        for (var i = 0; i < a.Length; i++) to[i] = (byte)Math.Clamp(a[i] + 0.5f, 0, 255);
        var made = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, to, w * 4);
        made.Freeze();
        return made;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BitmapSource, BitmapSource> Softened = [];
    /// <summary>A blurred copy of a small picture, worked out once. Stretched over a big area it is smooth and costs nothing to show.</summary>
    internal static BitmapSource Soft(BitmapSource p) => Softened.GetValue(p, static b =>
    {
        var flat = new FormatConvertedBitmap(b, PixelFormats.Pbgra32, null, 0);
        int w = flat.PixelWidth, h = flat.PixelHeight;
        var px = new byte[w * h * 4];
        flat.CopyPixels(px, w * 4, 0);
        var a = Blur(Blur(Array.ConvertAll(px, x => (float)x), w, h, 4, w * 4), h, w, w * 4, 4);
        // There is less to average at the edges, which must not make them see-through.
        for (var i = 0; i < a.Length; i += 4)
        {
            var up = 255 / Math.Max(1, a[i + 3]);
            for (var c = 0; c < 3; c++) px[i + c] = (byte)Math.Clamp(a[i + c] * up + 0.5f, 0, 255);
            px[i + 3] = 255;
        }
        var made = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, px, w * 4);
        made.Freeze();
        return made;
    });

    /// <summary>Blurs along lines of <paramref name="n"/> dots that are <paramref name="step"/> apart.</summary>
    private static float[] Blur(float[] a, int n, int lines, int step, int next)
    {
        const double sigma = 2.5;
        Span<float> k = stackalloc float[Pad + 1];
        double sum = 0;
        for (var i = 0; i <= Pad; i++) sum += (k[i] = (float)Math.Exp(-i * i / (2 * sigma * sigma))) * (i == 0 ? 1 : 2);
        for (var i = 0; i <= Pad; i++) k[i] /= (float)sum;
        var o = new float[a.Length];
        for (var l = 0; l < lines; l++)
            for (var x = 0; x < n; x++)
                for (var c = 0; c < 4; c++)
                {
                    float v = 0;
                    for (var i = Math.Max(-Pad, -x); i <= Pad && x + i < n; i++) v += a[l * next + (x + i) * step + c] * k[Math.Abs(i)];
                    o[l * next + x * step + c] = v;
                }
        return o;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (_light is null || w < 8 || h < 8) return;
        var outer = new Rect(-Spread, -Spread, w + Spread * 2, h + Spread * 2);
        // Only around the picture: a see-through card must not be lit from below.
        var ring = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(outer), new RectangleGeometry(new Rect(1, 1, w - 2, h - 2), Radius, Radius));
        ring.Freeze();
        dc.PushClip(ring);
        dc.PushOpacity(GetValue(Back) is SolidColorBrush b && b.Color.R + b.Color.G + b.Color.B > 384 ? 0.75 : 0.95);
        dc.DrawImage(_light, outer);
        dc.Pop();
        dc.Pop();
    }

    // ---------- the colours of a game for what stands on its card ----------

    /// <summary>Everything inside takes the colour of this game where it would have the accent colour, such as the Play button and its glow.</summary>
    public static readonly DependencyProperty TonesProperty = DependencyProperty.RegisterAttached("Tones", typeof(IPictured), typeof(Glow), new PropertyMetadata(null, TonesChanged));
    public static IPictured? GetTones(DependencyObject d) => (IPictured?)d.GetValue(TonesProperty);
    public static void SetTones(DependencyObject d, IPictured? value) => d.SetValue(TonesProperty, value);
    private static readonly DependencyProperty TonesBack = DependencyProperty.RegisterAttached("TonesBack", typeof(Brush), typeof(Glow), new PropertyMetadata(null, (o, _) => Tone((FrameworkElement)o)));

    private static void TonesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var f = (FrameworkElement)d;
        // The cover often arrives a moment after the card.
        if (e.OldValue is IPictured was) PropertyChangedEventManager.RemoveHandler(was, Late(f), string.Empty);
        if (e.NewValue is IPictured now) PropertyChangedEventManager.AddHandler(now, Late(f), string.Empty);
        if (e.OldValue is null) f.SetResourceReference(TonesBack, "Raised"); // a new theme needs other shades
        if (f.IsLoaded) Tone(f); else { f.Loaded -= OnToned; f.Loaded += OnToned; }
    }
    private static readonly DependencyProperty LateProperty = DependencyProperty.RegisterAttached("Late", typeof(EventHandler<PropertyChangedEventArgs>), typeof(Glow));
    private static EventHandler<PropertyChangedEventArgs> Late(FrameworkElement f)
    {
        if (f.GetValue(LateProperty) is EventHandler<PropertyChangedEventArgs> h) return h;
        h = (_, e) => { if (e.PropertyName is null or "" or nameof(IPictured.Cover)) Tone(f); };
        f.SetValue(LateProperty, h);
        return h;
    }
    private static void OnToned(object s, RoutedEventArgs e) => Tone((FrameworkElement)s);

    private static async void Tone(FrameworkElement f)
    {
        if (GetTones(f) is not { } game || Application.Current.TryFindResource("Surface") is not SolidColorBrush back) return;
        var cover = game.Cover;
        var (_, tone) = await Colours(cover, game);
        if (tone is not { } t || GetTones(f) != game || game.Cover != cover) return;
        var s = new Rgb(back.Color.R, back.Color.G, back.Color.B);
        foreach (var (name, c) in LookColors.Make(new Look { Accent = new Rgb(t.R, t.G, t.B).ToString() }, s.Light < 0.4, new Dictionary<string, Rgb> { ["Surface"] = s }))
        {
            if (name is not ("Accent" or "AccentStrong" or "OnAccent")) continue;
            var b = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
            b.Freeze();
            f.Resources[name] = b;
        }
    }
}
