using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SleekHub.App.Controls;

/// <summary>Draws a mod list as one picture to share. Always dark, whatever the app looks like.</summary>
public static class ModPicture
{
    private static SolidColorBrush C(uint c) { var b = new SolidColorBrush(Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c)); b.Freeze(); return b; }

    public static void Save(string file, string title, string line, ImageSource? cover, IReadOnlyList<(string Name, ImageSource? Icon)> mods)
    {
        // Many mods need more columns, or the picture gets too tall for a chat to show.
        const int left = 60, top = 200, row = 62;
        var cols = mods.Count <= 24 ? 2 : mods.Count <= 90 ? 3 : mods.Count <= 240 ? 4 : 6;
        const int colW = 330;
        var w = Math.Max(1080, left * 2 + cols * colW);
        var wide = (w - left * 2) / (double)cols;
        var rows = (int)Math.Ceiling(mods.Count / (double)cols);
        var h = top + rows * row + 80;
        var v = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
        using (var dc = v.RenderOpen())
        {
            Brush white = C(0xF2F4F3), soft = C(0x9AA3A0), green = C(0x3ECF8E), card = C(0x1E2224);
            FormattedText T(string s, double size, Brush b, bool bold, double max) => new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI Variable Display, Segoe UI, Inter"), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), size, b, 1)
                { MaxTextWidth = max, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
            void Icon(ImageSource? i, string name, Rect r, double round)
            {
                dc.DrawRoundedRectangle(card, null, r, round, round);
                if (i is null)
                {
                    var t = T(name.FirstOrDefault(char.IsLetterOrDigit) is var c and not '\0' ? char.ToUpper(c, CultureInfo.CurrentCulture).ToString() : "?", r.Height * 0.46, soft, true, r.Width);
                    dc.DrawText(t, new Point(r.X + (r.Width - t.Width) / 2, r.Y + (r.Height - t.Height) / 2));
                    return;
                }
                var k = Math.Max(r.Width / i.Width, r.Height / i.Height);
                dc.PushClip(new RectangleGeometry(r, round, round));
                dc.DrawImage(i, new Rect(r.X + (r.Width - i.Width * k) / 2, r.Y + (r.Height - i.Height * k) / 2, i.Width * k, i.Height * k));
                dc.Pop();
            }
            dc.DrawRectangle(C(0x0E1011), null, new Rect(0, 0, w, h));
            Icon(cover, title, new Rect(left, 56, 104, 104), 18);
            dc.DrawText(T(title, 46, white, true, w - left * 2 - 130), new Point(left + 130, 62));
            dc.DrawText(T(line, 24, green, true, w - left * 2 - 130), new Point(left + 130, 122));
            for (var i = 0; i < mods.Count; i++)
            {
                // Down first, then across: that is how a list by letter is read.
                var (x, y) = (left + i / rows * wide, top + i % rows * row);
                Icon(mods[i].Icon, mods[i].Name, new Rect(x, y, 46, 46), 9);
                var t = T(mods[i].Name, 20, white, false, wide - 46 - 14 - 20);
                dc.DrawText(t, new Point(x + 60, y + (46 - t.Height) / 2));
            }
            dc.DrawText(T("SleekHub", 18, soft, false, 300), new Point(left, h - 48));
        }
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(v);
        var e = new PngBitmapEncoder();
        e.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(file);
        e.Save(f);
    }
}
