using System.Runtime.InteropServices;
using SleekHub.Core;
using SleekHub.Core.Recording;
using static SleekHub.Platform.Recording.Native;

namespace SleekHub.Platform.Recording;

/// <param name="Head">Of the video: what a player has to know before the first picture.</param>
public sealed record PictureShape(uint Width, uint Height, byte[] Sps, byte[] Pps);

/// <summary>Makes a video file from what was recorded, and mixes its sounds anew later. The picture is copied, never encoded again.</summary>
public static unsafe class ClipFile
{
    public const string Everything = "All sounds";
    private const int Step = SoundLine.Rate / 2;

    private sealed class Spool : IDisposable
    {
        private readonly List<byte[]> _made = [];
        private readonly Encoder _e;
        private long _at;
        public Spool() => _e = Encoder.Sound((_, d, n) => { var b = new ReadOnlySpan<byte>((void*)d, n).ToArray(); lock (_made) _made.Add(b); });
        public void Write(ReadOnlySpan<short> pcm) { _e.Write(MemoryMarshal.AsBytes(pcm), _at * TimeSpan.TicksPerSecond / SoundLine.Rate); _at += pcm.Length / 2; }
        public Mp4Track Finish(string name, bool on)
        {
            // Silence at the end pushes out what the encoder still holds back.
            Write(new short[4096]);
            _e.Finish();
            return new() { Video = false, Name = name, On = on, Scale = SoundLine.Rate, Format = Mp4Track.Aac(Encoder.SoundBitrate), LastLength = 1024, Samples = [.. _made.Select((x, i) => new Mp4Sample(i * 1024L, x.Length, true, i))], Load = s => _made[(int)s.Offset] };
        }
        public void Dispose() => _e.Dispose();
    }

    /// <param name="names">What each sound track is of, and the program's file. Tracks with the same name become one.</param>
    public static void Save(string path, ClipBuffer.Cut cut, PictureShape shape, IReadOnlyDictionary<int, (string Name, string? File)> names, CancellationToken ct = default)
    {
        var pictures = cut.Pictures;
        long Time(long t) => (t - cut.Start) * 9 / 1000;
        var video = new Mp4Track
        {
            Video = true, Name = "Video", Scale = 90000, Width = shape.Width, Height = shape.Height, Format = Mp4Track.Avc(shape.Width, shape.Height, shape.Sps, shape.Pps), LastLength = 1500,
            Samples = [.. pictures.Select((p, i) => new Mp4Sample(Time(p.Time), p.Size, p.Key, i))],
            Load = s => { var b = new byte[s.Size]; pictures[(int)s.Offset].Read(b); return Mp4.WithLengths(b, b.Length); },
        };
        var groups = cut.Tracks.Where(names.ContainsKey).GroupBy(t => names[t].Name).Select(g => (g.Key, names[g.First()].File, Lines: g.Select(t => new SoundLine(cut.Sound(t), cut.Start)).ToList())).ToList();
        var total = (cut.End - cut.Start) * SoundLine.Rate / TimeSpan.TicksPerSecond;
        Mp4Track[] sound = [];
        if (groups.Count > 0)
            sound = Mix([.. groups.Select(g => (g.Key, 1.0, (Fill)((from, to) => { var one = new short[to.Length]; foreach (var (i, l) in g.Lines.Index()) if (i == 0) l.Read(from, to); else { l.Read(from, one); for (var n = 0; n < to.Length; n++) to[n] = (short)Math.Clamp(to[n] + one[n], short.MinValue, short.MaxValue); } })))], total, true, ct);
        Put(path, [video, .. sound], [.. groups.Select(g => new ClipSound(g.Key, g.File, 1))], ct);
    }

    private delegate void Fill(long from, Span<short> to);
    /// <returns>The mix of all, followed by each on its own if wanted.</returns>
    private static Mp4Track[] Mix(IReadOnlyList<(string Name, double Level, Fill Fill)> sounds, long total, bool each, CancellationToken ct)
    {
        var all = new Spool();
        var own = each ? sounds.Select(_ => new Spool()).ToArray() : [];
        try
        {
            var (pcm, sum) = (new short[Step * 2], new float[Step * 2]);
            for (long at = 0; at < total; at += Step)
            {
                ct.ThrowIfCancellationRequested();
                var n = (int)Math.Min(Step, total - at) * 2;
                Array.Clear(sum);
                foreach (var (i, s) in sounds.Index())
                {
                    s.Fill(at, pcm.AsSpan(0, n));
                    if (each) own[i].Write(pcm.AsSpan(0, n));
                    if (s.Level > 0) SoundLine.Add(sum.AsSpan(0, n), pcm.AsSpan(0, n), (float)s.Level);
                }
                SoundLine.Limit(sum.AsSpan(0, n), pcm.AsSpan(0, n));
                all.Write(pcm.AsSpan(0, n));
            }
            return [all.Finish(Everything, true), .. own.Select((o, i) => o.Finish(sounds[i].Name, false))];
        }
        finally { all.Dispose(); foreach (var o in own) o.Dispose(); }
    }

    private static void Put(string path, IReadOnlyList<Mp4Track> tracks, IReadOnlyList<ClipSound> sounds, CancellationToken ct)
    {
        var part = path + ".part";
        try
        {
            using (var f = new FileStream(part, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 20)) Mp4.Write(f, tracks, sounds, ct);
            File.Move(part, path, true);
        }
        finally { try { File.Delete(part); } catch (Exception e) when (SafeIo.IsExpected(e)) { } }
    }

    /// <summary>The sounds of a clip that SleekHub recorded. Empty for any other video.</summary>
    public static IReadOnlyList<ClipSound> Sounds(string path)
    {
        try { using var f = File.OpenRead(path); return Mp4.Read(f)?.Sounds ?? []; } catch (Exception e) when (SafeIo.IsExpected(e)) { return []; }
    }

    /// <summary>Mixes the sounds of a clip as wanted.</summary>
    /// <param name="only">Leaves out the separate sounds, so that nobody who gets the file can switch them on again.</param>
    public static void Remix(string path, string dest, IReadOnlyList<double> levels, bool only, CancellationToken ct = default)
    {
        var temp = Directory.CreateTempSubdirectory("sleekhub-");
        var readers = new List<Reader>();
        try
        {
            using var f = File.OpenRead(path);
            var m = Mp4.Read(f) ?? throw new IOException("This clip has no separate sounds.");
            var video = m.Tracks.First(t => t.Video);
            var own = m.Tracks.Where(t => !t.Video).Skip(1).ToList();
            var list = new List<(string, double, Fill)>();
            foreach (var (i, t) in own.Index())
            {
                if (levels[i] <= 0) continue;
                var file = Path.Combine(temp.FullName, $"{i}.mp4");
                using (var o = File.Create(file)) Mp4.Write(o, [new() { Video = false, Name = t.Name, Scale = t.Scale, Format = t.Format, Samples = t.Samples, Load = t.Load, LastLength = t.LastLength }], [], ct);
                var r = new Reader(file);
                readers.Add(r);
                list.Add((t.Name, levels[i], (_, to) => r.Read(to)));
            }
            var mix = Mix(list, (long)(m.Length.TotalSeconds * SoundLine.Rate), false, ct);
            ClipSound[] sounds = only ? [] : [.. m.Sounds.Select((s, i) => s with { Level = levels[i] })];
            var part = dest + ".mix";
            Put(part, [video, .. mix, .. only ? [] : own], sounds, ct);
            f.Dispose();
            File.Move(part, dest, true);
        }
        catch (COMException e) { throw new IOException("Windows could not read the sounds of this clip. " + e.Message, e); }
        finally { foreach (var r in readers) r.Dispose(); try { temp.Delete(true); } catch (Exception e) when (SafeIo.IsExpected(e)) { } }
    }

    /// <summary>Reads the first sound of a file from beginning to end.</summary>
    internal sealed class Reader : IDisposable
    {
        private readonly uint First;
        private nint _r;
        private short[] _have = [];
        private int _from;
        private bool _end;
        public Reader(string file, uint stream = 0xFFFFFFFD)
        {
            First = stream;

            Start();
            Check(MFCreateSourceReaderFromURL(file, 0, out _r));
            Check(((delegate* unmanaged<nint, uint, int, int>)Fn(_r, 4))(_r, 0xFFFFFFFE, 0));
            Check(((delegate* unmanaged<nint, uint, int, int>)Fn(_r, 4))(_r, First, 1));
            var t = SoundType(Pcm, 192000, 4);
            try { Check(((delegate* unmanaged<nint, uint, uint*, nint, int>)Fn(_r, 7))(_r, First, null, t)); } finally { Release(ref t); }
        }
        /// <summary>What Windows would play of a file: for each stream, whether it is on.</summary>
        internal static string Chosen(string file)
        {
            Start();
            nint r = 0;
            Check(MFCreateSourceReaderFromURL(file, 0, out r));
            var l = new List<string>();
            try { for (uint i = 0; ; i++) { int on; if (((delegate* unmanaged<nint, uint, int*, int>)Fn(r, 3))(r, i, &on) < 0) break; l.Add(on != 0 ? "on" : "off"); } } finally { Release(ref r); }
            return string.Join(" ", l);
        }
        public void Read(Span<short> to)
        {
            while (to.Length > 0)
            {
                if (_from == _have.Length && !Next()) { to.Clear(); return; }
                var n = Math.Min(to.Length, _have.Length - _from);
                _have.AsSpan(_from, n).CopyTo(to);
                _from += n;
                to = to[n..];
            }
        }
        private bool Next()
        {
            while (!_end)
            {
                uint stream, flags; long time; nint s = 0, b = 0;
                Check(((delegate* unmanaged<nint, uint, uint, uint*, uint*, long*, nint*, int>)Fn(_r, 9))(_r, First, 0, &stream, &flags, &time, &s));
                _end = (flags & 2) != 0;
                if (s == 0) continue;
                try
                {
                    Check(((delegate* unmanaged<nint, nint*, int>)Fn(s, 41))(s, &b));
                    _have = MemoryMarshal.Cast<byte, short>(Lock(b)).ToArray();
                    Unlock(b);
                }
                finally { Release(ref b); Release(ref s); }
                _from = 0;
                if (_have.Length > 0) return true;
            }
            return false;
        }
        public void Dispose() => Release(ref _r);
    }
}
