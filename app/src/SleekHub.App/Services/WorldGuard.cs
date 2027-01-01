using System.IO;
using SleekHub.Core;
using SleekHub.Core.Games;
using SleekHub.Core.Minecraft;

namespace SleekHub.App.Services;

/// <summary>Copies worlds before something happens that could break them. A world that did not change since its last backup is not copied again.</summary>
public sealed class WorldGuard(AppServices s)
{
    private readonly SemaphoreSlim _one = new(1);
    private readonly Dictionary<long, DateTime> _seen = [];

    public bool On => s.Settings.Current.BackUpWorldsBeforeChanges;

    public IReadOnlyList<WorldDue> Due(IEnumerable<string> gameDirs, string? openedIn = null) => On ? [.. gameDirs.Distinct(StringComparer.OrdinalIgnoreCase).SelectMany(d => s.Worlds.Due(d, openedIn))] : [];

    /// <returns>What could not be copied, and why.</returns>
    public async Task<IReadOnlyList<string>> BackUpAsync(IReadOnlyList<WorldDue> due, IProgress<(WorldDue World, int Number, string Text)>? progress, CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            return await Task.Run(() =>
            {
                var bad = new List<string>();
                for (var i = 0; i < due.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var (w, n) = (due[i], i + 1);
                    progress?.Report((w, n, "Backing up…"));
                    try { s.Worlds.Create(w.GameDir, w.Folder, true, progress is null ? null : new Relay(t => progress.Report((w, n, t))), ct, before: true); }
                    catch (Exception e) when (SafeIo.IsExpected(e) || e is InvalidDataException or ArgumentException) { s.Log.Error("World backup before a change", e); bad.Add($"{w.Name}: {e.Message}"); }
                }
                return (IReadOnlyList<string>)bad;
            }, ct);
        }
        finally { _one.Release(); }
    }
    private sealed class Relay(Action<string> tell) : IProgress<string> { public void Report(string value) => tell(value); }

    /// <summary>The version an installation starts, where that is certain. The plain launcher can start any.</summary>
    public string? Version(Game g) => g.Platform is GamePlatform.Prism or GamePlatform.Minecraft && g.PlatformId != "java" ? s.Minecraft.Resolve(g)?.MinecraftVersion : null;

    /// <summary>A pack that was started in its own launcher: worlds its version would convert are copied while the game is still at its menu.</summary>
    public async Task LookAsync(Action<string, string> tell, CancellationToken ct)
    {
        foreach (var r in s.Library.Running.Where(r => r.Game.Platform is GamePlatform.Prism or GamePlatform.Minecraft))
        {
            lock (_seen) { if (_seen.GetValueOrDefault(r.Game.Id) == r.StartUtc) continue; _seen[r.Game.Id] = r.StartUtc; }
            if (!On) continue;
            await _one.WaitAsync(ct);
            try
            {
                if (Version(r.Game) is not { } v || s.Minecraft.Resolve(r.Game) is not { } t) continue;
                var done = new List<WorldDue>();
                foreach (var w in s.Worlds.Due(t.GameDir, v, ct)) if (s.Worlds.CreateUnopened(w, r.StartUtc, ct) is not null) done.Add(w);
                if (done.Count == 1) tell($"{done[0].Name} was backed up", done[0].Version is { } old ? $"Minecraft {old} saved it last, and {r.Game.Title} now runs {v}." : $"{r.Game.Title} now runs Minecraft {v}, and another version saved it last.");
                else if (done.Count > 1) tell($"{done.Count} worlds were backed up", $"{r.Game.Title} now runs Minecraft {v}, and another version saved them last.");
            }
            catch (Exception e) when (SafeIo.IsExpected(e) || e is InvalidDataException) { s.Log.Error("World backup at the start", e); }
            finally { _one.Release(); }
        }
    }
}
