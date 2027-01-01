using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using SleekHub.Core.Input;

namespace SleekHub.Platform;

/// <summary>A connected controller of any make.</summary>
public interface IPad : IDisposable
{
    string Id { get; }
    string Name { get; }
    PadKind Kind { get; }
    /// <summary>What is pressed now. Null when it is gone.</summary>
    PadState? Read();
    /// <summary>Sets both motors, from 0 to 1. They keep running until they are set to 0 again.</summary>
    bool Shake(double strong, double light);
}

internal sealed class XboxPad(int index) : IPad
{
    public string Id => "x" + index;
    public string Name => "Xbox controller";
    public PadKind Kind => PadKind.Xbox;
    public PadState? Read() => Controller.Read(index);
    public bool Shake(double strong, double light) => Controller.Shake(index, strong, light);
    public void Dispose() { }
}

/// <summary>All controllers that are connected: Xbox ones through Windows, PlayStation and Nintendo ones directly, VR ones through SteamVR while it runs. One of them counts at a time.</summary>
public sealed class Pads : IDisposable
{
    private List<IPad> _all = [];
    private readonly PadPick _pick = new();
    private DateTime _looked;
    private bool _looking, _gone;
    private int _round;
    public IPad? Now => _pick.Now as IPad;

    /// <summary>Looks for new ones every few seconds, away from the caller's thread: asking about controllers that are not there takes a moment. Call from one thread only.</summary>
    public async Task LookAsync(TimeSpan every)
    {
        if (_looking || DateTime.UtcNow - _looked < every) return;
        (_looking, _looked) = (true, DateTime.UtcNow);
        var (round, have) = (_round, _all.Select(p => p.Id).ToHashSet());
        List<IPad> found = [];
        try { found = await Task.Run(() => Find(have)); }
        finally { _looking = false; }
        if (_gone || round != _round) { foreach (var p in found) p.Dispose(); return; }
        _all.AddRange(found);
    }
    private static List<IPad> Find(HashSet<string> have)
    {
        var l = new List<IPad>();
        for (var i = 0; i < 4; i++) if (!have.Contains("x" + i) && Controller.Read(i) is not null) l.Add(new XboxPad(i));
        l.AddRange(HidPad.Find(have));
        if (!have.Contains(VrPad.Key) && VrPad.Open() is { } vr) l.Add(vr);
        return l;
    }

    public PadState? Read()
    {
        if (_all.Count == 0) return null;
        var now = new List<(object, PadState?)>(_all.Count);
        foreach (var p in _all) now.Add((p, p.Read()));
        for (var i = now.Count - 1; i >= 0; i--) if (now[i].Item2 is null) { _all[i].Dispose(); _all.RemoveAt(i); now.RemoveAt(i); }
        return _pick.Read(now);
    }
    /// <summary>Lets go of all of them, so that a game has them for itself.</summary>
    public void Close()
    {
        _round++;
        foreach (var p in _all) p.Dispose();
        (_all, _looked) = ([], default);
    }
    public void Dispose() { _gone = true; Close(); }
}

/// <summary>A PlayStation or Nintendo controller, read the way Windows hands its reports on. No driver is involved and nothing is installed.</summary>
internal sealed unsafe partial class HidPad : IPad
{
    [LibraryImport("cfgmgr32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int CM_Get_Device_Interface_List_SizeW(out uint length, in Guid kind, nint device, uint flags);
    [LibraryImport("cfgmgr32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int CM_Get_Device_Interface_ListW(in Guid kind, nint device, char* to, uint length, uint flags);
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)] private static partial SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint how, uint flags, nint template);
    [LibraryImport("kernel32.dll", SetLastError = true)] private static partial int ReadFile(SafeFileHandle h, byte* to, int length, nint read, NativeOverlapped* o);
    [LibraryImport("kernel32.dll", SetLastError = true)] private static partial int WriteFile(SafeFileHandle h, byte* from, int length, nint written, NativeOverlapped* o);
    [LibraryImport("kernel32.dll", SetLastError = true)] private static partial int GetOverlappedResult(SafeFileHandle h, NativeOverlapped* o, out int bytes, int wait);
    [LibraryImport("kernel32.dll")] private static partial int CancelIoEx(SafeFileHandle h, NativeOverlapped* o);
    [LibraryImport("kernel32.dll")] private static partial nint CreateEventW(nint security, int manual, int set, nint name);
    [LibraryImport("kernel32.dll")] private static partial int CloseHandle(nint h);
    [LibraryImport("kernel32.dll")] private static partial uint WaitForSingleObject(nint h, uint ms);
    [StructLayout(LayoutKind.Sequential)] private struct Attributes { public int Size; public ushort Vendor, Product, Version; }
    [LibraryImport("hid.dll")] private static partial byte HidD_GetAttributes(SafeFileHandle h, ref Attributes a);
    [LibraryImport("hid.dll")] private static partial byte HidD_GetPreparsedData(SafeFileHandle h, out nint data);
    [LibraryImport("hid.dll")] private static partial byte HidD_FreePreparsedData(nint data);
    [LibraryImport("hid.dll")] private static partial int HidP_GetCaps(nint data, ushort* caps);
    [LibraryImport("hid.dll")] private static partial byte HidD_SetNumInputBuffers(SafeFileHandle h, uint count);
    private static readonly Guid Hid = new("4D1E55B2-F16F-11CF-88CB-001111000030");
    private const int Pending = 997;

    private readonly SafeFileHandle _h;
    private readonly ushort _vendor, _product;
    private readonly bool _wire;
    private readonly int _in, _out;
    private byte* _buffer;
    private NativeOverlapped* _o;
    private bool _reading, _dead;
    private PadState _last;
    public string Id { get; }
    public string Name { get; }
    public PadKind Kind { get; }

    public static List<IPad> Find(HashSet<string> have)
    {
        var l = new List<IPad>();
        try
        {
            if (CM_Get_Device_Interface_List_SizeW(out var n, Hid, 0, 0) != 0 || n < 2) return l;
            var all = new char[n];
            fixed (char* p = all) if (CM_Get_Device_Interface_ListW(Hid, 0, p, n, 0) != 0) return l;
            foreach (var path in new string(all).Split('\0', StringSplitOptions.RemoveEmptyEntries))
                // Only these two makers are opened at all. Keyboards and everything else are left alone.
                if ((path.Contains("054c", StringComparison.OrdinalIgnoreCase) || path.Contains("057e", StringComparison.OrdinalIgnoreCase)) && !have.Contains(path) && Open(path) is { } pad) l.Add(pad);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
        return l;
    }

    private static HidPad? Open(string path)
    {
        const uint read = 0x80000000, write = 0x40000000, overlapped = 0x40000000;
        var h = CreateFileW(path, read | write, 3, 0, 3, overlapped, 0);
        if (h.IsInvalid) h = CreateFileW(path, read, 3, 0, 3, overlapped, 0);
        if (h.IsInvalid) return null;
        var a = new Attributes { Size = sizeof(Attributes) };
        if (HidD_GetAttributes(h, ref a) != 0 && PadReports.Name(a.Vendor, a.Product) is { } name && HidD_GetPreparsedData(h, out var data) != 0)
        {
            var caps = stackalloc ushort[64]; // use, page, longest report in, out
            var ok = HidP_GetCaps(data, caps) >= 0;
            HidD_FreePreparsedData(data);
            if (ok && caps[1] == 1 && caps[0] is 4 or 5 && caps[2] is >= 10 and <= 1024) return new HidPad(path, name, h, a.Vendor, a.Product, caps[2], caps[3]);
        }
        h.Dispose();
        return null;
    }

    private HidPad(string path, string name, SafeFileHandle h, ushort vendor, ushort product, int input, int output)
    {
        (Id, Name, Kind, _h, _vendor, _product, _in, _out) = (path, name, PadReports.Kind(vendor), h, vendor, product, input, output);
        // The number is Windows' own for Bluetooth; the wireless adapter of Sony counts as a cable.
        _wire = !path.Contains("00001124-0000-1000-8000-00805f9b34fb", StringComparison.OrdinalIgnoreCase);
        HidD_SetNumInputBuffers(h, 2); // or old presses would be waiting
        _buffer = (byte*)NativeMemory.AllocZeroed((nuint)input);
        _o = (NativeOverlapped*)NativeMemory.AllocZeroed((nuint)sizeof(NativeOverlapped));
        _o->EventHandle = CreateEventW(0, 1, 0, 0);
        if (vendor != PadReports.Nintendo || !_wire) return;
        // With a cable these say nothing until they are asked to, in the way the console asks them.
        foreach (var b in new byte[][] { [0x80, 2], [0x80, 3], [0x80, 2], [0x80, 4], [1, 0, 0, 1, 0x40, 0x40, 0, 1, 0x40, 0x40, 3, 0x30] }) { Write(b); Thread.Sleep(30); }
    }

    private bool Write(byte[] what)
    {
        var all = new byte[Math.Max(_out, what.Length)];
        what.CopyTo(all, 0);
        var o = (NativeOverlapped*)NativeMemory.AllocZeroed((nuint)sizeof(NativeOverlapped));
        o->EventHandle = CreateEventW(0, 1, 0, 0);
        try
        {
            fixed (byte* p = all)
            {
                if (WriteFile(_h, p, all.Length, 0, o) == 0)
                {
                    if (Marshal.GetLastPInvokeError() != Pending) return false;
                    if (WaitForSingleObject(o->EventHandle, 250) != 0) CancelIoEx(_h, o);
                }
                return GetOverlappedResult(_h, o, out _, 1) != 0; // the memory must stay until Windows is done with it
            }
        }
        finally { CloseHandle(o->EventHandle); NativeMemory.Free(o); }
    }

    public PadState? Read()
    {
        if (_dead) return null;
        for (var i = 0; i < 4; i++)
        {
            if (!_reading)
            {
                if (ReadFile(_h, _buffer, _in, 0, _o) == 0 && Marshal.GetLastPInvokeError() != Pending) { _dead = true; return null; }
                _reading = true;
            }
            if (GetOverlappedResult(_h, _o, out var n, 0) == 0)
            {
                if (Marshal.GetLastPInvokeError() == 996) break; // nothing new: it is as it was
                _reading = false; _dead = true;
                return null;
            }
            _reading = false;
            if (PadReports.Read(_vendor, _product, _wire, new ReadOnlySpan<byte>(_buffer, Math.Min(n, _in))) is not { } s) continue;
            var pressed = s.Buttons != _last.Buttons;
            _last = s;
            if (pressed) break; // a quick press and its end can be waiting together, and both have to be seen
        }
        return _last;
    }

    /// <summary>Only PlayStation controllers on a cable. Over Bluetooth it would switch them to another way of speaking, which confuses games.</summary>
    public bool Shake(double strong, double light)
    {
        if (_dead || Kind != PadKind.PlayStation || !_wire) return false;
        static byte B(double v) => (byte)(Math.Clamp(v, 0, 1) * 255);
        var ps5 = Name.StartsWith("DualSense", StringComparison.Ordinal);
        return Write(ps5 ? [2, 3, 0, B(light), B(strong)] : [5, 1, 0, 0, B(light), B(strong)]);
    }

    public void Dispose()
    {
        if (_o is null) return;
        if (!_dead && _vendor == PadReports.Nintendo && _wire) Write([0x80, 5]);
        if (_reading) { CancelIoEx(_h, _o); GetOverlappedResult(_h, _o, out _, 1); }
        _h.Dispose();
        CloseHandle(_o->EventHandle);
        NativeMemory.Free(_o); NativeMemory.Free(_buffer);
        _o = null; _buffer = null;
        (_dead, _reading) = (true, false);
    }
}

/// <summary>VR controllers, asked from SteamVR while it runs. SleekHub never starts it, and lets go when it closes.</summary>
internal sealed unsafe class VrPad : IPad
{
    public const string Key = "vr";
    private const string Interface = "FnTable:IVRSystem_022";
    private readonly nint _lib;
    private readonly nint* _f;
    private readonly Dictionary<uint, string> _models = [];
    private static DateTime _wait;
    private bool _dead, _quit;
    public string Id => Key;
    public string Name => "VR controllers";
    public PadKind Kind { get; private set; } = PadKind.Vr;

    public static VrPad? Open()
    {
        if (DateTime.UtcNow < _wait) return null;
        string? dir = null;
        foreach (var p in Process.GetProcessesByName("vrserver"))
            using (p) try { dir ??= Path.GetDirectoryName(p.MainModule?.FileName); } catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        if (dir is null) return null;
        _wait = DateTime.UtcNow.AddSeconds(20); // if it does not work out now, it will not a moment later
        if (!NativeLibrary.TryLoad(Path.Combine(dir, "openvr_api.dll"), out var lib)) return null;
        try
        {
            if (NativeLibrary.TryGetExport(lib, "VR_InitInternal2", out var init) && NativeLibrary.TryGetExport(lib, "VR_GetGenericInterface", out var get) && NativeLibrary.TryGetExport(lib, "VR_ShutdownInternal", out var end))
            {
                int error = 0;
                byte none = 0;
                ((delegate* unmanaged[Cdecl]<int*, int, byte*, uint>)init)(&error, 3 /* in the background, which never starts SteamVR */, &none);
                if (error == 0)
                {
                    fixed (byte* name = System.Text.Encoding.ASCII.GetBytes(Interface + "\0"))
                    {
                        var table = ((delegate* unmanaged[Cdecl]<byte*, int*, nint>)get)(name, &error);
                        if (table != 0 && error == 0) return new VrPad(lib, (nint*)table);
                    }
                    ((delegate* unmanaged[Cdecl]<void>)end)();
                }
            }
        }
        catch (SEHException) { }
        NativeLibrary.Free(lib);
        return null;
    }
    private VrPad(nint lib, nint* table) { _lib = lib; _f = table; }

    private string Model(uint device)
    {
        if (_models.TryGetValue(device, out var m)) return m;
        var to = stackalloc byte[128];
        int error = 0;
        ((delegate* unmanaged[Stdcall]<uint, int, byte*, uint, int*, uint>)_f[27])(device, 7000, to, 128, &error);
        return _models[device] = error == 0 ? Marshal.PtrToStringUTF8((nint)to) ?? "" : "";
    }
    private PadReports.VrHand? Hand(int role)
    {
        var d = ((delegate* unmanaged[Stdcall]<int, uint>)_f[17])(role);
        if (d >= 64) return null;
        // Packet number, pressed, touched, then five pairs of axes.
        var s = stackalloc byte[64];
        if (((delegate* unmanaged[Stdcall]<uint, byte*, uint, byte>)_f[33])(d, s, 64) == 0) return null;
        var axes = (float*)(s + 24);
        return new(Model(d), *(ulong*)(s + 8), axes[0], axes[1], axes[6], axes[7]);
    }

    public PadState? Read()
    {
        if (_dead) return null;
        var e = stackalloc byte[256];
        while (((delegate* unmanaged[Stdcall]<byte*, uint, byte>)_f[29])(e, 64) != 0)
            if (*(uint*)e == 700) { ((delegate* unmanaged[Stdcall]<void>)_f[43])(); _wait = DateTime.UtcNow.AddSeconds(60); _dead = _quit = true; return null; } // SteamVR closes
        var (left, right) = (Hand(1), Hand(2));
        if ((right ?? left) is { } h) Kind = PadReports.KindOf(h);
        return PadReports.Vr(left, right);
    }
    public bool Shake(double strong, double light) => false;
    public void Dispose()
    {
        _dead = true;
        if (NativeLibrary.TryGetExport(_lib, "VR_ShutdownInternal", out var end)) ((delegate* unmanaged[Cdecl]<void>)end)();
        NativeLibrary.Free(_lib);
        if (!_quit) _wait = default; // it worked, so it can be opened again at once
    }
}
