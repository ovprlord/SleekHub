using System.IO;
using SleekHub.Core;
using SleekHub.Core.Data;
using SleekHub.Core.Games;
using SleekHub.Platform;

namespace SleekHub.App.Services;

/// <summary>
/// Runs game sessions and remembers how loud each program should be. What a session changed is written down first, so it can be put back
/// even if SleekHub or Windows closes in between. The timer only runs while there is something to do.
/// </summary>
public sealed class PlaySessionRuns : IDisposable
{
    private readonly AppServices _s;
    private readonly object _gate = new();
    private readonly Timer _timer;
    private readonly VolumeKeeper _always = new();
    private VolumeKeeper _own = new();
    private Dictionary<string, int> _wanted = [];
    private bool _closed;
    public event Action? Changed;

    public PlaySessionRuns(AppServices s)
    {
        _s = s;
        _timer = new(_ => { try { lock (_gate) if (!_closed) Listen(); } catch (Exception e) { _s.Log.Error("Volume", e); } }, null, Timeout.Infinite, Timeout.Infinite); // nothing may escape a timer
        s.AppVolumes.Changed += Watch;
        s.Library.SessionEnded += (g, _) => { if (Current is { } t && t.Game == g.Id && t.Name.Length > 0) Task.Run(() => End(true)); };
    }

    public SessionTrace? Current => _s.Settings.Current.SessionToEnd;
    public bool On => Current is { Name.Length: > 0 };

    /// <summary>After SleekHub was closed in the middle of a session: puts the volume back, unless the game still runs. Programs stay open, since much time may have passed.</summary>
    public void Resume()
    {
        if (On && !(Current!.Game > 0 && _s.Library.Running.Any(r => r.Game.Id == Current.Game))) End(false);
        Watch();
    }
    private void Watch()
    {
        lock (_gate)
        {
            if (_closed) return;
            _wanted = _s.AppVolumes.All().ToDictionary(v => v.App, v => v.Percent);
            var on = _wanted.Count > 0 || Current is not null;
            _timer.Change(on ? 500 : Timeout.Infinite, on ? 5000 : Timeout.Infinite);
        }
    }

    private void Listen()
    {
        var apps = Volumes.Apps();
        var sounding = apps.Select(a => (a.Pid, App: AppVolumes.Key(a.File))).ToList();
        var t = Current;
        var mine = t?.VolumesSet ?? [];
        foreach (var (pid, _, percent) in _always.Step(sounding, _wanted.Where(w => !mine.ContainsKey(w.Key)).ToDictionary())) Volumes.Set(pid, percent);
        if (t is null) return;
        if (t.Name.Length > 0)
        {
            foreach (var (pid, app, percent) in _own.Step(sounding, mine))
            {
                if (!t.Volumes.ContainsKey(app)) { t = t with { Volumes = new(t.Volumes) { [app] = apps.First(a => a.Pid == pid).Percent } }; Keep(t); }
                Volumes.Set(pid, percent);
            }
            return;
        }
        // The session is over, but a program was closed before its volume could go back.
        PutBack(t, apps);
    }
    private void Keep(SessionTrace? t) => _s.Settings.Update(x => x.SessionToEnd = t);

    /// <summary>Only where the volume is still what the session set. Anything else was the user's own doing since.</summary>
    private void PutBack(SessionTrace t, IReadOnlyList<MixerApp> apps)
    {
        var left = new Dictionary<string, int>(t.Volumes);
        foreach (var g in apps.GroupBy(a => AppVolumes.Key(a.File)))
        {
            if (!left.Remove(g.Key, out var before)) continue;
            foreach (var a in g) if (t.VolumesSet?.GetValueOrDefault(g.Key) is { } set && Math.Abs(a.Percent - set) <= 1) Volumes.Set(a.Pid, before);
        }
        if (left.Count == 0 || DateTime.UtcNow - t.SinceUtc > TimeSpan.FromDays(14)) { Keep(null); Task.Run(Watch); }
        else if (left.Count != t.Volumes.Count || t.Name.Length > 0) Keep(t with { Name = "", Game = 0, Master = null, MasterSet = null, Close = [], Volumes = left });
    }

    /// <summary>Opens the session's programs and sets the volume. The game itself is started by the caller.</summary>
    /// <returns>What did not open, one line each.</returns>
    public IReadOnlyList<string> Begin(PlaySetup p)
    {
        if (On) End(true);
        var bad = new List<string>();
        lock (_gate)
        {
            var open = ProcessList.Read().Select(x => ProcessList.ImagePath(x.Pid)).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
            var close = new List<string>();
            var todo = p.Apps.Where(a => a.Launch.Kind != LaunchKind.Executable || !open.Contains(a.Launch.Target)).ToList();
            close.AddRange(todo.Where(a => a is { CloseAfter: true, Launch.Kind: LaunchKind.Executable }).Select(a => a.Launch.Target));
            var volumes = p.Apps.Where(a => a is { Volume: not null, Launch.Kind: LaunchKind.Executable }).DistinctBy(a => AppVolumes.Key(a.Launch.Target)).ToDictionary(a => AppVolumes.Key(a.Launch.Target), a => a.Volume!.Value);
            var before = p.Master is null ? null : Volumes.Master();
            // Written down before anything changes.
            var old = Current?.Volumes ?? [];
            Keep(new(p.Game ?? 0, p.Name, before, new(old), close, DateTime.UtcNow, p.Master, volumes));
            _own = new();
            if (p.Master is { } m && before is not null) Volumes.SetMaster(m);
            foreach (var a in todo)
                try { GameLauncher.Launch(a.Launch); }
                catch (Exception e) when (e is LaunchException || SafeIo.IsExpected(e)) { bad.Add($"{a.Name}: {e.Message}"); }
        }
        _s.Log.Info($"Game session {p.Name} started");
        Watch();
        Changed?.Invoke();
        return bad;
    }

    public void End(bool closeApps)
    {
        lock (_gate)
        {
            if (Current is not { Name.Length: > 0 } t) return;
            if (t is { Master: { } before, MasterSet: { } set } && Volumes.Master() is { } now && Math.Abs(now - set) <= 1) Volumes.SetMaster(before);
            PutBack(t, Volumes.Apps());
            if (closeApps) foreach (var f in t.Close) StartFactsReader.AskToClose(f);
            _s.Log.Info($"Game session {t.Name} ended");
        }
        Watch();
        Changed?.Invoke();
    }

    public void Dispose() { lock (_gate) _closed = true; _timer.Dispose(); }
}
