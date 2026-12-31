using System.Text.RegularExpressions;
using SleekHub.Core.Mods;

namespace SleekHub.Core.Minecraft;

public enum TrialState { Waiting, Loading, Started, Crashed }

/// <summary>
/// Tries updates on a copy of a modpack, so the pack itself is only touched once the copy has been seen to start. The copy has no worlds in it.
/// </summary>
public static partial class PackTrial
{
    /// <summary>Says that a folder in Prism is such a copy. Only folders with this file are ever deleted.</summary>
    public const string Marker = "sleekhub-test-copy.txt";
    private static readonly string[] Leave = ["saves", "screenshots", "logs", "crash-reports", "backups", "simplebackups", "downloads", ".mixin.out", "replay_recordings", "schematics", "local", "Distant_Horizons_server_data", "xaero", "journeymap", "voxelmap", ".bobby"];

    public static bool Is(string dir) => File.Exists(Path.Combine(dir, Marker));

    /// <returns>The copy's id in Prism, and the folder it plays in.</returns>
    public static (string Id, string GameDir) Copy(PrismInstall prism, PrismInstance pack, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var files = Files(pack.Dir, pack.GameDir, ct).ToList();
        var size = files.Sum(f => f.Length);
        if (new DriveInfo(Path.GetFullPath(prism.InstancesDir)).AvailableFreeSpace < size * 1.3 + (500L << 20)) throw new IOException($"There is not enough space for a copy. It needs {Format.Bytes(size * 1.3)}.");
        var id = $"{pack.Id} (update test)";
        for (var n = 2; Directory.Exists(Path.Combine(prism.InstancesDir, id)); n++) id = $"{pack.Id} (update test {n})";
        // Prism does not look at folders that start with a dot.
        var tmp = Path.Combine(prism.InstancesDir, ".sleekhub-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tmp);
            File.WriteAllText(Path.Combine(tmp, Marker), "SleekHub made this copy to try updates. It can be deleted.");
            long done = 0;
            var shown = -1;
            foreach (var f in files)
            {
                ct.ThrowIfCancellationRequested();
                var to = Path.Combine(tmp, Path.GetRelativePath(pack.Dir, f.FullName));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                f.CopyTo(to);
                done += f.Length;
                if ((int)(20.0 * done / Math.Max(1, size)) is var p && p != shown) { shown = p; progress?.Report($"Copying the modpack, {p * 5}%"); }
            }
            Directory.CreateDirectory(Path.Combine(tmp, Path.GetRelativePath(pack.Dir, pack.GameDir)));
            var cfg = Path.Combine(tmp, "instance.cfg");
            if (File.Exists(cfg)) File.WriteAllText(cfg, Name().Replace(File.ReadAllText(cfg), m => m.Groups[1].Value + pack.Name.Replace("\\", "\\\\") + " (update test)", 1));
            Directory.Move(tmp, Path.Combine(prism.InstancesDir, id));
        }
        catch { try { Directory.Delete(tmp, true); } catch (Exception e) when (SafeIo.IsExpected(e)) { } throw; }
        return (id, Path.Combine(prism.InstancesDir, id, Path.GetRelativePath(pack.Dir, pack.GameDir)));
    }
    [GeneratedRegex(@"^(name=).*$", RegexOptions.Multiline)] private static partial Regex Name();

    private static IEnumerable<FileInfo> Files(string root, string gameDir, CancellationToken ct)
    {
        IEnumerable<FileInfo> In(string dir)
        {
            ct.ThrowIfCancellationRequested();
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles()) if (f.Name != Marker) yield return f;
            foreach (var d in Directory.GetDirectories(dir))
            {
                // Links would copy something far away, or go in a circle.
                if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) continue;
                if (dir.Equals(gameDir, StringComparison.OrdinalIgnoreCase) && Leave.Contains(Path.GetFileName(d), StringComparer.OrdinalIgnoreCase)) continue;
                foreach (var f in In(d)) yield return f;
            }
        }
        return In(root);
    }

    /// <summary>The same updates, for the copy.</summary>
    public static IReadOnlyList<ModUpdate> Map(IReadOnlyList<ModUpdate> updates, string from, string to) => [.. updates.Select(u => u with { Path = Path.Combine(to, Path.GetRelativePath(from, u.Path)) })];

    // The sound starts, and pictures are put together, once all mods have loaded and the title screen is about to come.
    [GeneratedRegex(@"Sound engine started|SoundSystem Author|OpenAL initialized|Error starting SoundSystem|Created: \d+x\d+(?:x\d+)? \S*(?:atlas|textures)", RegexOptions.IgnoreCase)] private static partial Regex Ready();
    [GeneratedRegex(@"---- Minecraft Crash Report ----|Preparing crash report|Game crashed!|Could not execute entrypoint stage|Incompatible mods? (?:found|set)|Some of your mods are incompatible|A fatal error has been detected by the Java")] private static partial Regex Dead();

    /// <param name="since">When the copy was started.</param>
    public static TrialState Look(string gameDir, DateTime since)
    {
        if (ModHunt.CrashSince(gameDir, since) is not null) return TrialState.Crashed;
        var log = Path.Combine(gameDir, "logs", "latest.log");
        try { if (!File.Exists(log) || File.GetLastWriteTimeUtc(log) < since) return TrialState.Waiting; } catch (Exception e) when (SafeIo.IsExpected(e)) { return TrialState.Waiting; }
        var t = SafeIo.ReadText(log) ?? "";
        return Dead().IsMatch(t) ? TrialState.Crashed : Ready().IsMatch(t) ? TrialState.Started : TrialState.Loading;
    }
    /// <summary>The likely reason, from the crash report or the log.</summary>
    public static LogFinding? Why(string gameDir, DateTime since)
    {
        foreach (var f in new[] { Path.Combine(gameDir, "logs", "latest.log"), ModHunt.CrashSince(gameDir, since) })
            try { if (f is not null && File.Exists(f) && GameLogs.Read(f).Findings.FirstOrDefault(x => !x.Title.StartsWith("Crash:", StringComparison.Ordinal)) is { } found) return found; }
            catch (Exception e) when (SafeIo.IsExpected(e)) { }
        return null;
    }

    public static IReadOnlyList<string> Leftovers(PrismInstall prism) => [.. SafeIo.Dirs(prism.InstancesDir).Where(Is)];
    public static void Remove(string dir)
    {
        if (!Is(dir)) throw new IOException("This is not a test copy.");
        // The note goes last, so a copy that is only half gone can still be told apart.
        foreach (var d in Directory.GetDirectories(dir)) Directory.Delete(d, true);
        foreach (var f in Directory.GetFiles(dir)) if (Path.GetFileName(f) != Marker) File.Delete(f);
        Directory.Delete(dir, true);
    }
}
