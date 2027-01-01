using System.IO;
using System.Media;

namespace SleekHub.App.Services;

public enum BigSound { Move, Accept, Back, Open, Launch }

/// <summary>A few short, quiet sounds for big picture mode. They are worked out here, so there are no sound files.</summary>
public sealed class BigSounds
{
    private const int Rate = 44100;
    private readonly Dictionary<BigSound, SoundPlayer> _made = [];
    private long _last;

    public void Play(BigSound s)
    {
        // Holding a direction would otherwise sound like a rattle.
        if (s == BigSound.Move && Environment.TickCount64 - _last < 70) return;
        _last = Environment.TickCount64;
        try
        {
            if (!_made.TryGetValue(s, out var p))
            {
                p = new SoundPlayer(Make(s switch { BigSound.Move => [(620, 0.045)], BigSound.Accept => [(520, 0.06), (780, 0.1)], BigSound.Open => [(392, 0.16), (523, 0.16), (784, 0.5)], BigSound.Launch => [(330, 0.1), (494, 0.1), (659, 0.1), (988, 0.45)], _ => [(520, 0.06), (390, 0.09)] }, s == BigSound.Move ? 0.05 : 0.08));
                p.Load();
                _made[s] = p;
            }
            p.Play();
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or TimeoutException) { } // a PC without a speaker
    }

    /// <param name="notes">Pitch and length in seconds, one after the other.</param>
    public static MemoryStream Make((double Pitch, double Length)[] notes, double volume)
    {
        var px = new List<short>();
        foreach (var (pitch, length) in notes)
        {
            var n = (int)(length * Rate);
            for (var i = 0; i < n; i++)
            {
                var t = i / (double)Rate;
                var shape = Math.Min(1, i / 120.0) * Math.Pow(1 - i / (double)n, 2); // soft at both ends, or it clicks
                px.Add((short)(32767 * volume * shape * (Math.Sin(2 * Math.PI * pitch * t) + 0.25 * Math.Sin(4 * Math.PI * pitch * t))));
            }
        }
        var m = new MemoryStream();
        using (var w = new BinaryWriter(m, System.Text.Encoding.ASCII, true))
        {
            var bytes = px.Count * 2;
            w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(bytes);
            foreach (var x in px) w.Write(x);
        }
        m.Position = 0;
        return m;
    }
}
