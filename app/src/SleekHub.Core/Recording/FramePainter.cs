namespace SleekHub.Core.Recording;

/// <param name="Cut">What is used of the recorded picture.</param>
/// <param name="Place">Where it goes in the new one.</param>
public sealed record FramePlan(int Width, int Height, (int X, int Y, int W, int H) Cut, (int X, int Y, int W, int H) Place)
{
    public bool Filled => Place == (0, 0, Width, Height);

    /// <param name="shape">"Tall" for phones, "Square", or anything else for the shape it was recorded in.</param>
    /// <param name="whole">Shows the whole picture with a blurred border, instead of cutting its sides off.</param>
    /// <param name="lines">How many lines a wide picture may have. Null keeps them.</param>
    public static FramePlan Of(int width, int height, string shape, bool whole, int? lines)
    {
        static int Even(double v) => Math.Max(2, (int)Math.Round(v / 2) * 2);
        var (rw, rh) = shape switch { "Tall" => (9, 16), "Square" => (1, 1), _ => (width, height) };
        if (shape is not ("Tall" or "Square"))
        {
            var h = Math.Min(height, lines ?? height);
            return new(Even(width * (double)h / height), Even(h), (0, 0, width, height), (0, 0, Even(width * (double)h / height), Even(h)));
        }
        // Phones show 1080 points across. Blowing a small picture up further than that only makes a bigger file.
        var side = Math.Min(lines ?? 1080, Math.Min(width, height) >= 720 ? 1080 : 720);
        var (w, t) = (Even(side), Even(side * (double)rh / rw));
        if (whole)
        {
            var k = Math.Min(w / (double)width, t / (double)height);
            var (pw, ph) = (Math.Min(w, Even(width * k)), Math.Min(t, Even(height * k)));
            return new(w, t, (0, 0, width, height), ((w - pw) / 2, (t - ph) / 2, pw, ph));
        }
        var cut = Math.Min(width / (double)w, height / (double)t);
        var (cw, ch) = (Math.Min(width, (int)Math.Round(w * cut)), Math.Min(height, (int)Math.Round(t * cut)));
        return new(w, t, ((width - cw) / 2, (height - ch) / 2, cw, ch), (0, 0, w, t));
    }
}

/// <summary>Something drawn on top, with its see-through parts already worked into the colours (premultiplied BGRA).</summary>
public sealed record FrameSticker(byte[] Pixels, int X, int Y, int Width, int Height, TimeSpan Until);

/// <summary>Turns one recorded picture after another into the new shape. Works on plain BGRA memory, a row at a time on all processor cores.</summary>
public sealed class FramePainter
{
    private const int SmallW = 48;
    private readonly FramePlan _p;
    private readonly int _smallH;
    private readonly byte[] _small, _other;
    private readonly (int At, int Part)[] _xs, _ys, _bx, _by;

    public FramePainter(FramePlan p)
    {
        _p = p;
        _smallH = Math.Max(2, SmallW * p.Height / p.Width);
        (_small, _other) = (new byte[SmallW * _smallH * 4], new byte[SmallW * _smallH * 4]);
        (_xs, _ys) = (Steps(p.Cut.X, p.Cut.W, p.Place.W), Steps(p.Cut.Y, p.Cut.H, p.Place.H));
        (_bx, _by) = (Steps(0, SmallW, p.Width), Steps(0, _smallH, p.Height));
    }

    /// <summary>For each new point, the old point before it and how far it is on the way to the next, in 256 parts.</summary>
    private static (int, int)[] Steps(int from, int length, int into)
    {
        var l = new (int, int)[into];
        for (var i = 0; i < into; i++)
        {
            var at = Math.Clamp((i + 0.5) * length / into - 0.5, 0, length - 1);
            var n = Math.Min((int)at, Math.Max(0, length - 2));
            l[i] = (from + n, length < 2 ? 0 : (int)Math.Round((at - n) * 256));
        }
        return l;
    }

    /// <param name="stride">Bytes from one line to the next. Negative when the lowest line comes first.</param>
    public unsafe void Paint(ReadOnlySpan<byte> from, int stride, int height, Span<byte> to, IEnumerable<FrameSticker> stickers, TimeSpan at)
    {
        if (from.Length < Math.Abs(stride) * height || to.Length < _p.Width * _p.Height * 4) throw new ArgumentException("The picture is smaller than it says.");
        fixed (byte* f = from) fixed (byte* t = to)
        {
            var (src, dst) = ((nint)(stride < 0 ? f + (long)-stride * (height - 1) : f), (nint)t);
            if (!_p.Filled) Border((byte*)src, stride);
            Parallel.For(0, _p.Height, y =>
            {
                var d = (byte*)dst + (long)y * _p.Width * 4;
                var (px, py, pw, ph) = _p.Place;
                if (!_p.Filled) fixed (byte* s = _small) Row(s + (long)_by[y].At * SmallW * 4, SmallW * 4, _by[y].Part, _bx, d, 0, _p.Width);
                if (y >= py && y < py + ph) Row((byte*)src + (long)_ys[y - py].At * stride, stride, _ys[y - py].Part, _xs, d + px * 4, 0, pw);
            });
        }
        foreach (var s in stickers) if (at < s.Until) Put(s, to);
    }

    private static unsafe void Row(byte* a, int stride, int down, (int At, int Part)[] xs, byte* d, int start, int n)
    {
        var b = down == 0 ? a : a + stride;
        for (var x = start; x < n; x++, d += 4)
        {
            var (at, r) = xs[x];
            byte* p = a + at * 4, q = b + at * 4;
            if (r == 0 && down == 0) { *(uint*)d = *(uint*)p | 0xFF000000; continue; }
            var l = 256 - r;
            for (var c = 0; c < 3; c++)
            {
                var top = r == 0 ? p[c] << 8 : p[c] * l + p[c + 4] * r;
                var low = r == 0 ? q[c] << 8 : q[c] * l + q[c + 4] * r;
                d[c] = (byte)((top * (256 - down) + low * down + 32768) >> 16);
            }
            d[3] = 255;
        }
    }

    /// <summary>A tiny, blurred and darker copy that fills the whole new picture. Blown up again it is soft by itself.</summary>
    private unsafe void Border(byte* src, int stride)
    {
        var k = Math.Min(_p.Cut.W / (double)SmallW, _p.Cut.H / (double)_smallH);
        var (ox, oy) = (_p.Cut.X + (_p.Cut.W - SmallW * k) / 2, _p.Cut.Y + (_p.Cut.H - _smallH * k) / 2);
        for (var y = 0; y < _smallH; y++)
        for (var x = 0; x < SmallW; x++)
        for (var c = 0; c < 3; c++)
        {
            var sum = 0;
            for (var n = 0; n < 16; n++) sum += src[(long)(int)(oy + (y + (n / 4 + 0.5) / 4) * k) * stride + (int)(ox + (x + (n % 4 + 0.5) / 4) * k) * 4 + c];
            _small[(y * SmallW + x) * 4 + c] = (byte)(sum / 16 * 55 / 100);
        }
        for (var n = 0; n < 2; n++) { Smear(_small, _other, 1, 0); Smear(_other, _small, 0, 1); }
    }
    private void Smear(byte[] a, byte[] b, int dx, int dy)
    {
        for (var y = 0; y < _smallH; y++)
        for (var x = 0; x < SmallW; x++)
        for (var c = 0; c < 3; c++)
        {
            var sum = 0;
            for (var n = -2; n <= 2; n++) sum += a[(Math.Clamp(y + n * dy, 0, _smallH - 1) * SmallW + Math.Clamp(x + n * dx, 0, SmallW - 1)) * 4 + c];
            b[(y * SmallW + x) * 4 + c] = (byte)(sum / 5);
        }
    }

    private void Put(FrameSticker s, Span<byte> to)
    {
        for (var y = Math.Max(0, -s.Y); y < s.Height && s.Y + y < _p.Height; y++)
        for (var x = Math.Max(0, -s.X); x < s.Width && s.X + x < _p.Width; x++)
        {
            var i = (y * s.Width + x) * 4;
            int a = s.Pixels[i + 3];
            if (a == 0) continue;
            var d = ((s.Y + y) * _p.Width + s.X + x) * 4;
            for (var c = 0; c < 3; c++) to[d + c] = (byte)Math.Min(255, s.Pixels[i + c] + to[d + c] * (255 - a) / 255);
        }
    }
}
