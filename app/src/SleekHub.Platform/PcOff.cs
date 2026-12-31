using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SleekHub.Platform;

/// <summary>Turns the PC off or puts it to sleep the ordinary way. Nothing is forced: a program with unsaved work can still hold it up.</summary>
public static partial class PcOff
{
    [LibraryImport("powrprof.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool SetSuspendState([MarshalAs(UnmanagedType.U1)] bool hibernate, [MarshalAs(UnmanagedType.U1)] bool force, [MarshalAs(UnmanagedType.U1)] bool noWake);

    public static void Sleep() { if (!SetSuspendState(false, false, false)) throw new Win32Exception(); }

    /// <summary>With no waiting time, because Windows forces programs to close when there is one.</summary>
    public static void ShutDown()
    {
        using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), "/s /t 0") { UseShellExecute = false, CreateNoWindow = true });
    }
}
