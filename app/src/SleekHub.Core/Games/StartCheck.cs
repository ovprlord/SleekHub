namespace SleekHub.Core.Games;

/// <summary>2 stops the game for certain or nearly so, 1 can stop it, 0 is worth a try when nothing else helps.</summary>
public sealed record StartFinding(int Weight, string Title, string Text, StartFix Fix = StartFix.None, string? Target = null);
public enum StartFix { None, VisualCpp, OldVisualCpp, DirectX, Verify, Reinstall, FreeSpace, CrashNotes, OpenFolder, Properties, SecurityHistory, TaskManager, Launcher, ModCheck }

/// <summary>What only Windows can say. Filled in by the app, so that the judging can be tested anywhere.</summary>
public sealed record StartFacts
{
    /// <summary>Programs from the game's folder that are open now.</summary>
    public IReadOnlyList<string> Running { get; init; } = [];
    /// <summary>The launcher's name when the game needs one that is not on this PC.</summary>
    public string? NoLauncher { get; init; }
    /// <summary>The folders of PATH, where Windows looks last for a file.</summary>
    public string SearchPath { get; init; } = "";
    /// <summary>Another program Windows was told to open instead of the game.</summary>
    public string? Hijacked { get; init; }
    /// <summary>Compatibility settings someone made for the game's program.</summary>
    public string? Compatibility { get; init; }
    /// <summary>The program came from the internet, and Windows still marks it so.</summary>
    public bool Marked { get; init; }
    /// <summary>Files of this game that Windows Security took away or blocked lately.</summary>
    public IReadOnlyList<string> Blocked { get; init; } = [];
    /// <summary>Anti-cheat services that are switched off in Windows.</summary>
    public IReadOnlyList<string> ServicesOff { get; init; } = [];
    /// <summary>Windows noted that a side-by-side part, mostly an old Visual C++, was not found.</summary>
    public string? SideBySide { get; init; }
    /// <summary>The last crash, in one line.</summary>
    public string? Crash { get; init; }
    /// <summary>Open programs known to get in the way of some games.</summary>
    public IReadOnlyList<string> Meddlers { get; init; } = [];
    public bool Arm { get; init; }
}

/// <summary>Finds out why a game does not open, without opening it.</summary>
public static class StartCheck
{
    private static readonly string[] ByWindows = ["api-ms-win-", "ext-ms-"];
    /// <summary>Files only Visual C++ brings. The current package covers everything since 2015.</summary>
    public static bool IsVisualCpp(string dll) => N(dll) is var d && (d.StartsWith("vcruntime140") || d.StartsWith("msvcp140") || d.StartsWith("concrt140") || d.StartsWith("vccorlib140") || d.StartsWith("vcomp140") || d.StartsWith("mfc140"));
    public static bool IsOldVisualCpp(string dll) => N(dll) is var d && !IsVisualCpp(d) && System.Text.RegularExpressions.Regex.IsMatch(d, @"^(msvcr|msvcp|mfc|vcomp|atl)(70|71|80|90|100|110|120)");
    public static bool IsDirectX(string dll) => N(dll) is var d && (d.StartsWith("d3dx9_") || d.StartsWith("d3dx10") || d.StartsWith("d3dx11_") || d.StartsWith("d3dcompiler_4") && d != "d3dcompiler_47.dll" || d.StartsWith("xinput1_1") || d.StartsWith("xinput1_2") || d.StartsWith("xinput1_3")
        || d.StartsWith("xaudio2_") && d is not ("xaudio2_8.dll" or "xaudio2_9.dll") || d.StartsWith("x3daudio1_") || d.StartsWith("xactengine"));
    private static string N(string s) => s.ToLowerInvariant();

    /// <summary>The program the game starts with, as far as it is known.</summary>
    public static string? Program(Game g) => g.Launch is { Kind: LaunchKind.Executable } l && g.Platform is not (GamePlatform.Prism or GamePlatform.Minecraft or GamePlatform.Steam or GamePlatform.Epic) ? l.Target : g.ExePath;

    /// <param name="drives">Free and total bytes of a drive, by any path on it. Null when it is not there.</param>
    public static IReadOnlyList<StartFinding> Run(Game g, StartFacts facts, KnownPaths paths, Func<string, (long Free, long Total)?> drives, CancellationToken ct = default)
    {
        var l = new List<StartFinding>();
        void Say(int w, string title, string text, StartFix fix = StartFix.None, string? target = null) => l.Add(new(w, title, text, fix, target));
        var launcher = PlatformInfo.Name(g.Platform);
        var again = g.Platform is GamePlatform.Manual or GamePlatform.Other ? StartFix.OpenFolder : g.Platform == GamePlatform.Steam ? StartFix.Verify : StartFix.Launcher;
        var minecraft = g.Platform is GamePlatform.Prism or GamePlatform.Minecraft;

        if (facts.NoLauncher is { } no) Say(2, $"{no} is not on this PC", $"This game starts through {no}. Install it, or open it once if you just did.", StartFix.Launcher);
        if (!g.Installed) Say(2, "The game is not installed", $"{launcher} no longer lists it on this PC.", StartFix.Reinstall);

        var dir = g.InstallDir;
        var program = Program(g);
        if (dir is { Length: > 3 })
        {
            if (drives(dir) is null && !Directory.Exists(dir)) Say(2, $"The drive {Path.GetPathRoot(dir)?.TrimEnd('\\')} is not there", $"The game is in {dir}. If that is an external drive, connect it. If its letter changed, give it back the old one in Windows.");
            else if (!Directory.Exists(dir)) Say(2, "The game's folder is gone", $"{dir} does not exist any more. The game was moved or removed.", g.Installed ? again : StartFix.Reinstall);
        }
        var folder = program is null ? null : Path.GetDirectoryName(program);
        if (program is not null && Directory.Exists(folder))
        {
            if (!File.Exists(program)) Say(2, "The game's program is missing", $"{program} is not there. A cancelled update, a clean-up or a security program can cause that.", again);
            else if (PeParts.Read(program) is not { } pe) Say(2, "The game's program is damaged", $"{Path.GetFileName(program)} is not a complete Windows program. A download that broke off leaves files like this.", again);
            else if (pe.Machine is not (PeParts.X86 or PeParts.X64 or PeParts.Arm64) || (pe.Machine == PeParts.Arm64 && !facts.Arm)) Say(2, "The game is made for another kind of processor", $"{Path.GetFileName(program)} cannot run on this PC.");
            else Parts(program, pe);
        }

        void Parts(string exe, PeParts pe)
        {
            var lost = Missing(exe, pe, dir, paths, facts.SearchPath, ct);
            List<string> cpp = [.. lost.Where(IsVisualCpp)], old = [.. lost.Where(d => !IsVisualCpp(d) && IsOldVisualCpp(d))], dx = [.. lost.Where(IsDirectX)];
            var rest = lost.Except(cpp).Except(old).Except(dx).ToList();
            var bits = pe.Machine == PeParts.X86 ? "32-bit" : "64-bit";
            if (cpp.Count > 0) Say(2, "Visual C++ is missing", $"The game needs {Names(cpp)}. That is part of a free package from Microsoft. Install the {bits} one.", StartFix.VisualCpp, pe.Machine == PeParts.X86 ? "x86" : "x64");
            if (old.Count > 0) Say(2, "An older Visual C++ is missing", $"The game needs {Names(old)}, from a package a few years older than today's. Microsoft still offers it. Take the {bits} one.", StartFix.OldVisualCpp);
            if (dx.Count > 0) Say(2, "An older part of DirectX is missing", $"The game needs {Names(dx)}. Windows does not bring these files along. Microsoft's free DirectX package from June 2010 adds them, next to the DirectX you have.", StartFix.DirectX);
            if (rest.Count > 0) Say(2, rest.Count == 1 ? "A file of the game is missing" : "Files of the game are missing", $"{Path.GetFileName(exe)} needs something that is not on this PC: {Names(rest)}.", again);
        }

        if (facts.Blocked.Count > 0) Say(2, "Windows Security stopped a file of this game", $"It took away or blocked {Names(facts.Blocked)}. Look in its history before you allow anything: only allow it when you are sure where the game came from.", StartFix.SecurityHistory);
        if (facts.Hijacked is { } h) Say(2, "Another program opens in its place", $"Windows was told to open {h} instead of the game. Tuning tools do that. Turn it off in the tool that set it.");
        if (facts.SideBySide is { } sx) Say(2, "Windows could not put the program together", $"It noted: {sx} This mostly means that an older Visual C++ is missing.", StartFix.OldVisualCpp);
        if (facts.ServicesOff.Count > 0) Say(2, "The anti-cheat is switched off", $"{Names(facts.ServicesOff)} cannot start because the service is disabled in Windows. The game does not open without it. Its launcher sets it right when it checks the game's files.", again);
        if (facts.Running.Count > 0) Say(2, "It is still open in the background", $"{Names(facts.Running)} from the game's folder is running. If you see no window, end it in Task Manager and try again.", StartFix.TaskManager);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (at, what) in new[] { (dir, "the game"), (paths.WindowsDir, "Windows"), (paths.UserProfile, "saves and settings") })
            if (at is { Length: > 1 } && Path.GetPathRoot(at) is { Length: > 0 } root && seen.Add(root) && drives(at) is var (free, _) && free < 2L << 30)
                Say(free < 300L << 20 ? 2 : 1, $"The drive {root.TrimEnd('\\')} is full", $"Only {Format.Bytes(free)} are left. This drive holds {what}. Games need room for saves, shaders and temporary files.", StartFix.FreeSpace);

        if (facts.Crash is { } c) Say(1, "It opened and crashed", c, StartFix.CrashNotes);
        if (minecraft) Say(1, "Look at the mods too", "A missing or doubled mod stops Minecraft before its window opens. The health check finds that.", StartFix.ModCheck);
        if (facts.Compatibility is { } k) Say(1, "Compatibility settings are on", $"Somebody told Windows to run the game with: {k}. New games often do not open that way. Turn it off under Properties, Compatibility.", StartFix.Properties, program);
        if (facts.Marked) Say(1, "Windows marks the program as downloaded", "SmartScreen can hold it back without a message. If you trust where it came from, tick Unblock under Properties.", StartFix.Properties, program);
        if (facts.Meddlers.Count > 0) Say(0, "Programs that some games do not like are open", $"Close them for one try: {Names(facts.Meddlers)}.", StartFix.TaskManager);
        return [.. l.OrderByDescending(f => f.Weight)];
    }

    /// <summary>Files the program, or a file beside it that it loads at once, asks for and that are nowhere Windows would look.</summary>
    public static IReadOnlyList<string> Missing(string exe, PeParts pe, string? gameDir, KnownPaths paths, string searchPath = "", CancellationToken ct = default)
    {
        var beside = Path.GetDirectoryName(exe)!;
        // On 64-bit Windows, 32-bit programs get their files from another folder.
        var sys32 = Path.Combine(paths.WindowsDir, "System32");
        var wow = Path.Combine(paths.WindowsDir, "SysWOW64");
        var system = pe.Machine == PeParts.X86 && Directory.Exists(wow) ? wow : sys32;
        if (!Directory.Exists(system)) return [];
        var (lost, seen, next) = (new List<string>(), new HashSet<string>(StringComparer.OrdinalIgnoreCase), new Queue<PeParts>([pe]));
        while (next.Count > 0 && seen.Count < 400)
        {
            ct.ThrowIfCancellationRequested();
            foreach (var d in next.Dequeue().Needs)
            {
                if (!seen.Add(d) || ByWindows.Any(w => d.StartsWith(w, StringComparison.OrdinalIgnoreCase)) || d.IndexOfAny(['/', '\\', ':']) >= 0) continue;
                if (Path.Combine(beside, d) is var here && File.Exists(here)) { if (PeParts.Read(here) is { } p && p.Machine == pe.Machine) next.Enqueue(p); continue; }
                if (File.Exists(Path.Combine(system, d)) || File.Exists(Path.Combine(paths.WindowsDir, d)) || OnPath(searchPath, d, pe.Machine)) continue;
                // Old Visual C++ files live in a store of their own, and the program says so itself.
                if (IsOldVisualCpp(d) && (d.Contains("80", StringComparison.Ordinal) || d.Contains("90", StringComparison.Ordinal))) continue;
                // Some games load a file from another of their folders before anything asks for it.
                if (gameDir is not null && !IsVisualCpp(d) && !IsOldVisualCpp(d) && !IsDirectX(d) && Somewhere(gameDir, d)) continue;
                lost.Add(d);
            }
        }
        return lost;
    }
    // The kind of program has to fit: PATH holds System32, and what lies there is no use to a 32-bit game.
    private static bool OnPath(string path, string dll, ushort machine) => path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).Any(p =>
    {
        try { return Path.Combine(p.Trim('"'), dll) is var f && File.Exists(f) && PeParts.Read(f)?.Machine == machine; }
        catch (Exception e) when (SafeIo.IsExpected(e)) { return false; }
    });
    private static bool Somewhere(string dir, string dll)
    {
        try { return Directory.EnumerateFiles(dir, dll, new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 6 }).Any(); }
        catch (Exception e) when (SafeIo.IsExpected(e)) { return false; }
    }
    private static string Names(IReadOnlyList<string> l) => string.Join(", ", l.Take(4)) + (l.Count > 4 ? ", …" : "");
}
