using System.Diagnostics;
using SleekHub.Core.Games;
using SleekHub.Platform.Recording;

namespace SleekHub.App.Services;

/// <summary>Counts the pictures of a game for one minute and keeps the result. It waits until a game is in front, so it can be started before playing.</summary>
public sealed class FpsRunner(AppServices s)
{
    public const int Seconds = 60;
    private CancellationTokenSource? _stop;
    public bool Armed => _stop is not null;
    public string Status { get; private set; } = "";
    public double Percent { get; private set; }
    public event Action? Changed;
    /// <summary>A few words to show above the game.</summary>
    public event Action<string, bool>? Said;
    private void Tell(string status, double percent = 0) { (Status, Percent) = (status, percent); Changed?.Invoke(); }

    public void Stop() => _stop?.Cancel();
    /// <summary>Call from the main thread.</summary>
    public async Task StartAsync(string note)
    {
        if (Armed) return;
        using var stop = _stop = new();
        var ct = stop.Token;
        try
        {
            var until = DateTime.UtcNow.AddMinutes(30);
            while (true)
            {
                Tell("Waiting for a game. Start one, or go back to it.");
                (string Title, nint Window) g;
                while ((g = Front()).Window == 0)
                {
                    if (DateTime.UtcNow > until) { Said?.Invoke("The FPS test was stopped: no game came to the front", true); return; }
                    await Task.Delay(1000, ct);
                }
                Said?.Invoke("FPS test starts in 5 seconds", false);
                Tell($"{g.Title} is in front. Counting starts in a moment.");
                await Task.Delay(5000, ct);
                if (Front().Window != g.Window) continue;
                using var frames = FrameCounter.Of(g.Window);
                if (frames is null) { Said?.Invoke("Windows does not allow counting in this game", true); return; }
                var each = new List<double>();
                var clock = Stopwatch.StartNew();
                var (shown, at) = (frames.Shown, 0.0);
                while (each.Count < Seconds)
                {
                    await Task.Delay(1000, ct);
                    if (Front().Window != g.Window) break; // a menu of Windows in front slows a game down, which would spoil the number
                    var (n, t) = (frames.Shown, clock.Elapsed.TotalSeconds);
                    each.Add((n - shown) / (t - at));
                    (shown, at) = (n, t);
                    Tell($"Counting in {g.Title}", 100.0 * each.Count / Seconds);
                }
                if (each.Count < Seconds) { Said?.Invoke("You left the game. The FPS test starts again when you return", true); until = DateTime.UtcNow.AddMinutes(30); continue; }
                if (FpsTest.Of(each) is not var (average, low) || average < 1) { Said?.Invoke("This game did not show Windows any pictures. Borderless window mode usually helps", true); return; }
                s.FpsTests.Add(new(0, DateTime.UtcNow, g.Title, note, average, low, Seconds));
                Said?.Invoke($"FPS test done: {average:0} on average", false);
                return;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (Core.SafeIo.IsExpected(e) || e is Microsoft.Data.Sqlite.SqliteException or System.Runtime.InteropServices.COMException) { s.Log.Error("FPS test", e); Said?.Invoke("The FPS test did not work", true); }
        finally { _stop = null; Tell(""); }
    }
    private (string Title, nint Window) Front()
    {
        foreach (var r in s.Library.Running) if (GameWindow.InFront(r.Pids.ToHashSet()) is not 0 and var w) return (r.Game.Title, w);
        return default;
    }
}
