using System.Diagnostics;
using System.IO;
using SleekHub.App.ViewModels;
using SleekHub.Core;
using SleekHub.Core.Games;
using SleekHub.Core.Minecraft;
using SleekHub.Platform.Recording;

namespace SleekHub.App.Services;

/// <summary>
/// Tries settings of a modpack one after the other: writes them, opens the game, counts its pictures for a minute and waits until the user closes it.
/// The settings as they were are kept in the database and come back when it ends, whatever happens in between.
/// </summary>
public sealed class PackTuner(AppServices s)
{
    private CancellationTokenSource? _stop;
    private readonly SemaphoreSlim _settle = new(1);
    public bool Running => _stop is not null;
    public MatchInstall? Pack { get; private set; }
    public int Goal { get; private set; }
    public IReadOnlyList<TuneStep> Steps { get; private set; } = [];
    /// <summary>The settings before the first try.</summary>
    public IReadOnlyDictionary<string, string> Before { get; private set; } = new Dictionary<string, string>();
    public List<TuneResult> Results { get; } = [];
    public int Step { get; private set; }
    public string Status { get; private set; } = "";
    public double Percent { get; private set; }
    public string? Problem { get; private set; }
    /// <summary>Whether the last run came to its end, so that there is something to choose.</summary>
    public bool Finished { get; private set; }
    public event Action? Changed;
    /// <summary>The run is over and there is something to read.</summary>
    public event Action? Ended;
    /// <summary>Until when a game that was told to open may still appear. Settings put back before that would be overwritten when it closes.</summary>
    private DateTime _opening;
    private void Tell(string status, double percent = 0) { (Status, Percent) = (status, percent); Changed?.Invoke(); }

    public void Stop() => _stop?.Cancel();
    private bool Open(Game g) { var on = s.Library.Running.Any(r => r.Game.Id == g.Id); if (on) _opening = default; return on; }
    private nint Front(Game g) => s.Library.Running.FirstOrDefault(r => r.Game.Id == g.Id) is { } r ? GameWindow.InFront(r.Pids.ToHashSet()) : 0;
    public static bool PrismOpen()
    {
        var l = Process.GetProcessesByName("prismlauncher").Concat(Process.GetProcessesByName("MultiMC")).ToList();
        foreach (var p in l) p.Dispose();
        return l.Count > 0;
    }

    /// <param name="world">The folder of the world to open, or null when the user opens one.</param>
    /// <param name="play">Opens the game. Call from the main thread, like this.</param>
    public async Task RunAsync(MatchInstall pack, string? world, int goal, IReadOnlyList<TuneStep> steps, Func<LaunchSpec?, Task<bool>> play)
    {
        if (Running) return;
        using var stop = _stop = new();
        var ct = stop.Token;
        var g = pack.Game;
        var dir = pack.Target.GameDir;
        (Pack, Goal, Steps, Step, Problem, Finished) = (pack, goal, steps, 0, null, false);
        Results.Clear();
        try
        {
            if (Owes) Tell("Your old settings come back as soon as Minecraft and Prism Launcher are closed.");
            await SettleAsync(ct); // Of an earlier run.
            var prism = await Task.Run(() => s.Minecraft.FindPrism(g), ct);
            var debt = await Task.Run(() => new TuneDebt(g.Id, dir, prism?.Instance.Dir, PackTune.Touched(SameSettings.Read(dir), steps), null), ct);
            Before = debt.Before;
            await Task.Run(() => PackTune.Save(s.Database, debt), ct);
            for (var i = 0; i < steps.Count; i++)
            {
                Step = i;
                var step = steps[i];
                if (step.MemoryMb is { } mb && debt is { Memory: null, InstanceDir: { } inst })
                {
                    while (PrismOpen()) { Tell("Close Prism Launcher for a moment. It would write its own copy of the memory setting back."); await Task.Delay(1500, ct); }
                    // Noted before the file changes, so the way back is known even if the PC goes down now.
                    debt = debt with { Memory = PackMemory.Look(inst) };
                    PackTune.Save(s.Database, debt);
                    PackMemory.Set(inst, mb);
                }
                await Task.Run(() => SameSettings.SetLines(dir, PackTune.Lines(debt.Before, step, true)), ct);
                Tell("Opening Minecraft…");
                var since = DateTime.UtcNow;
                var spec = world is not null && prism is var (install, x) && PrismService.SupportsJoinWorld(install, x) ? PrismService.JoinWorld(install, x.Id, world) : null;
                if (!await play(spec)) { Problem = "Minecraft did not open, so the test stopped."; return; }
                _opening = DateTime.UtcNow.AddMinutes(3);
                await WaitForWorldAsync(g, dir, since, spec is not null, ct);
                if (await CountAsync(g, ct) is not var (average, low)) return;
                Results.Add(new(i, average, low));
                s.FpsTests.Add(new(0, DateTime.UtcNow, g.Title, $"{Controls.Words.Say("Modpack tuner")}: {Controls.Words.Say(step.Name)}", average, low, FpsRunner.Seconds));
                var last = i == steps.Count - 1 || PackTune.Reaches(Results[^1], goal);
                s.FpsRun.Say(last ? "That was the last one. Close Minecraft to see the result." : "Done. Close Minecraft, and the next try opens by itself.");
                Tell(last ? "That was the last one. Close Minecraft to see the result." : "Close Minecraft, and the next try opens by itself.");
                await WaitForCloseAsync(g, ct);
                if (last) break;
            }
            Finished = true;
        }
        catch (OperationCanceledException) { }
        catch (Closed) { Problem = "Minecraft was closed before the minute was over, so the test stopped."; }
        catch (Exception e) when (SafeIo.IsExpected(e) || e is TimeoutException or Microsoft.Data.Sqlite.SqliteException or System.Runtime.InteropServices.COMException) { s.Log.Error("Modpack tuner", e); Problem = e.Message; }
        finally
        {
            if (PackTune.Load(s.Database) is not null) _ = SettleAsync(CancellationToken.None);
            _stop = null;
            Tell("");
            if (Finished || Problem is not null) Ended?.Invoke();
        }
    }

    private sealed class Closed : Exception;
    private async Task WaitForWorldAsync(Game g, string dir, DateTime since, bool joins, CancellationToken ct)
    {
        var seen = false;
        var until = DateTime.UtcNow.AddMinutes(30);
        while (true)
        {
            var world = await Task.Run(() => PackTune.InWorld(dir, since), ct);
            if (DateTime.UtcNow > until) throw new TimeoutException("No world was opened for half an hour, so the test stopped.");
            var open = Open(g);
            if (seen && !open) throw new Closed();
            seen |= open;
            if (seen && world) return; // a quick game can be in its world before the library has noticed it
            Tell(!seen ? "Minecraft is starting…" : joins ? "Waiting for the world to open…" : "Open your test world. Use the same one each time.");
            await Task.Delay(2000, ct);
        }
    }

    private async Task<(double, double)?> CountAsync(Game g, CancellationToken ct)
    {
        while (true)
        {
            nint w;
            while ((w = Front(g)) == 0)
            {
                if (!Open(g)) throw new Closed();
                Tell("Go back to Minecraft. Counting needs the game in front.");
                await Task.Delay(1000, ct);
            }
            // The land around the player is still being built for a while.
            s.FpsRun.Say("Stand still and look at the same place each time. Counting starts in 30 seconds.");
            for (var n = 30; n > 0 && Front(g) == w; n--) { Tell($"Counting starts in {n} seconds. Stand still and look at the same place each time."); await Task.Delay(1000, ct); }
            if (Front(g) != w) continue;
            s.FpsRun.Say("Counting for one minute");
            var r = await FpsRunner.CountAsync(w, () => Front(g), p => Tell("Counting…", p), ct);
            switch (r.End)
            {
                case FpsRunner.CountEnd.Done: return (r.Average, r.Low);
                case FpsRunner.CountEnd.NotAllowed: Problem = "Windows does not allow counting in this game"; return null;
                case FpsRunner.CountEnd.Nothing: Problem = "This game did not show Windows any pictures. Borderless window mode usually helps"; return null;
                default: s.FpsRun.Say("You left the game. Counting starts again when you return.", true); break;
            }
        }
    }

    private async Task WaitForCloseAsync(Game g, CancellationToken ct)
    {
        while (Open(g)) await Task.Delay(1000, ct);
        await Task.Delay(3000, ct); // it writes its settings at the very end
    }

    /// <summary>Puts back what an unfinished run left behind, as soon as the game and, for the memory, Prism are closed.</summary>
    public async Task SettleAsync(CancellationToken ct)
    {
        try
        {
            await _settle.WaitAsync(ct);
            try
            {
                while (await Task.Run(() => PackTune.Load(s.Database), ct) is { } d)
                {
                    bool Free() { var on = s.Library.Running.Any(r => r.Game.Id == d.GameId); if (on) _opening = default; return !on && DateTime.UtcNow >= _opening && (d.Memory is null || !PrismOpen()); }
                    if (Free())
                    {
                        await Task.Delay(3000, ct);
                        if (!Free()) continue;
                        await Task.Run(() => { PackTune.Settle(d); PackTune.Save(s.Database, null); }, ct);
                        s.Log.Info($"Modpack tuner: the settings in {d.GameDir} are as they were");
                        Changed?.Invoke();
                        return;
                    }
                    await Task.Delay(3000, ct);
                }
            }
            finally { _settle.Release(); }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested || _stop is null) { }
        catch (Exception e) when (SafeIo.IsExpected(e) || e is Microsoft.Data.Sqlite.SqliteException) { s.Log.Error("Modpack tuner, putting the settings back", e); Problem = e.Message; Changed?.Invoke(); }
    }
    /// <summary>Whether the old settings are still waiting to be put back.</summary>
    public bool Owes => PackTune.Load(s.Database) is not null;
}
