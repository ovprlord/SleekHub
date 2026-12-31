using System.IO;
using SleekHub.Core;
using SleekHub.Core.Games;
using SleekHub.Core.Minecraft;
using SleekHub.Core.Mods;

namespace SleekHub.App.Services;

/// <summary>Keeps shared mod lists up to date, and looks whether a friend's list changed. It never installs anything.</summary>
public sealed class PackSync(AppServices s)
{
    public static readonly TimeSpan Every = TimeSpan.FromHours(6);
    private readonly SemaphoreSlim _one = new(1);
    private readonly Dictionary<string, string> _stamps = new(StringComparer.OrdinalIgnoreCase);

    public Game? GameOf(PackLink l) => s.Library.Games.FirstOrDefault(g => g is { Installed: true, Platform: GamePlatform.Prism or GamePlatform.Minecraft } && s.Minecraft.Resolve(g) is { } t && t.GameDir.Equals(l.GameDir, StringComparison.OrdinalIgnoreCase));

    /// <param name="only">One folder to look at now, whenever it was looked at last.</param>
    /// <returns>Lists that friends changed, and that the user has not been told about.</returns>
    public async Task<IReadOnlyList<PackLink>> RunAsync(string? only, CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            var news = new List<PackLink>();
            foreach (var l in s.PackLinks.All().Where(l => only is null || l.GameDir.Equals(only, StringComparison.OrdinalIgnoreCase)))
            {
                ct.ThrowIfCancellationRequested();
                if (l.File is not null) await WriteAsync(l, only is not null, ct);
                if (l.Url is null || only is null && l.CheckedUtc is { } at && DateTime.UtcNow - at < Every) continue;
                PackLink now;
                try
                {
                    var state = PackLinks.State(await PackLinks.FetchAsync(s.Http, l.Url, ct));
                    var isNew = state != l.Seen && state != l.Told;
                    now = l with { CheckedUtc = DateTime.UtcNow, Problem = null, Told = state };
                    if (isNew) news.Add(now);
                }
                catch (ModException e) { now = l with { CheckedUtc = DateTime.UtcNow, Problem = e.Message }; }
                // The user may have changed or removed the link while the site answered.
                if (s.PackLinks.Get(l.GameDir) is { } still && still.Url == l.Url) s.PackLinks.Save(now with { File = still.File, Seen = still.Seen });
            }
            return news;
        }
        finally { _one.Release(); }
    }

    private async Task WriteAsync(PackLink l, bool now, CancellationToken ct)
    {
        try
        {
            var g = GameOf(l);
            if (g is null || s.Minecraft.Resolve(g) is not { } t) { Tell("This modpack is no longer on this PC."); return; }
            if (s.Library.Running.Any(r => r.Game.Id == g.Id)) return; // later
            var files = new DirectoryInfo(Path.Combine(t.GameDir, "mods"));
            var stamp = files.Exists ? string.Join('|', files.EnumerateFiles().OrderBy(f => f.Name, StringComparer.Ordinal).Select(f => $"{f.Name} {f.Length} {f.LastWriteTimeUtc.Ticks}")) : "";
            if (!now && _stamps.GetValueOrDefault(l.GameDir) == stamp && File.Exists(l.File)) return;
            var side = await PackMatch.ReadAsync(s.Mods, t, ct);
            // Without the sites nothing is known about the mods, and a list without links would be of no use to a friend.
            if (side.List.Mods.Count > 0 && side.List.Mods.All(m => m.Source is null) && side.Problems.Count > 0) { Tell(side.Problems[0]); return; }
            if (PackLinks.Write(l.File!, side.List)) s.Log.Info($"Shared list of {l.Name} updated");
            _stamps[l.GameDir] = stamp;
            Tell(null);
        }
        catch (Exception e) when (e is ModException or InvalidDataException || SafeIo.IsExpected(e)) { s.Log.Error("Shared list", e); Tell(e.Message); }
        void Tell(string? problem) { if (s.PackLinks.Get(l.GameDir) is { } x && x.Problem != problem && x.Url is null) s.PackLinks.Save(x with { Problem = problem }); }
    }
}
