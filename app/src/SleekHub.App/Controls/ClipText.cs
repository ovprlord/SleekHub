using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SleekHub.Core.Recording;

namespace SleekHub.App.Controls;

/// <summary>Text for a clip: white with a dark edge, so that it can be read above anything.</summary>
public static class ClipText
{
    /// <param name="place">Top, Middle or Bottom.</param>
    /// <param name="size">Small, Medium or Large.</param>
    public static FrameSticker? Draw(FramePlan p, string text, string place, string size, TimeSpan until)
    {
        if (text.Trim().Length == 0) return null;
        var side = Math.Min(p.Width, p.Height);
        var em = side * (size switch { "Small" => 0.05, "Large" => 0.1, _ => 0.07 });
        var t = new FormattedText(text.Trim(), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI Variable Display, Segoe UI, Inter"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), em, Brushes.White, 1)
        { MaxTextWidth = p.Width * 0.88, MaxTextHeight = p.Height * 0.5, Trimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center };
        var edge = em * 0.16;
        int w = p.Width, h = Math.Min(p.Height, (int)Math.Ceiling(t.Height + edge * 2));
        // Apps for tall videos put their own buttons and names at the top and bottom.
        var (high, low) = p.Height > p.Width ? (0.13, 0.22) : (0.05, 0.06);
        var y = place switch { "Top" => (int)(p.Height * high), "Middle" => (p.Height - h) / 2, _ => (int)(p.Height * (1 - low)) - h };
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            var g = t.BuildGeometry(new Point(p.Width * 0.06, edge));
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(225, 0, 0, 0)), edge) { LineJoin = PenLineJoin.Round }, g);
            dc.DrawGeometry(Brushes.White, null, g);
        }
        var b = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        b.Render(v);
        var px = new byte[w * h * 4];
        b.CopyPixels(px, w * 4, 0);
        return new(px, 0, Math.Max(0, y), w, h, until);
    }

    /// <summary>One picture of the clip as it will be, made by the same code that makes the video.</summary>
    public static BitmapSource Preview(BitmapSource still, FramePlan p, IReadOnlyList<FrameSticker> stickers)
    {
        var flat = new FormatConvertedBitmap(still, PixelFormats.Bgr32, null, 0);
        var (w, h) = (flat.PixelWidth, flat.PixelHeight);
        var px = new byte[w * h * 4];
        flat.CopyPixels(px, w * 4, 0);
        var to = new byte[p.Width * p.Height * 4];
        new FramePainter(p).Paint(px, w * 4, h, to, stickers, TimeSpan.Zero);
        var b = BitmapSource.Create(p.Width, p.Height, 96, 96, PixelFormats.Bgr32, null, to, p.Width * 4);
        b.Freeze();
        return b;
    }
}
