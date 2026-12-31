using System.Globalization;

namespace SleekHub.Core.Games;

/// <summary>What Windows wrote down when a program stopped. <paramref name="Hang"/>: it did not crash, it stopped answering.</summary>
public sealed record CrashEvent(DateTime AtUtc, string App, string? Path, string? Module, string? Code, bool Hang = false, string? NetError = null);
public sealed record CrashReason(string Title, string Meaning, IReadOnlyList<string> Try);
public sealed record CrashNote(CrashEvent Event, Game? Game, CrashReason Reason);

/// <summary>
/// Puts Windows' own crash notes into plain words. A crash code says how a program died, rarely why, so each reason is worded as what is likely.
/// </summary>
public static class CrashNotes
{
    /// <summary>From "Application Error" (event 1000): the values in the order Windows has written them since Windows 7.</summary>
    public static CrashEvent? FromError(DateTime utc, IReadOnlyList<string> v) =>
        v.Count >= 7 && v[0].Length > 0 ? new(utc, v[0], v.ElementAtOrDefault(10) is { Length: > 2 } p ? p : null, v[3].Length > 0 && v[3] != "unknown" ? v[3] : null, Code(v[6])) : null;
    /// <summary>From "Application Hang" (event 1002).</summary>
    public static CrashEvent? FromHang(DateTime utc, IReadOnlyList<string> v) => v.Count >= 3 && v[0].Length > 0 ? new(utc, v[0], v.ElementAtOrDefault(5) is { Length: > 2 } p ? p : null, null, null, true) : null;
    private static string? Code(string s) { s = s.Trim().ToLowerInvariant(); if (s.StartsWith("0x", StringComparison.Ordinal)) s = s[2..]; return uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var n) ? n.ToString("x8") : null; }

    /// <summary>The game a crashed program belongs to, by where it is installed.</summary>
    public static Game? GameOf(CrashEvent e, IEnumerable<Game> games)
    {
        var l = games.Where(g => g.Platform is not (GamePlatform.Prism or GamePlatform.Minecraft)).ToList();
        if (e.Path is { } p) return l.Where(g => g.InstallDir is { Length: > 3 } d && SafeIo.IsInside(p, d)).MaxBy(g => g.InstallDir!.Length) ?? l.FirstOrDefault(g => p.Equals(g.ExePath, StringComparison.OrdinalIgnoreCase));
        return l.FirstOrDefault(g => g.ExePath is { } x && Name(x).Equals(e.App, StringComparison.OrdinalIgnoreCase));
    }
    private static string Name(string path) => path[(path.LastIndexOfAny(['\\', '/']) + 1)..];

    private static readonly string[] Graphics = ["nvlddmkm", "nvwgf2", "nvoglv", "nvd3d", "nvcuda", "nvgpucomp", "atidxx", "amdxx", "amdxc", "amdvlk", "amdihk", "atio6", "atiumd", "igd", "igc64", "igvk", "ig9icd", "igxe", "d3d9.dll", "d3d11.dll", "d3d12", "dxgi.dll", "vulkan-1", "opengl32"];
    private static readonly string[] Overlays = ["gameoverlayrenderer", "discordhook", "discord_hook", "rtsshooks", "graphics-hook", "owclient", "owexplorer", "nvcamera", "reshade", "medal-hook", "overlay"];
    private static readonly string[] Sound = ["xaudio2", "audioses", "wmaudio", "mmdevapi", "fmod", "aksound", "x3daudio"];

    public static CrashReason Explain(CrashEvent e, bool steam = false, int sameLately = 1)
    {
        string check = steam ? "Let Steam check the game's files: right-click the game, Properties, Installed Files, Verify" : "Let the game's launcher repair or verify its files";
        const string update = "Update the game and Windows";
        const string gpu = "Look on your graphics card maker's website for a newer driver, or go back to the last one if this began after an update";
        var m = e.Module?.ToLowerInvariant() ?? "";
        if (e.Hang) return new("It froze and was closed", "The game stopped answering Windows. That is usually something it waited for: the drive, the internet, or a program over the game.", [check, "Close recording and overlay programs and try again", "Check the drive's health under Tools, Drive health"]);
        if (Overlays.Any(m.Contains)) return new("Another program that draws over the game stopped it", $"The crash happened in {e.Module}, which is not part of the game. Overlays and recorders put files like this into games.", ["Turn that overlay or recorder off for this game and try again", "Update the program it belongs to"]);
        if (Graphics.Any(m.StartsWith)) return new("Something went wrong with the graphics", $"The crash happened in {e.Module}, which draws the picture. The driver, an overclock or too little graphics memory are the usual causes.", ["Lower the texture quality in the game", "Undo any overclock of the graphics card", gpu]);
        if (Sound.Any(m.Contains)) return new("Something went wrong with the sound", $"The crash happened in {e.Module}, which plays the sound.", ["Choose another output device in Windows and try again", "Unplug USB headsets for one try", check]);
        return e.Code switch
        {
            "c0000005" => new("The game made a mistake it could not recover from", "It read memory that was not its own. That is most often a bug in the game, a mod, or a damaged file.", [check, "Turn off mods for one try", update, .. sameLately > 3 ? new[] { "It happens often. If other games crash too, test the PC's memory with Windows Memory Diagnostic" } : []]),
            "c0000135" or "c0000142" or "c000007b" or "c0000139" => new("A part the game needs is missing", "Windows could not load a file the game depends on, often from the Visual C++ or DirectX packages.", [check, "Install the current Visual C++ packages from Microsoft, both x64 and x86", "Start the game once from its own launcher"]),
            "c0000374" => new("The game damaged its own memory", "A bug in the game, a mod or an overlay wrote where it should not.", [check, "Turn off mods and overlays for one try", update]),
            "c0000409" => new("The game stopped itself", "It noticed that something was badly wrong and closed on purpose.", [check, update, "Turn off mods and overlays for one try"]),
            "c00000fd" => new("The game ran out of a small, special piece of memory", "It got stuck in a circle. This is nearly always a bug in the game or a mod.", ["Turn off mods for one try", update]),
            "c0000017" or "c000012d" or "c00000a1" => new("Windows ran out of memory", "The game asked for more memory than was left.", ["Close other programs before playing", "Let Windows manage the page file, and keep some space free on the drive"]),
            "c0000006" or "c000009c" or "c0000185" => new("The game's files could not be read", "The drive did not give back what the game asked for. This can be a sign of a failing drive or a loose cable.", ["Check the drive's health under Tools, Drive health", "Back up what matters on that drive", check]),
            "c000001d" => new("The processor does not know a command the game uses", "Either the processor is too old for this game, or an overclock makes it fail.", ["Compare your processor with the game's minimum", "Undo any overclock"]),
            "c0000022" or "c0000428" => new("Windows did not let the game open a file", "Permissions or a security program stood in the way.", ["Look in your security program's history whether it blocked a file of the game", check]),
            "80000003" or "e06d7363" or "e0434352" => new("The game ran into an error of its own and closed", "It met something it was not made for and gave up. The game's own log often says more.", [check, update, "Turn off mods for one try"]),
            "887a0005" or "887a0006" or "887a0020" => new("The graphics card stopped answering", "Windows had to restart the graphics driver while the game ran.", ["Undo any overclock of the graphics card", "Lower the graphics settings", gpu]),
            _ => new("The game closed unexpectedly", "Windows noted the crash, but this code does not point at a common cause.", [check, update, "Turn off mods and overlays for one try"]),
        };
    }

    public static IReadOnlyList<CrashNote> Make(IEnumerable<CrashEvent> events, IReadOnlyList<Game> games)
    {
        // Windows sometimes notes one crash twice within a second or two.
        var l = events.OrderByDescending(e => e.AtUtc).Aggregate(new List<CrashEvent>(), (a, e) => { if (a.FindLast(o => o.App == e.App) is not { } o || o.AtUtc - e.AtUtc > TimeSpan.FromSeconds(20)) a.Add(e); return a; });
        return [.. l.Select(e => (E: e, G: GameOf(e, games))).Where(x => x.G is not null).Select(x => new CrashNote(x.E, x.G, Explain(x.E, x.G!.Platform == GamePlatform.Steam, l.Count(o => o.App == x.E.App && o.Module == x.E.Module))))];
    }
}
