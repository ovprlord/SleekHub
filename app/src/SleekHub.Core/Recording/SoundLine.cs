using System.Buffers;
using System.Runtime.InteropServices;

namespace SleekHub.Core.Recording;

/// <summary>Puts the pieces of one program's sound where they belong in time. In between it is silent. Always 48000 a second, stereo, 16 bit.</summary>
public sealed class SoundLine
{
    public const int Rate = 48000;
    private readonly List<(long At, int Frames, Piece Piece)> _at = [];
    private int _next;

    public SoundLine(IEnumerable<Piece> pieces, long start)
    {
        long end = long.MinValue / 4;
        foreach (var p in pieces)
        {
            var at = (long)Math.Round((p.Time - start) * (double)Rate / TimeSpan.TicksPerSecond);
            // The clock of a sound card is not quite the clock of the PC. Following each small step would crackle.
            if (Math.Abs(at - end) < Rate * 3 / 100) at = end;
            else if (at < end) at = end;
            _at.Add((at, p.Size / 4, p));
            end = at + p.Size / 4;
        }
    }

    /// <summary>Fills a stretch, which has to follow the one before.</summary>
    public void Read(long from, Span<short> to)
    {
        to.Clear();
        var n = to.Length / 2;
        while (_next < _at.Count && _at[_next].At + _at[_next].Frames <= from) _next++;
        for (var i = _next; i < _at.Count && _at[i].At < from + n; i++)
        {
            var (at, frames, piece) = _at[i];
            var a = Math.Max(at, from);
            var b = Math.Min(at + frames, from + n);
            if (b <= a) continue;
            var buf = ArrayPool<byte>.Shared.Rent(piece.Size);
            piece.Read(buf);
            MemoryMarshal.Cast<byte, short>(buf.AsSpan(0, piece.Size)).Slice((int)(a - at) * 2, (int)(b - a) * 2).CopyTo(to[((int)(a - from) * 2)..]);
            ArrayPool<byte>.Shared.Return(buf);
        }
    }

    public static bool Silent(ReadOnlySpan<short> s) => !s.ContainsAnyExceptInRange((short)-2, (short)2);

    public static void Add(Span<float> mix, ReadOnlySpan<short> s, float level) { for (var i = 0; i < s.Length; i++) mix[i] += s[i] * level; }

    /// <summary>Several loud programs together are more than a sound file can hold. Above three quarters it bends instead of breaking.</summary>
    public static void Limit(ReadOnlySpan<float> mix, Span<short> to)
    {
        const float knee = 24576, room = 32767 - knee;
        for (var i = 0; i < to.Length; i++)
        {
            var (v, a) = (mix[i], Math.Abs(mix[i]));
            to[i] = (short)(a <= knee ? v : MathF.CopySign(knee + room * (1 - 1 / (1 + (a - knee) / room)), v));
        }
    }
}
