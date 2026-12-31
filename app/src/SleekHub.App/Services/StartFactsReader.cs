using System.Diagnostics;
using System.IO;
using System.Diagnostics.Eventing.Reader;
using Microsoft.Win32;
using SleekHub.Core;
using SleekHub.Core.Games;
using SleekHub.Platform;

namespace SleekHub.App.Services;

/// <summary>Collects what Windows knows about a game that does not open. Everything here is read, nothing is changed.</summary>
public static class StartFactsReader
{
    private static readonly (string Process, string Name)[] Meddlers =
    [
        ("RTSS", "RivaTuner"), ("MSIAfterburner", "MSI Afterburner"), ("NahimicSvc64", "Nahimic"), ("Nahimic3", "Nahimic"), ("cheatengine-x86_64", "Cheat Engine"), ("cheatengine-x86_64-SSE4-AVX2", "Cheat Engine"), ("x64dbg", "x64dbg"),
        ("ProcessHacker", "Process Hacker"), ("SystemInformer", "System Informer"), ("Fraps", "Fraps"), ("obs-hook", "OBS"), ("ReShade", "ReShade"), ("AutoHotkey", "AutoHotkey"), ("AutoHotkey64", "AutoHotkey"), ("Overwolf", "Overwolf"),
    ];

    public static StartFacts Read(Game g, bool launcherThere, string? crash, CancellationToken ct = default)
    {
        var dir = g.InstallDir is { Length: > 3 } d && Directory.Exists(d) && g.Platform is not (GamePlatform.Prism or GamePlatform.Minecraft) ? d : null;
        var exe = StartCheck.Program(g) is { } p && File.Exists(p) ? p : null;
        var open = Try(() => ProcessList.Read().Select(x => (x.Name, Path: dir is null ? null : ProcessList.ImagePath(x.Pid))).ToList(), []);
        ct.ThrowIfCancellationRequested();
        return new()
        {
            Running = dir is null ? [] : [.. open.Where(x => x.Path is not null && SafeIo.IsInside(x.Path, dir)).Select(x => x.Name).Distinct(StringComparer.OrdinalIgnoreCase)],
            NoLauncher = launcherThere ? null : PlatformInfo.Name(g.Platform),
            Hijacked = exe is null ? null : Try(() => Hijack(exe), null),
            Compatibility = exe is null ? null : Try(() => Layers(exe), null),
            Marked = exe is not null && Try(() => File.Exists(exe + ":Zone.Identifier") && File.ReadAllText(exe + ":Zone.Identifier") is var z && (z.Contains("ZoneId=3", StringComparison.Ordinal) || z.Contains("ZoneId=4", StringComparison.Ordinal)), false),
            Blocked = dir is null ? [] : Blocked(dir),
            ServicesOff = dir is null ? [] : Try(() => AntiCheat(dir), []),
            SideBySide = exe is null ? null : SideBySide(exe),
            Crash = crash,
            SearchPath = Environment.GetEnvironmentVariable("PATH") ?? "",
            Meddlers = [.. Meddlers.Where(m => open.Any(o => Path.GetFileNameWithoutExtension(o.Name).Equals(m.Process, StringComparison.OrdinalIgnoreCase))).Select(m => m.Name).Distinct()],
            Arm = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.Arm64,
        };
    }

    private static T Try<T>(Func<T> f, T otherwise)
    {
        try { return f(); }
        catch (Exception e) when (SafeIo.IsExpected(e) || e is EventLogException or InvalidOperationException or InvalidCastException) { return otherwise; }
    }

    private static string? Hijack(string exe)
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\" + Path.GetFileName(exe));
        return k?.GetValue("Debugger") as string is { Length: > 0 } s ? s : null;
    }

    private static string? Layers(string exe)
    {
        const string at = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";
        using var u = Registry.CurrentUser.OpenSubKey(at);
        using var m = Registry.LocalMachine.OpenSubKey(at);
        var all = $"{u?.GetValue(exe)} {m?.GetValue(exe)}".Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // High-DPI and full-screen choices do no harm. Pretending to be an older Windows does.
        var l = all.Select(x => x.ToUpperInvariant() switch
        {
            "WIN95" => "Windows 95", "WIN98" => "Windows 98", "WINXPSP2" or "WINXPSP3" => "Windows XP", "VISTARTM" or "VISTASP1" or "VISTASP2" => "Windows Vista", "WIN7RTM" => "Windows 7", "WIN8RTM" => "Windows 8",
            "256COLOR" => "256 colours", "16BITCOLOR" => "16-bit colours", "640X480" => "640 × 480", _ => null,
        }).OfType<string>().Distinct().ToList();
        return l.Count > 0 ? string.Join(", ", l) : null;
    }

    private static IReadOnlyList<string> AntiCheat(string dir)
    {
        var there = Directory.EnumerateDirectories(dir, "*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true }).Select(x => Path.GetFileName(x)!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var l = new List<string>();
        void Look(string folder, string name, params string[] services)
        {
            if (!there.Contains(folder)) return;
            foreach (var s in services) { using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + s); if (k?.GetValue("Start") is 4) { l.Add(name); return; } }
        }
        Look("EasyAntiCheat", "Easy Anti-Cheat", "EasyAntiCheat", "EasyAntiCheat_EOS");
        Look("BattlEye", "BattlEye", "BEService");
        return l;
    }

    /// <summary>What Windows Security did to files in this folder in the last month. Some PCs do not let ordinary users read that; then nothing is said.</summary>
    private static IReadOnlyList<string> Blocked(string dir) => Try<IReadOnlyList<string>>(() =>
    {
        // 1116, 1117: found and acted on. 1121: an attack surface rule. 1123: a protected folder.
        var q = "*[System[(EventID=1116 or EventID=1117 or EventID=1121 or EventID=1123) and TimeCreated[timediff(@SystemTime) <= 2592000000]]]";
        using var r = new EventLogReader(new EventLogQuery("Microsoft-Windows-Windows Defender/Operational", PathType.LogName, q) { ReverseDirection = true });
        var l = new List<string>();
        for (var i = 0; i < 300 && r.ReadEvent() is { } e; i++)
            using (e)
                foreach (var v in e.Properties.Select(p => p.Value?.ToString() ?? "").Where(v => v.Contains(dir, StringComparison.OrdinalIgnoreCase)))
                {
                    var f = v[v.IndexOf(dir, StringComparison.OrdinalIgnoreCase)..].Split(';', '|')[0].TrimEnd();
                    if (SafeIo.IsInside(f, dir)) l.Add(Path.GetFileName(f));
                }
        return [.. l.Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(6)];
    }, []);

    private static string? SideBySide(string exe) => Try(() =>
    {
        var q = "*[System[Provider[@Name='SideBySide'] and TimeCreated[timediff(@SystemTime) <= 604800000]]]";
        using var r = new EventLogReader(new EventLogQuery("Application", PathType.LogName, q) { ReverseDirection = true });
        for (var i = 0; i < 100 && r.ReadEvent() is { } e; i++)
            using (e)
            {
                var v = e.Properties.Select(p => p.Value?.ToString() ?? "").ToList();
                if (!v.Any(x => x.Contains(exe, StringComparison.OrdinalIgnoreCase))) continue;
                return v.FirstOrDefault(x => x.Contains("VC", StringComparison.Ordinal) || x.Contains("CRT", StringComparison.Ordinal)) is { Length: > 0 } what ? what.Split(',')[0] + "." : "a part of the program was not found.";
            }
        return null;
    }, null);

    /// <summary>Windows' own window with a file's properties, where Unblock and Compatibility are.</summary>
    public static void ShowProperties(string file)
    {
        if (!File.Exists(file)) throw new LaunchException("That file no longer exists.");
        using var _ = Process.Start(new ProcessStartInfo(file) { UseShellExecute = true, Verb = "properties" });
    }
    public static void OpenTaskManager() { using var _ = Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true }); }
    /// <summary>Asks the open windows of a program to close, as the X in the corner does. Never ends one by force.</summary>
    public static int AskToClose(string file)
    {
        var n = 0;
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(file)))
            using (p) try { if (string.Equals(ProcessList.ImagePath(p.Id), file, StringComparison.OrdinalIgnoreCase) && p.MainWindowHandle != 0 && p.CloseMainWindow()) n++; } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        return n;
    }
}
