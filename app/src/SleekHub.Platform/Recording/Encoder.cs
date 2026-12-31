using System.Runtime.InteropServices;
using static SleekHub.Platform.Recording.Native;

namespace SleekHub.Platform.Recording;

[ComImport, Guid("8C7B80BF-EE42-4b59-B1DF-55668E1BDCA8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISampleCallback
{
    [PreserveSig] int OnClockStart(long a, long b); [PreserveSig] int OnClockStop(long a); [PreserveSig] int OnClockPause(long a); [PreserveSig] int OnClockRestart(long a); [PreserveSig] int OnClockSetRate(long a, float b);
    [PreserveSig] int OnSetPresentationClock(nint clock);
    [PreserveSig] int OnProcessSample(in Guid major, uint flags, long time, long length, nint data, uint size);
    [PreserveSig] int OnShutdown();
}

/// <summary>Windows' own encoder, on the graphics card where there is one. What it makes is handed over piece by piece instead of going into a file.</summary>
internal sealed unsafe class Encoder : IDisposable
{
    private sealed class Sink(Action<long, nint, int> got) : ISampleCallback
    {
        public int OnClockStart(long a, long b) => 0;
        public int OnClockStop(long a) => 0;
        public int OnClockPause(long a) => 0;
        public int OnClockRestart(long a) => 0;
        public int OnClockSetRate(long a, float b) => 0;
        public int OnSetPresentationClock(nint clock) => 0;
        public int OnShutdown() => 0;
        public int OnProcessSample(in Guid major, uint flags, long time, long length, nint data, uint size) { try { got(time, data, (int)size); return 0; } catch (Exception e) { return e.HResult; } }
    }

    private readonly Sink _sink;
    private nint _writer, _media;

    /// <param name="made">Called on a thread of Windows with the time, the data and its length.</param>
    private Encoder(nint input, nint output, nint tuning, nint manager, bool hardware, bool live, Action<long, nint, int> made)
    {
        Start();
        _sink = new(made);
        nint cb = 0, act = 0, attr = 0;
        try
        {
            cb = Marshal.GetComInterfaceForObject<Sink, ISampleCallback>(_sink);
            Check(MFCreateSampleGrabberSinkActivate(output, cb, out act));
            Set(act, NoClock, 1);
            var iid = new Guid("6ef2a660-47c0-4666-b13d-cbb717f2fa2c");
            nint media;
            Check(((delegate* unmanaged<nint, Guid*, nint*, int>)Fn(act, 33))(act, &iid, &media));
            _media = media;
            attr = Attributes();
            Set(attr, Hardware, hardware ? 1u : 0);
            if (live) { Set(attr, LowLatency, 1); Set(attr, NoThrottle, 1); }
            if (manager != 0) SetObject(attr, Manager, manager);
            Check(MFCreateSinkWriterFromMediaSink(media, attr, out _writer));
            Check(((delegate* unmanaged<nint, uint, nint, nint, int>)Fn(_writer, 4))(_writer, 0, input, tuning));
            Check(((delegate* unmanaged<nint, int>)Fn(_writer, 5))(_writer));
        }
        catch { Dispose(); throw; }
        finally { Release(ref cb); Release(ref act); Release(ref attr); }
    }

    public static Encoder Picture(uint w, uint h, uint outW, uint outH, uint fps, uint bitrate, nint manager, bool hardware, Action<long, nint, int> made)
    {
        Start();
        nint i = 0, o = 0, a = 0;
        try
        {
            i = PictureType(Rgb32, w, h, fps);
            Set(i, Stride, w * 4);
            Set(i, Independent, 1);
            o = PictureType(H264, outW, outH, fps);
            Set(o, Bitrate, bitrate); Set(o, Profile, 100);
            Set(o, Matrix, 1); Set(o, Primaries, 2); Set(o, Transfer, 5); Set(o, Native.Range, 2);
            a = Attributes();
            // A picture that stands on its own every second, so a clip can start there. None that need a later one.
            Set(a, Gop, fps); Set(a, BPictures, 0); Set(a, RateControl, 1); Set(a, MeanRate, bitrate); Set(a, MaxRate, bitrate * 3 / 2);
            return new Encoder(i, o, a, manager, hardware, true, made);
        }
        finally { Release(ref i); Release(ref o); Release(ref a); }
    }

    public const uint SoundBitrate = 160_000;
    public static Encoder Sound(Action<long, nint, int> made)
    {
        Start();
        nint i = 0, o = 0;
        try { i = SoundType(Pcm, 192000, 4); o = SoundType(Aac, SoundBitrate / 8, 1); return new Encoder(i, o, 0, 0, false, false, made); }
        finally { Release(ref i); Release(ref o); }
    }

    /// <summary>Goes through what Windows put together for the encoding, until one part gives an answer.</summary>
    private T? Ask<T>(Func<nint, bool, T?> use) where T : class
    {
        var iid = new Guid("588d72ab-5bc1-496a-8714-b70617141b25"); // IMFSinkWriterEx
        if (Marshal.QueryInterface(_writer, in iid, out var ex) < 0) return null;
        try
        {
            for (uint n = 0; ; n++)
            {
                Guid category; nint t;
                if (((delegate* unmanaged<nint, uint, uint, Guid*, nint*, int>)Fn(ex, 14))(ex, 0, n, &category, &t) < 0) return null;
                try { if (use(t, category == new Guid("f79eac7d-e545-4387-bdee-d647d7bde42a")) is { } r) return r; } finally { Release(ref t); }
            }
        }
        finally { Release(ref ex); }
    }
    /// <summary>Whether the graphics card does the work, and not the processor.</summary>
    public bool OnGraphicsCard => Ask((t, encoder) =>
    {
        nint a = 0;
        if (!encoder || ((delegate* unmanaged<nint, nint*, int>)Fn(t, 8))(t, &a) < 0 || a == 0) return null;
        var hit = Has(a, HardwareUrl) || Has(a, Async); // the encoder that comes with Windows has neither
        Release(ref a);
        return hit ? "yes" : null;
    }) is not null;
    /// <summary>What a player has to know before the first picture, for encoders that do not write it into the picture.</summary>
    public byte[]? Head => Ask((t, encoder) =>
    {
        nint m = 0;
        if (!encoder || ((delegate* unmanaged<nint, uint, nint*, int>)Fn(t, 18))(t, 0, &m) < 0 || m == 0) return null;
        try
        {
            var key = new Guid("3c036de7-3ad0-4c9e-9216-ee6d6ac21cb3");
            uint n;
            if (((delegate* unmanaged<nint, Guid*, uint*, int>)Fn(m, 14))(m, &key, &n) < 0 || n == 0) return null;
            var d = new byte[n];
            fixed (byte* p = d) return ((delegate* unmanaged<nint, Guid*, byte*, uint, uint*, int>)Fn(m, 15))(m, &key, p, n, &n) < 0 ? null : d;
        }
        finally { Release(ref m); }
    });

    public void Write(nint sample) => Check(((delegate* unmanaged<nint, uint, nint, int>)Fn(_writer, 6))(_writer, 0, sample));
    public void Write(ReadOnlySpan<byte> pcm, long time)
    {
        nint b = 0, s = 0;
        try { b = Native.Buffer(pcm); s = Sample(b, time, pcm.Length / 4 * TimeSpan.TicksPerSecond / 48000); Write(s); }
        finally { Release(ref s); Release(ref b); }
    }
    /// <summary>Waits until everything written has come out.</summary>
    public void Finish() => Check(((delegate* unmanaged<nint, int>)Fn(_writer, 11))(_writer));

    public void Dispose()
    {
        Release(ref _writer);
        if (_media != 0) _ = ((delegate* unmanaged<nint, int>)Fn(_media, 11))(_media); // IMFMediaSink.Shutdown
        Release(ref _media);
        GC.KeepAlive(_sink);
    }
}
