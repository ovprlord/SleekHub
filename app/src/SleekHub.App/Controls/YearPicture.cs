using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SleekHub.App.ViewModels;

namespace SleekHub.App.Controls;

/// <summary>Draws a year or a month as one picture to share. Always dark, whatever the app looks like.</summary>
public static class YearPicture
{
    private const int W = 1080, H = 1350;
    private static SolidColorBrush C(uint c) { var b = new SolidColorBrush(Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c)); b.Freeze(); return b; }

    public static void Save(string file, string heading, string total, IReadOnlyList<YearGame> games, IReadOnlyList<(string Name, string Value, string Note)> facts, IReadOnlyList<Bar> bars, IReadOnlyList<ImageSource?> covers, IReadOnlyList<ImageSource>? clips = null)
    {
        var extra = clips is { Count: > 0 } ? 215 : 0;
        var v = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
        using (var dc = v.RenderOpen())
        {
            SolidColorBrush white = C(0xF2F4F3), soft = C(0x9AA3A0), green = C(0x3ECF8E), card = C(0x181B1D);
            void Text(string s, double x, double yy, double size, Brush b, bool bold = false, double max = W - 160)
            {
                var t = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI Variable Display, Segoe UI, Inter"), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), size, b, 1) { MaxTextWidth = max, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
                dc.DrawText(t, new Point(x, yy));
            }
            dc.DrawRectangle(C(0x0E1011), null, new Rect(0, 0, W, H + extra));
            dc.DrawRectangle(green, null, new Rect(80, 80, 56, 6));
            Text(Words.Say(heading), 80, 104, 64, white, true);
            Text(Words.Say(total), 80, 190, 34, green, true);
            var top = games.Take(5).ToList();
            for (var i = 0; i < top.Count; i++)
            {
                var r = i == 0 ? new Rect(80, 270, 300, 450) : new Rect(420, 270 + (i - 1) * 114, 72, 100);
                var g = new RectangleGeometry(r, 12, 12);
                dc.DrawRoundedRectangle(card, null, r, 12, 12);
                if (covers.ElementAtOrDefault(i) is { } c)
                {
                    // A cover fills the frame and is cut where it sticks out. A square icon stands in the middle.
                    var k = c.Width > c.Height * 0.9 && c.Width < c.Height * 1.1 ? Math.Min(r.Width / c.Width, r.Height / c.Height) * 0.66 : Math.Max(r.Width / c.Width, r.Height / c.Height);
                    dc.PushClip(g);
                    dc.DrawImage(c, new Rect(r.X + (r.Width - c.Width * k) / 2, r.Y + (r.Height - c.Height * k) / 2, c.Width * k, c.Height * k));
                    dc.Pop();
                }
                else
                {
                    dc.PushClip(g);
                    Stand.Cover(dc, r, top[i].Title, Stand.IsMark(top[i].Icon) ? top[i].Icon : null, null, false, green.Color, false, new FontFamily("Segoe UI Variable Display, Segoe UI, Inter"), 1);
                    dc.Pop();
                }
                if (i == 0) { Text("1  " + top[i].Title, 80, 740, 32, white, true, W - 160); Text(top[i].Time, 80, 786, 26, soft); }
                else { Text($"{i + 1}  {top[i].Title}", 516, r.Y + 14, 28, white, true, W - 596); Text(top[i].Time, 516, r.Y + 54, 24, soft); }
            }
            for (var i = 0; i < 3; i++)
            {
                var x = 80 + i * 313;
                dc.DrawRoundedRectangle(card, null, new Rect(x, 870, 294, 170), 18, 18);
                Text(Words.Say(facts[i].Name), x + 24, 892, 22, soft, false, 250);
                Text(Words.Say(facts[i].Value), x + 24, 926, 42, white, true, 250);
                Text(Words.Say(facts[i].Note), x + 24, 990, 20, soft, false, 250);
            }
            // The months of a year, or the days of a month
            var step = 920.0 / Math.Max(1, bars.Count);
            var most = Math.Max(1, bars.Max(b => b.Minutes));
            for (var i = 0; i < bars.Count; i++)
            {
                var h = bars[i].Minutes / most * 130;
                var x = 80 + i * step;
                if (h > 0) dc.DrawRoundedRectangle(green, null, new Rect(x, 1220 - Math.Max(6, h), step * 0.65, Math.Max(6, h)), 4, 4);
                if (bars[i].Label.Length > 0) Text(bars[i].Label, x, 1230, 19, soft, false, Math.Max(step, 40));
            }
            for (var i = 0; i < Math.Min(3, clips?.Count ?? 0); i++)
            {
                var (r, c) = (new Rect(80 + i * 313, 1290, 294, 165), clips![i]);
                var k = Math.Max(r.Width / c.Width, r.Height / c.Height);
                dc.DrawRoundedRectangle(card, null, r, 14, 14);
                dc.PushClip(new RectangleGeometry(r, 14, 14));
                dc.DrawImage(c, new Rect(r.X + (r.Width - c.Width * k) / 2, r.Y + (r.Height - c.Height * k) / 2, c.Width * k, c.Height * k));
                dc.Pop();
            }
            Text("SleekHub", 80, 1290 + extra, 20, soft);
        }
        var bmp = new RenderTargetBitmap(W, H + extra, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(v);
        var e = new PngBitmapEncoder();
        e.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(file);
        e.Save(f);
    }
}
