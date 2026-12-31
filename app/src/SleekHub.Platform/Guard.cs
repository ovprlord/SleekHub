using System.Runtime.InteropServices;

// Parts of Windows are only taken from Windows itself. SleekHub is one file that people keep in Downloads, where a planted DLL of the same name could lie next to it.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace SleekHub.Platform;

/// <summary>Limits what can be loaded into SleekHub. Called before anything else.</summary>
public static partial class Guard
{
    [LibraryImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetDefaultDllDirectories(uint flags);
    [LibraryImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetProcessMitigationPolicy(int policy, in uint flags, nint size);
    [LibraryImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetProcessMitigationPolicy(nint process, int policy, out uint flags, nint size);

    public static void Up()
    {
        // Nothing here is needed to run, so a Windows that refuses is no reason to stop.
        SetDefaultDllDirectories(0x800 /* Windows' own folder */ | 0x400 /* folders added by name */);
        SetProcessMitigationPolicy(10 /* images */, 1 /* none from other PCs */ | 2 /* none written by locked-down programs such as a browser page */ | 4 /* Windows' own first */, 4);
    }
    /// <summary>For the tests: what Windows says is switched on.</summary>
    public static uint Images => GetProcessMitigationPolicy(-1, 10, out var f, 4) ? f : 0;
}
