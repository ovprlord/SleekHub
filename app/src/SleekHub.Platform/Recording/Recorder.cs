using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using SleekHub.Core;
using SleekHub.Core.Recording;
using static SleekHub.Platform.Recording.Native;

namespace SleekHub.Platform.Recording;

/// <param name="MaxHeight">0 keeps the size of the game.</param>
/// <param name="LeaveOut">Files of programs whose sound is never recorded, such as Discord.exe.</param>
/// <param name="Folder">Where the last minutes are kept. Null is memory.</param>
public sealed record ClipOptions(TimeSpan Length, int MaxHeight, int Fps, int Megabits, bool Microphone, bool Programs, IReadOnlyCollection<string> LeaveOut, string? Folder);

/// <summary>
/// Always holds the last seconds of a window or screen, ready to be saved. The graphics card encodes, so a game loses little, and pictures that come too fast are left out
/// rather than waited for.
/// </summary>
public sealed unsafe class Recorder : IDisposable
{
    private sealed class Slot { public nint Texture, Buffer, Sample; public bool Free => Refs(Sample) == 1 && Refs(Buffer) == 2; }
    private readonly ClipOptions _o;
    private readonly IAppLog _log;
    private readonly Func<int, string?> _title;
    private readonly ClipBuffer _buffer;
    private readonly Lock _video = new();
    private readonly List<Slot> _slots = [];
    private readonly ConcurrentDictionary<int, (string Name, string? File)> _names = new();
    private readonly Dictionary<int, (int Track, SoundSource Source)> _programs = [];
    private readonly HashSet<int> _deaf = [];
    private readonly ManualResetEventSlim _stop = new();
    private readonly Thread _thread;
    private nint _device, _context, _manager, _staging;
    private PictureSource? _source;
    private Encoder? _encoder;
    private SoundSource? _mic;
    private Slot? _last;
    private uint _inW, _inH, _outW, _outH;
    private int _way, _track = 2, _sent, _fps;
    private volatile int _made;
    private long _zero, _next, _lastTime, _opened, _run;
    private volatile PictureShape? _shape;
    private volatile bool _closed;

    /// <summary>Why nothing is recorded, in words for the user.</summary>
    public string? Problem { get; private set; }
    public bool OnGraphicsCard { get; private set; }
    public (uint Width, uint Height) Size => (_outW, _outH);
    /// <summary>How many pictures the game has shown since this began, also those that are not kept.</summary>
    public long Shown => _source?.Count ?? 0;
    public int Dropped { get; private set; }
    public TimeSpan Held => _buffer.Held;
    public long Bytes => _buffer.Bytes;
    /// <summary>For tests on a PC without sound.</summary>
    internal void Pretend(int track, string name, long time, ReadOnlySpan<byte> pcm) { _names[track] = (name, null); _buffer.Add(track, time, true, pcm); }
    public bool HasMicrophone => _mic is not null;
    public IReadOnlyList<string> Sounds => [.. _names.Values.Select(n => n.Name).Distinct()];
    /// <summary>The window is gone, or recording failed for good. Raised once, on another thread.</summary>
    public event Action? Ended;

    public static bool Possible => PictureSource.Possible;

    /// <param name="title">A better name for a program than its file has, such as the game's title.</param>
    public Recorder(nint handle, bool screen, ClipOptions o, IAppLog log, Func<int, string?>? title = null) : this(handle, screen, o, log, title, 0) { }
    internal Recorder(nint handle, bool screen, ClipOptions o, IAppLog log, Func<int, string?>? title, int way)
    {
        (_o, _log, _title, _fps, _way) = (o, log, title ?? (_ => null), Math.Clamp(o.Fps, 15, 120), way);
        _buffer = new(o.Length, o.Folder);
        try
        {
            Native.Start();
            (_device, _context) = Gpu();
            _source = new(_device, handle, screen, true, Picture);
            _source.Closed += () => _closed = true;
        }
        catch { Dispose(); throw; }
        _thread = new(Loop) { IsBackground = true, Name = "Clip recorder", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    // ---------- pictures ----------

    private void Picture(nint texture, long time, uint w, uint h)
    {
        lock (_video)
        {
            if (_stop.IsSet || Problem is not null) return;
            (w, h) = (w & ~1u, h & ~1u);
            if (w < 64 || h < 64) return;
            if (_encoder is null || w != _inW || h != _inH)
            {
                // A window that is being resized would ask for a new encoder with every picture.
                if (_encoder is not null && time - _opened < TimeSpan.TicksPerSecond) return;
                Open(w, h, time);
                if (_encoder is null) return;
            }
            var step = TimeSpan.TicksPerSecond / _fps;
            if (time < _next - step / 4) return;
            _next = Math.Max(_next + step, time);
            Send(texture, time);
        }
    }

    private void Send(nint texture, long time)
    {
        if (time <= _lastTime) return;
        var slot = _slots.Find(s => s.Free);
        if (slot is null) { Dropped++; return; } // the encoder is behind: leave one out, never make the game wait
        try
        {
            if (slot.Texture != 0) Copy(_context, slot.Texture, texture, _inW, _inH);
            else
            {
                Copy(_context, _staging, texture, _inW, _inH);
                Read(_context, _staging, Lock(slot.Buffer), (int)_inW, (int)_inH);
                Unlock(slot.Buffer);
            }
            Time(slot.Sample, time - _zero, TimeSpan.TicksPerSecond / _fps);
            _encoder!.Write(slot.Sample);
            (_last, _lastTime) = (slot, time);
            _sent++;
        }
        catch (COMException e) { NextWay(e); }
    }

    private void NextWay(Exception e)
    {
        _log.Error($"Recording, way {_way}", e);
        Close();
        if (++_way > 1) Problem = "Windows has no video encoder that works on this PC.";
    }

    /// <summary>First with everything on the graphics card, then with the encoder that every Windows has.</summary>
    private void Open(uint w, uint h, long time)
    {
        Close();
        _buffer.Clear();
        _shape = null;
        while (_way < 2)
            try
            {
                var gpu = _way == 0;
                uint limit = _o.MaxHeight > 0 ? (uint)_o.MaxHeight : h;
                if (!gpu) { limit = Math.Min(limit, 720); _fps = Math.Min(_fps, 30); }
                var small = Math.Min(1.0, Math.Min((double)limit / h, Math.Min(4096.0 / w, 2304.0 / h)));
                (_inW, _inH, _outW, _outH) = (w, h, (uint)(w * small / 2) * 2, (uint)(h * small / 2) * 2);
                (_zero, _next, _lastTime, _opened, _sent, _made, _last) = (time, time, time - 1, time, 0, 0, null);
                if (gpu && _manager == 0) _manager = GpuManager(_device);
                var run = ++_run;
                _encoder = Encoder.Picture(w, h, _outW, _outH, (uint)_fps, (uint)_o.Megabits * 1_000_000, gpu ? _manager : 0, gpu, (t, d, n) => Made(run, t + time, d, n));
                OnGraphicsCard = _encoder.OnGraphicsCard;
                if (gpu && !OnGraphicsCard)
                {
                    // The processor would have to do it, and at full size a game would feel that.
                    _encoder.Dispose();
                    _encoder = null;
                    _way = 1;
                    continue;
                }
                if (!gpu) _staging = Texture(_device, w, h, true);
                for (var i = 0; i < (gpu ? 8 : 4); i++)
                {
                    var s = new Slot { Texture = gpu ? Texture(_device, w, h, false) : 0 };
                    _slots.Add(s);
                    s.Buffer = gpu ? OfTexture(s.Texture, (int)(w * h * 4)) : Native.Buffer((int)(w * h * 4));
                    s.Sample = Sample(s.Buffer, 0, 0);
                }
                _log.Info($"Recording {w} x {h} as {_outW} x {_outH}, {_fps} a second, {(OnGraphicsCard ? "on the graphics card" : "on the processor")}");
                return;
            }
            catch (Exception e) when (e is COMException or ArgumentException or NotImplementedException or InvalidCastException or NotSupportedException) { NextWay(e); }
    }
    private void Close()
    {
        _run++;
        _encoder?.Dispose();
        _encoder = null;
        foreach (var s in _slots) { Release(ref s.Sample); Release(ref s.Buffer); Release(ref s.Texture); }
        _slots.Clear();
        Release(ref _staging);
        _last = null;
    }

    private void Made(long run, long time, nint data, int size)
    {
        if (run != Interlocked.Read(ref _run)) return;
        var b = ArrayPool<byte>.Shared.Rent(size);
        try
        {
            new ReadOnlySpan<byte>((void*)data, size).CopyTo(b);
            var key = Mp4.IsKey(b, size);
            if (_shape is null)
            {
                if (!key) return;
                var head = Mp4.Heads(b, size);
                if (head is null && _encoder?.Head is { } h) head = Mp4.Heads(h, h.Length);
                if (head is not var (sps, pps)) return;
                _shape = new(_outW, _outH, sps, pps);
            }
            _made++;
            _buffer.Add(0, time, key, b.AsSpan(0, size));
        }
        finally { ArrayPool<byte>.Shared.Return(b); }
    }

    // ---------- sound, and whatever else has to happen now and then ----------

    private void Loop()
    {
        try
        {
            if (_o.Microphone && (_mic = SoundSource.Microphone()) is not null) _names[1] = ("Microphone", null);
            for (var n = 0; !_stop.Wait(50); n++)
            {
                if (_o.Programs && n % 60 == 0) FindPrograms();
                if (_mic is { } m && !m.Drain(1, _buffer)) { m.Dispose(); _mic = null; }
                if (_mic is null && _o.Microphone && n % 200 == 199 && (_mic = SoundSource.Microphone()) is not null) _names[1] = ("Microphone", null);
                foreach (var p in _programs.Values) p.Source.Drain(p.Track, _buffer);
                Still();
                if (!_closed && Problem is null) continue;
                Ended?.Invoke();
                return;
            }
        }
        catch (Exception e) { _log.Error("Recording sound", e); Problem ??= "The sound could not be recorded."; Ended?.Invoke(); } // nothing may escape a thread
    }

    /// <summary>A picture that does not move brings nothing new, but a clip needs one now and then to be as long as it says.</summary>
    private void Still()
    {
        lock (_video)
        {
            if (_encoder is null || _stop.IsSet) return;
            if (_way == 0 && _made == 0 && _sent > 20 && SoundSource.Now() - _opened > 4 * TimeSpan.TicksPerSecond) { NextWay(new TimeoutException("Nothing came out of the encoder")); return; }
            var now = SoundSource.Now();
            if (_last is not { } l || now - _lastTime < TimeSpan.TicksPerSecond / 4) return;
            if (l.Texture != 0) { Send(l.Texture, now); return; }
            if (!l.Free) return;
            try { Time(l.Sample, now - _zero, TimeSpan.TicksPerSecond / _fps); _encoder.Write(l.Sample); _lastTime = now; } catch (COMException e) { NextWay(e); }
        }
    }

    private void FindPrograms()
    {
        foreach (var pid in _programs.Keys.ToList())
            if (ProcessList.ImagePath(pid) is null) { _programs[pid].Source.Dispose(); _programs.Remove(pid); }
        var now = Volumes.Apps().Where(a => a.Active && !_programs.ContainsKey(a.Pid) && !_deaf.Contains(a.Pid) && !_o.LeaveOut.Contains(Path.GetFileName(a.File), StringComparer.OrdinalIgnoreCase)).ToList();
        if (now.Count == 0) return;
        var parents = ProcessList.Parents();
        foreach (var a in now)
        {
            if (_programs.Count >= 8) return;
            // A program is recorded together with those it started, so a part of one that is recorded already would be heard twice.
            var (up, inside) = (a.Pid, false);
            for (var i = 0; i < 20 && parents.TryGetValue(up, out up) && up > 0; i++) inside |= _programs.ContainsKey(up);
            if (inside) continue;
            if (SoundSource.Of(a.Pid) is not { } s) { _deaf.Add(a.Pid); continue; }
            _names[_track] = (_title(a.Pid) ?? NameOf(a.File), Path.GetFileName(a.File));
            _programs[a.Pid] = (_track++, s);
        }
    }
    public static string NameOf(string file)
    {
        try { if (FileVersionInfo.GetVersionInfo(file).FileDescription is { Length: > 1 and < 60 } d) return d.Trim(); } catch (Exception e) when (SafeIo.IsExpected(e)) { }
        return Path.GetFileNameWithoutExtension(file);
    }

    /// <summary>Saves the last seconds. Recording goes on meanwhile.</summary>
    public void Save(string path, TimeSpan length, CancellationToken ct = default)
    {
        using var cut = _buffer.Take(length);
        if (cut is null || _shape is not { } shape) throw new IOException("There is nothing to save yet. Try again in a few seconds.");
        try { ClipFile.Save(path, cut, shape, new Dictionary<int, (string, string?)>(_names), ct); }
        catch (COMException e) { throw new IOException("Windows could not write the clip. " + e.Message, e); }
    }

    public void Dispose()
    {
        _stop.Set();
        _source?.Dispose();
        _source = null;
        if (_thread is { IsAlive: true } && Thread.CurrentThread != _thread) _thread.Join(3000);
        lock (_video) Close();
        foreach (var p in _programs.Values) p.Source.Dispose();
        _programs.Clear();
        _mic?.Dispose();
        _buffer.Dispose();
        Release(ref _manager);
        Release(ref _context);
        Release(ref _device);
    }
}

/// <summary>Finds the window of a game.</summary>
public static unsafe partial class GameWindow
{
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int L, T, R, B; }
    [LibraryImport("user32.dll")] private static partial int EnumWindows(delegate* unmanaged<nint, nint, int> f, nint p);
    [LibraryImport("user32.dll")] private static partial int IsWindowVisible(nint h);
    [LibraryImport("user32.dll")] private static partial int GetWindowRect(nint h, out Rect r);
    [LibraryImport("user32.dll")] private static partial uint GetWindowThreadProcessId(nint h, out int pid);
    [LibraryImport("user32.dll")] private static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] private static partial nint MonitorFromWindow(nint h, uint flags);
    [UnmanagedCallersOnly] private static int Each(nint h, nint list) { if (IsWindowVisible(h) != 0) ((List<nint>)GCHandle.FromIntPtr(list).Target!).Add(h); return 1; }

    /// <summary>The window in front if it is the game's, otherwise its biggest. 0 while it has none.</summary>
    public static nint Find(IReadOnlySet<int> pids)
    {
        if (InFront(pids) is var f && f != 0) return f;
        var l = new List<nint>();
        var g = GCHandle.Alloc(l);
        try { _ = EnumWindows(&Each, GCHandle.ToIntPtr(g)); } finally { g.Free(); }
        return l.Where(h => { _ = GetWindowThreadProcessId(h, out var p); return pids.Contains(p); }).Select(h => (h, Area(h))).Where(x => x.Item2 >= 200 * 200).OrderByDescending(x => x.Item2).Select(x => x.h).FirstOrDefault();
    }
    /// <summary>The window in front if it belongs to one of these programs, otherwise 0.</summary>
    public static nint InFront(IReadOnlySet<int> pids) { var h = GetForegroundWindow(); _ = GetWindowThreadProcessId(h, out var p); return h != 0 && pids.Contains(p) && Area(h) >= 200 * 200 ? h : 0; }
    private static long Area(nint h) => GetWindowRect(h, out var r) != 0 ? (long)(r.R - r.L) * (r.B - r.T) : 0;
    public static nint ScreenOf(nint window) => MonitorFromWindow(window, 2);
    public static (int X, int Y, int Width, int Height)? Place(nint h) => GetWindowRect(h, out var r) != 0 ? (r.L, r.T, r.R - r.L, r.B - r.T) : null;
}
