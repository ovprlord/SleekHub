using System.Runtime.InteropServices;
using SleekHub.Core;
using SleekHub.Core.Games;
using SleekHub.Core.Recording;
using static SleekHub.Platform.Recording.Native;

namespace SleekHub.Platform.Recording;

/// <summary>Writes a part of a video in another shape and with text on it. Windows reads and encodes; every picture in between is painted anew. The original is only read.</summary>
public static unsafe class VideoEdit
{
    private const uint Picture = 0xFFFFFFFC;
    private static readonly Guid Processing = new("0f81da2c-b537-4672-a8b2-a681b17307a3");

    /// <param name="frame">The new shape, worked out for the size of the source.</param>
    /// <param name="sound">Whether the source has any.</param>
    /// <param name="bitrate">For the picture.</param>
    /// <param name="half">Leaves out every second picture of a video with more than 40 a second.</param>
    public static void Write(string source, string dest, TimeSpan start, TimeSpan end, FramePlan frame, IReadOnlyList<FrameSticker> stickers, bool sound, uint bitrate, bool half, IProgress<double>? progress, CancellationToken ct)
    {
        var part = dest + ".part.mp4";
        nint reader = 0, writer = 0, a = 0, t = 0;
        ClipFile.Reader? pcm = null;
        try
        {
            Start();
            a = Attributes();
            Set(a, Processing, 1);
            Check(MFCreateSourceReaderFromURL(source, a, out reader));
            Release(ref a);
            Check(((delegate* unmanaged<nint, uint, int, int>)Fn(reader, 4))(reader, 0xFFFFFFFE, 0));
            Check(((delegate* unmanaged<nint, uint, int, int>)Fn(reader, 4))(reader, Picture, 1));
            Check(MFCreateMediaType(out t));
            Set(t, Major, Video); Set(t, Sub, Rgb32);
            Check(((delegate* unmanaged<nint, uint, uint*, nint, int>)Fn(reader, 7))(reader, Picture, null, t));
            Release(ref t);
            var (w, h, stride, num, den) = Shape(reader);
            if (start > TimeSpan.Zero)
            {
                var none = Guid.Empty;
                var to = stackalloc long[3];
                (to[0], to[1], to[2]) = (20 /* VT_I8 */, start.Ticks, 0);
                Check(((delegate* unmanaged<nint, Guid*, long*, int>)Fn(reader, 8))(reader, &none, to));
            }

            var skip = half && num > 40L * den ? 2u : 1u;
            Check(MFCreateSinkWriterFromURL(part, 0, 0, out writer));
            var video = Stream(writer, () => { var o = PictureType(H264, (uint)frame.Width, (uint)frame.Height, 30); Set(o, FrameRate, num, den * skip); Set(o, Bitrate, bitrate); Set(o, Profile, 100); return o; },
                () => { var i = PictureType(Rgb32, (uint)frame.Width, (uint)frame.Height, 30); Set(i, FrameRate, num, den * skip); Set(i, Stride, (uint)frame.Width * 4); Set(i, Independent, 1); return i; });
            uint audio = 0;
            if (sound)
            {
                pcm = new ClipFile.Reader(source);
                audio = Stream(writer, () => SoundType(Aac, Encoder.SoundBitrate / 8, 1), () => SoundType(Pcm, 192000, 4));
            }
            Check(((delegate* unmanaged<nint, int>)Fn(writer, 5))(writer));

            var painter = new FramePainter(frame);
            var made = new byte[frame.Width * frame.Height * 4];
            var step = TimeSpan.TicksPerSecond * den * skip / Math.Max(1, num);
            long heard = 0, next = 0;
            var total = (end - start).Ticks;
            var samples = new short[4800 * 2];
            if (pcm is not null) for (var left = (long)(start.TotalSeconds * SoundLine.Rate) * 2; left > 0; left -= samples.Length) pcm.Read(samples.AsSpan(0, (int)Math.Min(samples.Length, left)));
            void Hear(long until)
            {
                while (pcm is not null && heard * TimeSpan.TicksPerSecond / SoundLine.Rate < until)
                {
                    pcm.Read(samples);
                    nint b = 0, s = 0;
                    try { b = Native.Buffer(MemoryMarshal.AsBytes(samples.AsSpan())); s = Sample(b, heard * TimeSpan.TicksPerSecond / SoundLine.Rate, samples.Length / 2 * TimeSpan.TicksPerSecond / SoundLine.Rate); Put(writer, audio, s); }
                    finally { Release(ref s); Release(ref b); }
                    heard += samples.Length / 2;
                }
            }
            for (var over = false; !over;)
            {
                ct.ThrowIfCancellationRequested();
                uint stream, flags; long time; nint s = 0, b = 0;
                Check(((delegate* unmanaged<nint, uint, uint, uint*, uint*, long*, nint*, int>)Fn(reader, 9))(reader, Picture, 0, &stream, &flags, &time, &s));
                over = (flags & 2) != 0;
                if ((flags & 0x20) != 0) (w, h, stride, _, _) = Shape(reader); // the stream says its size anew
                if (s == 0) continue;
                try
                {
                    var at = time - start.Ticks;
                    if (at >= total) break;
                    // A search lands on a picture that stands on its own, which is often a little early.
                    if (at < -step / 2 || at + step / 4 < next) continue;
                    at = Math.Max(0, at);
                    next = at + step;
                    Check(((delegate* unmanaged<nint, nint*, int>)Fn(s, 41))(s, &b));
                    var px = Lock(b);
                    try { painter.Paint(px, stride, h, made, stickers, TimeSpan.FromTicks(at)); } finally { Unlock(b); }
                    nint nb = 0, ns = 0;
                    try { nb = Native.Buffer(made); ns = Sample(nb, at, step); Put(writer, video, ns); } finally { Release(ref ns); Release(ref nb); }
                    Hear(Math.Min(total, at + step));
                    progress?.Report(Math.Min(100, 100.0 * at / total));
                }
                finally { Release(ref b); Release(ref s); }
            }
            if (next == 0) throw new IOException("There is no picture in this part of the video.");
            Hear(Math.Min(total, next));
            Check(((delegate* unmanaged<nint, int>)Fn(writer, 11))(writer));
            Release(ref writer);
            File.Move(part, dest, false);
            progress?.Report(100);
        }
        catch (COMException e) { throw new IOException("Windows could not convert this video. " + e.Message, e); }
        finally
        {
            pcm?.Dispose();
            Release(ref writer); Release(ref reader); Release(ref a); Release(ref t);
            try { File.Delete(part); } catch (Exception e) when (SafeIo.IsExpected(e)) { }
        }
    }

    private static uint Stream(nint writer, Func<nint> output, Func<nint> input)
    {
        nint o = 0, i = 0;
        try
        {
            o = output(); i = input();
            uint n;
            Check(((delegate* unmanaged<nint, nint, uint*, int>)Fn(writer, 3))(writer, o, &n));
            Check(((delegate* unmanaged<nint, uint, nint, nint, int>)Fn(writer, 4))(writer, n, i, 0));
            return n;
        }
        finally { Release(ref o); Release(ref i); }
    }
    private static void Put(nint writer, uint stream, nint sample) => Check(((delegate* unmanaged<nint, uint, nint, int>)Fn(writer, 6))(writer, stream, sample));

    private static ulong Two(nint t, Guid k, ulong or) { ulong v; return ((delegate* unmanaged<nint, Guid*, ulong*, int>)Fn(t, 8))(t, &k, &v) < 0 ? or : v; }
    private static (int W, int H, int Stride, uint Num, uint Den) Shape(nint reader)
    {
        nint t;
        Check(((delegate* unmanaged<nint, uint, nint*, int>)Fn(reader, 6))(reader, Picture, &t));
        try
        {
            var size = Two(t, FrameSize, 0);
            var rate = Two(t, FrameRate, 30UL << 32 | 1);
            var (w, h) = ((int)(size >> 32), (int)(uint)size);
            if (w <= 0 || h <= 0) throw new IOException("Windows cannot read this video.");
            var k = Stride; uint s;
            // Without a word about it, the reader gives the top line first. The test with the striped picture holds this.
            var stride = ((delegate* unmanaged<nint, Guid*, uint*, int>)Fn(t, 7))(t, &k, &s) < 0 || s == 0 ? w * 4 : (int)s;
            var (num, den) = ((uint)(rate >> 32), (uint)rate);
            return (w, h, stride, num == 0 ? 30 : num, den == 0 ? 1 : den);
        }
        finally { Release(ref t); }
    }
}
