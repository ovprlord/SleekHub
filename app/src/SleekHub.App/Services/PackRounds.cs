using System.IO;
using SleekHub.App.ViewModels;
using SleekHub.Core;
using SleekHub.Core.Games;
using SleekHub.Core.Minecraft;
using SleekHub.Core.Mods;

namespace SleekHub.App.Services;

public sealed record PackSafety(MatchInstall Pack, SafetyReport Report);

/// <summary>Takes the safety check through every modpack.</summary>
public sealed class SafetyRounds(AppServices s)
{
    private readonly ModSafety _check = new(s.Database, s.Mods);
    private readonly SemaphoreSlim _one = new(1);

    /// <summary>Only mods that are turned on. A file the game does not load can do nothing.</summary>
    public async Task<IReadOnlyList<PackSafety>> RunAsync(IProgress<string>? progress, CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            var packs = await Task.Run(() => PackHealthViewModel.Find(s), ct);
            var l = new List<PackSafety>();
            foreach (var p in packs)
            {
                progress?.Report($"{p.Game.Title}, {l.Count + 1} of {packs.Count}");
                var mods = await Task.Run(() => PrismService.ReadGameDir(p.Target.GameDir, ct).Mods.Where(m => m.Enabled).ToList(), ct);
                l.Add(new(p, mods.Count == 0 ? new([], 0, 0, null) : await _check.CheckAsync(mods, ct)));
            }
            s.Settings.Update(c => c.ModsCheckedUtc = DateTime.UtcNow);
            return l;
        }
        finally { _one.Release(); }
    }

    /// <returns>What to tell the user, or null when there is nothing new.</returns>
    public async Task<string?> WeeklyAsync(CancellationToken ct)
    {
        var c = s.Settings.Current;
        if (!c.CheckMods || s.Library.Running.Count > 0 || c.ModsCheckedUtc is { } at && DateTime.UtcNow - at < TimeSpan.FromDays(7)) return null;
        var bad = (await RunAsync(null, ct)).SelectMany(p => p.Report.Findings).Where(f => f.Weight == 2).Where(f => !c.ModsTold.Contains(Key(f))).ToList();
        if (bad.Count == 0) return null;
        s.Settings.Update(x => x.ModsTold.UnionWith(bad.Select(Key)));
        return bad.Select(f => f.Title).Distinct().ToList() is [var one] ? one : $"{Format.Count(bad.DistinctBy(f => f.Title).Count(), "mod")} should be looked at";
    }
    private static string Key(SafetyFinding f) => $"{f.Kind}|{f.Mod.FileName}";
}

/// <summary>Keeps the settings of several modpacks the same.</summary>
public sealed class PackSettings(AppServices s)
{
    private readonly Lock _gate = new();
    private readonly SameSettings _same = new(Path.Combine(s.DataDir, "settings-backups"));
    private readonly Dictionary<string, SettingsThen?> _then = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every Minecraft installation, with or without mods, the last played first.</summary>
    public IReadOnlyList<MatchInstall> Find() =>
        [.. s.Library.Games.Where(g => g is { Hidden: false, Installed: true, Platform: GamePlatform.Prism or GamePlatform.Minecraft }).OrderByDescending(g => g.LastPlayedUtc ?? DateTime.MinValue)
            .Select(g => (Game: g, Target: s.Minecraft.Resolve(g))).Where(x => x.Target is not null).DistinctBy(x => x.Target!.GameDir, StringComparer.OrdinalIgnoreCase).Select(x => new MatchInstall(x.Game, x.Target!))];

    /// <summary>What the last change on the page replaced, so that it can be put back until Minecraft is opened the next time: then those files change again.</summary>
    public IReadOnlyList<SettingUndo> Last { get; set; } = [];

    public static MinecraftTargetDir Dir(MatchInstall m) => new(m.Target.GameDir, m.Target.Loader);
    /// <summary>The game writes its settings when it closes, so changing them before that would be lost.</summary>
    public HashSet<string> Open() => [.. s.Library.Running.Where(r => r.Game.Platform is GamePlatform.Prism or GamePlatform.Minecraft).Select(r => s.Minecraft.Resolve(r.Game)?.GameDir).OfType<string>().Select(d => d.ToUpperInvariant())];

    public SettingUndo Apply(SettingPlan p)
    {
        var u = _same.Apply(p);
        s.Log.Info($"Changed {p.Lines.Count} settings and added {p.Servers.Count} servers in {p.GameDir}");
        return u;
    }

    /// <summary>Notes the settings of a modpack that was just opened.</summary>
    public void Look()
    {
        try
        {
            if (Last.Count > 0 && Open().Count > 0) Last = [];
            if (!s.Settings.Current.SameSettings) return;
            foreach (var r in s.Library.Running.Where(r => r.Game.Platform is GamePlatform.Prism or GamePlatform.Minecraft))
                if (s.Minecraft.Resolve(r.Game) is { } t) lock (_gate) if (!_then.ContainsKey(t.GameDir)) _then[t.GameDir] = SameSettings.Look(t.GameDir);
        }
        catch (Exception e) when (SafeIo.IsExpected(e) || e is InvalidDataException) { s.Log.Error("Same settings", e); }
    }

    /// <summary>After a modpack was closed: what was changed in it goes to the others. One that was opened for the first time gets the usual settings instead.</summary>
    /// <returns>How many installations were changed.</returns>
    public int Carry(Game g)
    {
        var c = s.Settings.Current;
        if (s.Minecraft.Resolve(g) is not { } t) return 0;
        SettingsThen? then;
        lock (_gate) if (!_then.Remove(t.GameDir, out then)) return 0;
        if (!c.SameSettings || c.SameSettingsNot.Contains(t.GameDir, StringComparer.OrdinalIgnoreCase)) return 0;
        var all = Find().Where(m => !c.SameSettingsNot.Contains(m.Target.GameDir, StringComparer.OrdinalIgnoreCase) && SameSettings.HasSettings(m.Target.GameDir)).ToList();
        var open = Open();
        if (all.FirstOrDefault(m => m.Target.GameDir.Equals(t.GameDir, StringComparison.OrdinalIgnoreCase)) is not { } me || open.Contains(t.GameDir.ToUpperInvariant())) return 0;
        var parts = (SettingPart)c.SameSettingsParts;
        if (then is null)
        {
            if (all.FirstOrDefault(m => m != me && m.Target.GameDir.Equals(c.SameSettingsFrom, StringComparison.OrdinalIgnoreCase)) is { } from && SameSettings.Plan(Dir(from), Dir(me), parts) is { Count: > 0 } first) Apply(first);
            return 0;
        }
        var n = 0;
        foreach (var m in all.Where(m => m != me && !open.Contains(m.Target.GameDir.ToUpperInvariant())))
            try { if (SameSettings.Plan(Dir(me), Dir(m), parts, then) is { Count: > 0 } p) { Apply(p); n++; } }
            catch (Exception e) when (SafeIo.IsExpected(e) || e is InvalidDataException) { s.Log.Error($"Settings of {m.Game.Title}", e); }
        return n;
    }
}
