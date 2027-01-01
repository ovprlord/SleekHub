using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using SleekHub.Core.Data;
using SleekHub.Core.Games;

namespace SleekHub.Core.Minecraft;

/// <summary>One set of settings to try.</summary>
/// <param name="Lines">New lines of options.txt by their name. Empty for the settings as they are.</param>
public sealed record TuneStep(string Name, string Text, IReadOnlyDictionary<string, string> Lines, int? MemoryMb = null);
public sealed record TuneResult(int Step, double Average, double Low);
/// <summary>What has to be put back, kept in the database until it is done.</summary>
/// <param name="Memory">Set only when the memory was changed.</param>
public sealed record TuneDebt(long GameId, string GameDir, string? InstanceDir, IReadOnlyDictionary<string, string> Before, MemoryBefore? Memory);

/// <summary>Finds settings a modpack runs well with, by trying some and counting. It starts with what costs the least of the picture.</summary>
public static partial class PackTune
{
    /// <summary>What caps the number of pictures, or lowers it while nobody presses a key. Off while counting, or every try would give the same number.</summary>
    public static IReadOnlyDictionary<string, string> Unlock(IReadOnlyDictionary<string, string> now)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        void Set(string name, string value) { if (now.TryGetValue(name, out var v) && v != value) d[name] = value; }
        Set("enableVsync", "false");
        if (Int(now, "maxFps") is > 0 and < 260) d["maxFps"] = "260"; // the game's own word for no limit
        if (now.TryGetValue("inactivityFpsLimit", out var i) && i.Trim('"') == "afk") d["inactivityFpsLimit"] = Like(i, "minimized");
        return d;
    }

    public static IReadOnlyList<TuneStep> Steps(IReadOnlyDictionary<string, string> now, MemoryAdvice? memory)
    {
        var l = new List<TuneStep> { new("As it is now", "Your own settings, to compare with.", new Dictionary<string, string>()) };
        var mb = memory is { ShouldChange: true } m ? m.SuggestedMb : (int?)null;
        if (mb is { } g) l.Add(new($"{PackMemory.Gb(g)} of memory", memory!.Text, new Dictionary<string, string>(), g));

        var effects = new Dictionary<string, string>(StringComparer.Ordinal);
        if (now.GetValueOrDefault("entityShadows") == "true") effects["entityShadows"] = "false";
        if (now.TryGetValue("renderClouds", out var c) && c.Trim('"') is "true" or "fast") effects["renderClouds"] = Like(c!, "false");
        if (Int(now, "particles") == 0) effects["particles"] = "1";
        if (Int(now, "biomeBlendRadius") > 1) effects["biomeBlendRadius"] = "1";
        if (Int(now, "graphicsMode") is 1 or 2) effects["graphicsMode"] = "0";
        if (now.GetValueOrDefault("fancyGraphics") == "true") effects["fancyGraphics"] = "false";
        if (effects.Count > 0) l.Add(new("Fewer effects", "No clouds and shadows, simpler leaves and fewer particles.", effects, mb));

        var view = new Dictionary<string, string>(StringComparer.Ordinal);
        string? text = null;
        if (Int(now, "renderDistance") is > 8 and var far)
        {
            var near = Math.Max(8, (int)Math.Round(far * 0.65));
            view["renderDistance"] = Text(near);
            text = $"You see {near} chunks far instead of {far}.";
        }
        if (Int(now, "simulationDistance") is > 8) view["simulationDistance"] = "8";
        if (view.Count > 0) l.Add(new("A shorter view", text ?? "Animals and plants far away stand still.", view, mb));
        if (view.Count > 0 && effects.Count > 0) l.Add(new("Both together", "Fewer effects and a shorter view.", effects.Concat(view).ToDictionary(StringComparer.Ordinal), mb));
        return l;
    }

    private static int? Int(IReadOnlyDictionary<string, string> d, string name) => int.TryParse(d.GetValueOrDefault(name), NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : null;
    private static string Text(int v) => v.ToString(CultureInfo.InvariantCulture);
    /// <summary>Newer versions put words into quotation marks and older ones do not.</summary>
    private static string Like(string old, string value) => old.StartsWith('"') ? $"\"{value}\"" : value;

    /// <summary>All settings that any of the steps touches, as they are now.</summary>
    public static IReadOnlyDictionary<string, string> Touched(IReadOnlyDictionary<string, string> now, IEnumerable<TuneStep> steps) =>
        steps.SelectMany(s => s.Lines.Keys).Concat(Unlock(now).Keys).Distinct().Where(now.ContainsKey).ToDictionary(k => k, k => now[k], StringComparer.Ordinal);

    /// <summary>The lines for one try: everything as it was, without the caps, and then what this step changes.</summary>
    public static IReadOnlyDictionary<string, string> Lines(IReadOnlyDictionary<string, string> before, TuneStep step, bool counting)
    {
        var d = new Dictionary<string, string>(before, StringComparer.Ordinal);
        if (counting) foreach (var (k, v) in Unlock(before)) d[k] = v;
        foreach (var (k, v) in step.Lines) d[k] = v;
        return d;
    }

    /// <summary>As many pictures as wanted, without falling far below that at times.</summary>
    public static bool Reaches(TuneResult r, int goal) => r.Average >= goal * 0.95 && r.Low >= goal * 0.75; // a screen with 60 pictures shows 59.9

    /// <returns>The one to use, or null when the settings as they are do just as well.</returns>
    public static TuneResult? Best(IReadOnlyList<TuneResult> all, int goal)
    {
        if (all.Count == 0) return null;
        var l = all.OrderBy(r => r.Step).ToList();
        if (l.FirstOrDefault(r => Reaches(r, goal)) is { } enough) return enough.Step == 0 ? null : enough;
        var top = l.Max(r => r.Average);
        // Among equals the first costs the least.
        var best = l.First(r => r.Average == top || FpsTest.Same(r.Average, top));
        return best.Step == 0 ? null : best;
    }

    [GeneratedRegex(@"logged in with entity id \d+|\bjoined the game\b")] private static partial Regex Joined();
    /// <summary>Whether a world was opened since the game was started. The game writes it once the player stands in it.</summary>
    public static bool InWorld(string gameDir, DateTime since)
    {
        var log = Path.Combine(gameDir, "logs", "latest.log");
        try { if (!File.Exists(log) || File.GetLastWriteTimeUtc(log) < since) return false; } catch (Exception e) when (SafeIo.IsExpected(e)) { return false; }
        return Joined().IsMatch(SafeIo.ReadText(log) ?? "");
    }

    /// <summary>Puts the old settings back. Only the lines that were changed, so that everything else the user changed meanwhile stays.</summary>
    public static void Settle(TuneDebt d)
    {
        if (d.Before.Count > 0 && SameSettings.HasSettings(d.GameDir)) SameSettings.SetLines(d.GameDir, d.Before);
        if (d is { Memory: { } m, InstanceDir: { } dir } && File.Exists(Path.Combine(dir, "instance.cfg"))) PackMemory.Restore(dir, m);
    }

    private const string Key = "tune";
    public static TuneDebt? Load(Database db)
    {
        using var c = db.Open();
        try { return Database.Scalar(c, "SELECT value FROM settings WHERE key=$k", null, ("$k", Key)) is string j ? JsonSerializer.Deserialize<TuneDebt>(j) : null; }
        catch (JsonException) { return null; }
    }
    public static void Save(Database db, TuneDebt? d)
    {
        using var c = db.Open();
        if (d is null) Database.Exec(c, "DELETE FROM settings WHERE key=$k", null, ("$k", Key));
        else Database.Exec(c, "INSERT OR REPLACE INTO settings(key, value) VALUES($k,$v)", null, ("$k", Key), ("$v", JsonSerializer.Serialize(d)));
    }
}
