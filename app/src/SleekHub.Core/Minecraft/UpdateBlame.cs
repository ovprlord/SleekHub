using System.Text.RegularExpressions;
using SleekHub.Core.Mods;

namespace SleekHub.Core.Minecraft;

/// <summary>Whether a crash came after an update of the mods, and which of the updated mods it names.</summary>
public static partial class UpdateBlame
{
    // Below this every report lists all mods, which says nothing about any of them.
    [GeneratedRegex(@"^-- System Details --|^\s*(?:Mod List|Fabric Mods|Loaded coremods):", RegexOptions.Multiline)] private static partial Regex Everything();

    /// <summary>The part of a crash report that is about the crash.</summary>
    public static string About(string report) => Everything().Match(report) is { Success: true } m ? report[..m.Index] : report;

    /// <param name="about">Lines about the crash only.</param>
    /// <param name="ids">The names a mod file goes by inside the game.</param>
    public static bool Names(string about, string fileName, IEnumerable<string> ids)
    {
        if (fileName.Length > 4 && about.Contains(fileName, StringComparison.OrdinalIgnoreCase)) return true;
        // An id can be an ordinary word, so it only counts where the loaders write ids.
        return ids.Where(i => i.Length > 1 && i is not ("minecraft" or "java" or "fabricloader" or "forge" or "neoforge")).Any(i =>
            Regex.IsMatch(about, $@"from mod {Regex.Escape(i)}\b|\(({Regex.Escape(i)})\)|\${Regex.Escape(i)}\$|(?<![\w.-]){Regex.Escape(i)}[\w.-]*\.mixins?\.|Mod ID: '{Regex.Escape(i)}'|Requested by: '{Regex.Escape(i)}'|provided by '{Regex.Escape(i)}'", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1)));
    }

    /// <summary>The updated mods that the crash names. Empty when it names none of them.</summary>
    public static IReadOnlyList<BackupEntry> Named(UpdateBatch b, DateTime since)
    {
        var text = new List<string>();
        if (ModHunt.CrashSince(b.GameDir, since) is { } f && SafeIo.ReadText(f) is { } t) text.Add(About(t));
        if (PackTrial.Why(b.GameDir, since) is { } why) text.Add(why.Evidence);
        if (text.Count == 0) return [];
        var about = string.Join('\n', text);
        return [.. b.Files.Where(x => ModManager.InPlace(x) is { } p && Names(about, Plain(Path.GetFileName(p)), IdsOf(p)))];
    }
    private static string Plain(string n) => n.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase) ? n[..^9] : n;
    private static IReadOnlyCollection<string> IdsOf(string jar) { try { return ModCheck.IdsOf(jar); } catch (Exception e) when (SafeIo.IsExpected(e) || e is InvalidDataException) { return []; } }
}
