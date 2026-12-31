using System.Runtime.InteropServices;
using SleekHub.Core.Recording;
using static SleekHub.Platform.Recording.Native;

namespace SleekHub.Platform.Recording;

/// <summary>
/// The sound of the microphone, or of one program and nothing else. The second is what Windows calls process loopback: a documented way that needs no virtual cable,
/// changes nothing in the program and leaves what the user hears as it is.
/// </summary>
internal sealed unsafe partial class SoundSource : IDisposable
{
    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivated { [PreserveSig] int ActivateCompleted(nint operation); }
    [ComImport, Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAnyThread;
    private sealed class Waiter : IActivated, IAnyThread
    {
        public readonly ManualResetEventSlim Done = new();
        public nint Client;
        public int Result = -1;
        public int ActivateCompleted(nint op)
        {
            int r; nint c;
            var hr = ((delegate* unmanaged<nint, int*, nint*, int>)Fn(op, 3))(op, &r, &c);
            (Result, Client) = (hr < 0 ? hr : r, hr < 0 ? 0 : c);
            Done.Set();
            return 0;
        }
    }
    [LibraryImport("mmdevapi.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int ActivateAudioInterfaceAsync(string path, in Guid iid, nint parameters, nint handler, out nint operation);
    [LibraryImport("kernel32.dll")] private static partial nint CreateEventW(nint a, int manual, int set, nint name);
    [LibraryImport("kernel32.dll")] private static partial int CloseHandle(nint h);
    [StructLayout(LayoutKind.Sequential)] private struct Loopback { public int Type, Pid, Mode; }
    [StructLayout(LayoutKind.Sequential)] private struct Blob { public ushort Kind; public ushort A, B, C; public uint Size; public nint Data; }
    [StructLayout(LayoutKind.Sequential, Pack = 2)] private struct Format { public ushort Tag, Channels; public uint Rate, PerSecond; public ushort Block, Bits, Extra; }

    private static readonly Guid Client = new("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
    private nint _client, _capture, _event;
    private readonly bool _program;

    /// <summary>The usual microphone, or null without one or without permission.</summary>
    public static SoundSource? Microphone() => Volumes.Default(true, Client) is var c && c != 0 ? Open(c, false) : null;

    public static SoundSource? Of(int pid)
    {
        var l = new Loopback { Type = 1, Pid = pid, Mode = 0 /* with the programs it started */ };
        var v = new Blob { Kind = 65 /* a blob */, Size = (uint)sizeof(Loopback), Data = (nint)(&l) };
        var w = new Waiter();
        nint cb = 0, op = 0;
        try
        {
            cb = Marshal.GetComInterfaceForObject<Waiter, IActivated>(w);
            if (ActivateAudioInterfaceAsync("VAD\\Process_Loopback", Client, (nint)(&v), cb, out op) < 0 || !w.Done.Wait(3000) || w.Result < 0 || w.Client == 0) return null;
            return Open(w.Client, true);
        }
        finally { Release(ref op); Release(ref cb); GC.KeepAlive(w); }
    }

    private static SoundSource? Open(nint client, bool program)
    {
        var s = new SoundSource(client, program);
        if (s._capture != 0) return s;
        s.Dispose();
        return null;
    }
    private SoundSource(nint client, bool program)
    {
        (_client, _program) = (client, program);
        var f = new Format { Tag = 1, Channels = 2, Rate = 48000, PerSecond = 192000, Block = 4, Bits = 16 };
        // Windows turns whatever the device uses into 48000 a second. A buffer of one second means that nobody has to hurry.
        var flags = 0x80000000u | (program ? 0x20000u | 0x40000u : 0x08000000u);
        if (((delegate* unmanaged<nint, int, uint, long, long, Format*, nint, int>)Fn(client, 3))(client, 0, flags, 10_000_000, 0, &f, 0) < 0) return;
        if (program)
        {
            _event = CreateEventW(0, 0, 0, 0);
            if (((delegate* unmanaged<nint, nint, int>)Fn(client, 13))(client, _event) < 0) return;
        }
        var iid = new Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317");
        nint c;
        if (((delegate* unmanaged<nint, Guid*, nint*, int>)Fn(client, 14))(client, &iid, &c) < 0) return;
        if (((delegate* unmanaged<nint, int>)Fn(client, 10))(client) < 0) { Release(ref c); return; }
        _capture = c;
    }

    /// <summary>Hands over all that came in since the last time. Silence is left out.</summary>
    /// <returns>False once the microphone was pulled out.</returns>
    public bool Drain(int track, ClipBuffer to)
    {
        while (true)
        {
            uint next;
            if (((delegate* unmanaged<nint, uint*, int>)Fn(_capture, 5))(_capture, &next) < 0) return false;
            if (next == 0) return true;
            byte* d; uint frames, flags; ulong place, at;
            var hr = ((delegate* unmanaged<nint, byte**, uint*, uint*, ulong*, ulong*, int>)Fn(_capture, 3))(_capture, &d, &frames, &flags, &place, &at);
            if (hr < 0) return false;
            if (hr == 0 && frames > 0)
            {
                var pcm = new ReadOnlySpan<byte>(d, (int)frames * 4);
                var now = Now();
                var time = (long)at;
                // Not every version of Windows says when a program's sound was made. It is at most a moment old then.
                if (at == 0 || (flags & 4) != 0 || Math.Abs(now - time) > 2 * TimeSpan.TicksPerSecond) time = now - frames * TimeSpan.TicksPerSecond / 48000;
                if ((flags & 2) == 0 && !SoundLine.Silent(MemoryMarshal.Cast<byte, short>(pcm))) to.Add(track, time, true, pcm);
            }
            _ = ((delegate* unmanaged<nint, uint, int>)Fn(_capture, 4))(_capture, frames);
        }
    }
    /// <summary>The clock that pictures and sound share, in 100 nanoseconds.</summary>
    public static long Now() => (long)(System.Diagnostics.Stopwatch.GetTimestamp() * (10_000_000.0 / System.Diagnostics.Stopwatch.Frequency));

    public void Dispose()
    {
        if (_client != 0 && _capture != 0) _ = ((delegate* unmanaged<nint, int>)Fn(_client, 11))(_client);
        Release(ref _capture);
        Release(ref _client);
        if (Interlocked.Exchange(ref _event, 0) is var e && e != 0) _ = CloseHandle(e);
    }
}
