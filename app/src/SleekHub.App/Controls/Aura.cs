using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace SleekHub.App.Controls;

/// <summary>
/// The light a game's cover throws on what is behind it: a soft glow in the strongest colour of its picture, crossed by the slanted bars of our own logo.
/// Drawn once per game, so it costs nothing while it is on screen.
/// </summary>
public sealed class Aura : FrameworkElement
{
    private static DependencyProperty Text(string name) => DependencyProperty.Register(name, typeof(string), typeof(Aura), new FrameworkPropertyMetadata(null, (o, _) => ((Aura)o).Find()));
    public static readonly DependencyProperty SourceProperty = Text(nameof(Source)), IconSourceProperty = Text(nameof(IconSource)), TitleProperty = Text(nameof(Title));
    private static readonly DependencyProperty Tone = DependencyProperty.Register("Tone", typeof(Brush), typeof(Aura), new FrameworkPropertyMetadata(null, (o, _) => ((Aura)o).Find()));
    private static readonly DependencyProperty Back = DependencyProperty.Register("Back", typeof(Brush), typeof(Aura), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public string? Source { get => (string?)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public string? IconSource { get => (string?)GetValue(IconSourceProperty); set => SetValue(IconSourceProperty, value); }
    public string? Title { get => (string?)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public double Radius { get; set; } = 13;
    /// <summary>Fades out before the lower edge, for a glow that has no card around it.</summary>
    public bool Open { get; set; }

    /// <summary>A faint one in the theme's own colour, for the top of every page. A picture of your own needs no light of ours.</summary>
    public bool Quiet { get; set; }
    private static readonly DependencyProperty Card = DependencyProperty.Register("Card", typeof(Brush), typeof(Aura), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private Color? _colour;
    private int _gen;

    public Aura()
    {
        IsHitTestVisible = false;
        SetResourceReference(Tone, "Accent"); SetResourceReference(Back, "Raised"); SetResourceReference(Card, "Surface");
        Loaded += (_, _) => Find();
    }

    private bool Light => GetValue(Back) is SolidColorBrush b && b.Color.R + b.Color.G + b.Color.B > 384;

    private async void Find()
    {
        if (!IsLoaded) return;
        var gen = ++_gen;
        if (Quiet) { _colour = (GetValue(Tone) as SolidColorBrush)?.Color; InvalidateVisual(); return; }
        Color? found = null;
        try { if (!string.IsNullOrEmpty(Source) && await ImageLoader.LoadAsync(Source, 128) is BitmapSource b) found = Strongest(b); }
        catch (OperationCanceledException) { }
        if (gen != _gen) return;
        _colour = found ?? (string.IsNullOrEmpty(Title) ? null : Stand.Tint(Title, Stand.IsMark(IconSource) ? IconSource : null, GetValue(Tone) is SolidColorBrush t ? t.Color : Colors.Gray));
        InvalidateVisual();
        if (_colour is not null && !Ui.ReduceMotion) BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { FillBehavior = FillBehavior.Stop });
    }

    /// <summary>Bright, colourful spots count most: a mostly black picture still has a colour people remember it by.</summary>
    private static Color? Strongest(BitmapSource b)
    {
        var small = new FormatConvertedBitmap(new TransformedBitmap(b, new ScaleTransform(24.0 / b.PixelWidth, 24.0 / b.PixelHeight)), PixelFormats.Bgra32, null, 0);
        var (w, h) = (small.PixelWidth, small.PixelHeight);
        var p = new byte[w * h * 4];
        small.CopyPixels(p, w * 4, 0);
        double r = 0, g = 0, l = 0, sum = 0;
        for (var i = 0; i < p.Length; i += 4)
        {
            int max = Math.Max(p[i], Math.Max(p[i + 1], p[i + 2])), min = Math.Min(p[i], Math.Min(p[i + 1], p[i + 2]));
            var k = (max - min) * (double)max * p[i + 3] / 255 + 1;
            (l, g, r, sum) = (l + p[i] * k, g + p[i + 1] * k, r + p[i + 2] * k, sum + k);
        }
        if (sum <= 0) return null;
        (r, g, l) = (r / sum, g / sum, l / sum);
        var up = Math.Clamp(150 / Math.Max(1, Math.Max(r, Math.Max(g, l))), 0.8, 3); // dark colours would not show as light
        return Color.FromRgb((byte)Math.Min(255, r * up), (byte)Math.Min(255, g * up), (byte)Math.Min(255, l * up));
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 2 || h < 2 || _colour is not { } c) return;
        if (Quiet && GetValue(Card) is SolidColorBrush { Color.A: < 255 }) return;
        var strong = (Light ? 0.24 : 0.42) * (Quiet ? 0.3 : 1);
        SolidColorBrush Soft(double a) { var b = new SolidColorBrush(Color.FromArgb((byte)(255 * a), c.R, c.G, c.B)); b.Freeze(); return b; }
        Color At(double a) => Color.FromArgb((byte)(255 * a), c.R, c.G, c.B);
        var box = new RectangleGeometry(new Rect(0, 0, w, h), Radius, Radius);
        dc.PushClip(box);
        if (Open) dc.PushOpacityMask(new LinearGradientBrush(Colors.Black, Colors.Transparent, new Point(0, 0.15), new Point(0, 1)));
        var glow = new RadialGradientBrush { MappingMode = BrushMappingMode.Absolute, Center = new Point(w * 0.1, h * 0.35), GradientOrigin = new Point(w * 0.1, h * 0.35), RadiusX = Math.Max(420, w * 0.75), RadiusY = Math.Max(300, h * 1.3) };
        glow.GradientStops.Add(new(At(strong), 0)); glow.GradientStops.Add(new(At(strong * 0.45), 0.45)); glow.GradientStops.Add(new(At(0), 1));
        glow.Freeze();
        dc.DrawRectangle(glow, null, new Rect(0, 0, w, h));
        // The bars lean like the S of the logo.
        double lean = h * 0.55, right = w + lean * 0.35;
        for (var i = 0; i < 4; i++)
        {
            double thick = Math.Max(16, h * (0.2 - i * 0.04)), x = right - i * h * 0.34 - thick;
            var g = new StreamGeometry();
            using (var s = g.Open()) { s.BeginFigure(new Point(x, 0), true, true); s.PolyLineTo([new Point(x + thick, 0), new Point(x + thick - lean, h), new Point(x - lean, h)], false, false); }
            g.Freeze();
            dc.DrawGeometry(Soft(((Light ? 0.075 : 0.11) - i * (Light ? 0.015 : 0.022)) * (Quiet ? 0.42 : 1)), null, g);
        }
        if (Open) dc.Pop();
        dc.Pop();
    }
}
