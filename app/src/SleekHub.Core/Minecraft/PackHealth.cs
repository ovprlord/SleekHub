using SleekHub.Core.Mods;

namespace SleekHub.Core.Minecraft;

public enum HealthKind { Problem, Memory, Updates, Old, Keys, Unknown, Crash, Space }
/// <param name="Weight">2 can stop the pack from starting, 1 is worth doing, 0 is only good to know.</param>
/// <param name="Problem">For <see cref="HealthKind.Problem"/>: what the mod check found.</param>
/// <param name="Lines">One line for each mod it is about.</param>
public sealed record HealthFinding(HealthKind Kind, int Weight, string Title, string Text, IReadOnlyList<HealthLine> Lines, ModProblem? Problem = null);
public sealed record HealthLine(string Name, string? Note, string? Url);

/// <summary>Everything the health check looks at. The network parts are empty when the sites could not be asked.</summary>
public sealed record PackFacts
{
    public IReadOnlyList<ModProblem> Problems { get; init; } = [];
    public MemoryAdvice? Memory { get; init; }
    public IReadOnlyList<ModUpdate> Updates { get; init; } = [];
    public IReadOnlyList<(KnownFile File, ModProject Project)> Projects { get; init; } = [];
    public IReadOnlyList<string> Unknown { get; init; } = [];
    public IReadOnlyList<KeyClash> Keys { get; init; } = [];
    public string? Crash { get; init; }
    public DateTime? CrashedUtc { get; init; }
    public long? FreeBytes { get; init; }
}

public static class PackHealth
{
    /// <summary>A mod whose page has been quiet for this long is called old.</summary>
    public static readonly TimeSpan Quiet = TimeSpan.FromDays(730);

    public static IReadOnlyList<HealthFinding> Judge(PackFacts f, DateTime nowUtc)
    {
        var l = new List<HealthFinding>();
        foreach (var p in f.Problems) l.Add(new(HealthKind.Problem, p.Kind is ModProblemKind.Missing or ModProblemKind.TurnedOff or ModProblemKind.Conflict or ModProblemKind.Duplicate ? 2 : 1, p.Title, p.Text, [], p));
        if (f.CrashedUtc is { } at && nowUtc - at < TimeSpan.FromDays(7)) l.Add(new(HealthKind.Crash, 1, $"It crashed {Format.Ago(at, nowUtc)}", f.Crash ?? "The crash report has more.", []));
        if (f.Memory is { ShouldChange: true } m) l.Add(new(HealthKind.Memory, m.CurrentMb is { } now && now < m.SuggestedMb ? 2 : 1, m.CurrentMb is { } n && n > m.SuggestedMb ? "It has more memory than it needs" : "It has too little memory", m.Text, []));
        if (f.FreeBytes is { } free && free < 3L << 30) l.Add(new(HealthKind.Space, free < 500L << 20 ? 2 : 1, "The drive is nearly full", $"{Format.Bytes(free)} are left. Worlds, shaders and backups need room.", []));
        if (f.Updates.Count > 0) l.Add(new(HealthKind.Updates, 1, f.Updates.Count == 1 ? "1 mod has an update" : $"{f.Updates.Count} mods have an update", "Updates often fix crashes. You can try them on a copy of the pack first.", [.. f.Updates.OrderBy(u => u.Title, StringComparer.CurrentCultureIgnoreCase).Select(u => new HealthLine(u.Title, $"{u.Current.VersionName} → {u.New.VersionName}", null))]));
        var old = f.Projects.Where(p => p.Project.UpdatedUtc is { } u && nowUtc - u > Quiet).DistinctBy(p => (p.Project.Source, p.Project.Id)).OrderBy(p => p.Project.UpdatedUtc).ToList();
        if (old.Count > 0) l.Add(new(HealthKind.Old, 1, old.Count == 1 ? "1 mod looks abandoned" : $"{old.Count} mods look abandoned", "Their authors have published nothing for more than two years. They can still work well. If the pack gives trouble, look here first.",
            [.. old.Select(p => new HealthLine(p.Project.Title, $"Last changed in {p.Project.UpdatedUtc!.Value.ToLocalTime():MMMM yyyy}", p.Project.PageUrl))]));
        var clash = f.Keys.Where(k => k.WhyFine is null).ToList();
        if (clash.Count > 0) l.Add(new(HealthKind.Keys, 1, clash.Count == 1 ? "1 key does two things" : $"{clash.Count} keys do more than one thing", "Only one of them reacts when you press the key.", [.. clash.Take(12).Select(k => new HealthLine(k.Key, string.Join(", ", k.Actions.Select(a => a.Name)), null))]));
        if (f.Unknown.Count > 0) l.Add(new(HealthKind.Unknown, 0, f.Unknown.Count == 1 ? "1 mod is not known to the sites" : $"{f.Unknown.Count} mods are not known to the sites", "They cannot be checked for updates. If you do not remember where they came from, be careful with them.", [.. f.Unknown.Select(u => new HealthLine(Path.GetFileName(u), null, null))]));
        return [.. l.OrderByDescending(x => x.Weight)];
    }

    public static string Verdict(IReadOnlyList<HealthFinding> l)
    {
        int bad = l.Count(x => x.Weight == 2), look = l.Count(x => x.Weight == 1);
        return bad > 0 ? bad == 1 ? "One thing can stop this pack" : $"{bad} things can stop this pack" : look > 0 ? look == 1 ? "It should run, with one thing to look at" : $"It should run, with {look} things to look at" : "Nothing wrong was found";
    }
}
