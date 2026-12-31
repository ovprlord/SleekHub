using System.Runtime.InteropServices;

namespace SleekHub.Platform;

/// <param name="File">The program's file with its whole path, or its name when Windows does not tell the path.</param>
/// <param name="Percent">0 to 100, as in Windows' volume mixer.</param>
public sealed record MixerApp(int Pid, string File, int Percent, bool Muted, bool Active);

/// <summary>Windows' own volume mixer: how loud the PC is, and how loud each program on it. The same documented interface the mixer in Settings uses.</summary>
public static class Volumes
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] private class DeviceEnumerator;
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int state, out IDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
    }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDeviceCollection { [PreserveSig] int GetCount(out int n); [PreserveSig] int Item(int i, out IDevice d); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice { [PreserveSig] int Activate(in Guid iid, int context, nint p, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISessionManager { [PreserveSig] int A(); [PreserveSig] int B(); [PreserveSig] int GetSessionEnumerator(out ISessionEnumerator e); }
    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISessionEnumerator { [PreserveSig] int GetCount(out int n); [PreserveSig] int GetSession(int i, out ISession s); }
    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISession
    {
        [PreserveSig] int GetState(out int state); [PreserveSig] int GetDisplayName(out nint s); [PreserveSig] int SetDisplayName(nint s, nint c); [PreserveSig] int GetIconPath(out nint s); [PreserveSig] int SetIconPath(nint s, nint c);
        [PreserveSig] int GetGroupingParam(out Guid g); [PreserveSig] int SetGroupingParam(in Guid g, nint c); [PreserveSig] int Register(nint n); [PreserveSig] int Unregister(nint n);
        [PreserveSig] int GetSessionIdentifier(out nint s); [PreserveSig] int GetSessionInstanceIdentifier(out nint s); [PreserveSig] int GetProcessId(out int pid); [PreserveSig] int IsSystemSounds();
    }
    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISimpleVolume { [PreserveSig] int Set(float v, nint c); [PreserveSig] int Get(out float v); [PreserveSig] int SetMute(int on, nint c); [PreserveSig] int GetMute(out int on); }
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEndpointVolume
    {
        [PreserveSig] int A(nint n); [PreserveSig] int B(nint n); [PreserveSig] int GetChannelCount(out int n); [PreserveSig] int SetDb(float v, nint c); [PreserveSig] int Set(float v, nint c); [PreserveSig] int GetDb(out float v); [PreserveSig] int Get(out float v);
    }

    /// <summary>Goes through every program on every output that is switched on, since a game and its voice chat can use different ones.</summary>
    private static void Each(Action<ISession, int> use)
    {
        IDeviceEnumerator? all = null;
        try
        {
            all = (IDeviceEnumerator)new DeviceEnumerator();
            if (all.EnumAudioEndpoints(0 /* playing */, 1 /* active */, out var devices) != 0) return;
            _ = devices.GetCount(out var n);
            for (var i = 0; i < n; i++)
            {
                if (devices.Item(i, out var d) != 0) continue;
                if (d.Activate(typeof(ISessionManager).GUID, 23, 0, out var o) == 0 && ((ISessionManager)o).GetSessionEnumerator(out var e) == 0)
                {
                    _ = e.GetCount(out var m);
                    for (var j = 0; j < m; j++)
                    {
                        if (e.GetSession(j, out var s) != 0) continue;
                        if (s.IsSystemSounds() != 0 && s.GetProcessId(out var pid) >= 0 && pid > 0 && s.GetState(out var state) == 0 && state != 2 /* over */) use(s, pid);
                        Marshal.ReleaseComObject(s);
                    }
                    Marshal.ReleaseComObject(e);
                    Marshal.ReleaseComObject(o);
                }
                Marshal.ReleaseComObject(d);
            }
            Marshal.ReleaseComObject(devices);
        }
        catch (Exception e) when (e is COMException or InvalidCastException or UnauthorizedAccessException) { } // no sound at all, or a device was pulled out this moment
        finally { if (all is not null) Marshal.ReleaseComObject(all); }
    }

    /// <summary>Programs that have a place in the mixer now. Empty on a PC without sound.</summary>
    public static IReadOnlyList<MixerApp> Apps()
    {
        var l = new List<MixerApp>();
        Each((s, pid) =>
        {
            if (ProcessList.ImagePath(pid) is not { } file || s is not ISimpleVolume v || v.Get(out var p) != 0) return;
            _ = v.GetMute(out var mute);
            _ = s.GetState(out var state);
            l.Add(new(pid, file, (int)Math.Round(p * 100), mute != 0, state == 1));
        });
        return [.. l.GroupBy(x => x.Pid).Select(g => g.First() with { Active = g.Any(x => x.Active) })];
    }

    /// <returns>Whether a program with this number was there.</returns>
    public static bool Set(int pid, int percent)
    {
        var done = false;
        Each((s, p) => { if (p == pid && s is ISimpleVolume v && v.Set(Math.Clamp(percent, 0, 100) / 100f, 0) == 0) done = true; });
        return done;
    }

    private static T? Master<T>(Func<IEndpointVolume, T?> use) where T : struct
    {
        try
        {
            var all = (IDeviceEnumerator)new DeviceEnumerator();
            try
            {
                if (all.GetDefaultAudioEndpoint(0, 1, out var d) != 0) return null;
                if (d.Activate(typeof(IEndpointVolume).GUID, 23, 0, out var o) != 0) return null;
                try { return use((IEndpointVolume)o); } finally { Marshal.ReleaseComObject(o); Marshal.ReleaseComObject(d); }
            }
            finally { Marshal.ReleaseComObject(all); }
        }
        catch (Exception e) when (e is COMException or InvalidCastException or UnauthorizedAccessException) { return null; }
    }
    /// <summary>How loud the usual output is, or null without one.</summary>
    public static int? Master() => Master<int>(v => v.Get(out var p) == 0 ? (int)Math.Round(p * 100) : null);
    public static bool SetMaster(int percent) => Master<bool>(v => v.Set(Math.Clamp(percent, 0, 100) / 100f, 0) == 0) == true;

    /// <summary>The usual microphone (or output) as a plain pointer to what is asked for. 0 without one.</summary>
    internal static nint Default(bool microphone, Guid iid)
    {
        try
        {
            var all = (IDeviceEnumerator)new DeviceEnumerator();
            try
            {
                if (all.GetDefaultAudioEndpoint(microphone ? 1 : 0, 0, out var d) != 0) return 0;
                if (d.Activate(iid, 23, 0, out var o) != 0) return 0;
                var u = Marshal.GetIUnknownForObject(o);
                try { return Marshal.QueryInterface(u, in iid, out var p) == 0 ? p : 0; } finally { Marshal.Release(u); Marshal.ReleaseComObject(o); Marshal.ReleaseComObject(d); }
            }
            finally { Marshal.ReleaseComObject(all); }
        }
        catch (Exception e) when (e is COMException or InvalidCastException or UnauthorizedAccessException) { return 0; }
    }
}
