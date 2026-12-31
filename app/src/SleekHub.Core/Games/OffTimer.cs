namespace SleekHub.Core.Games;

public enum OffWhen { Time, Downloads, Game }
public enum OffHow { ShutDown, Sleep }
public enum OffStep { None, Warn, Go }

/// <summary>
/// Decides when the PC may turn off: at a time, once Steam has nothing left to download, or once no game runs. It only decides; whoever asks acts.
/// Nothing is stored, so closing SleekHub ends it.
/// </summary>
public sealed class OffTimer
{
    /// <summary>Between the warning and the end, so there is always time to stop it.</summary>
    public static readonly TimeSpan Notice = TimeSpan.FromMinutes(2);
    private readonly Lock _gate = new();
    private DateTime? _quietSince;
    public bool On { get; private set; }
    public OffWhen When { get; private set; }
    public OffHow How { get; private set; }
    /// <summary>When it happens, once that is known.</summary>
    public DateTime? AtUtc { get; private set; }
    public bool Warned { get; private set; }
    public event Action? Changed;

    public void Start(OffWhen when, OffHow how, TimeSpan after, DateTime nowUtc)
    {
        lock (_gate) (On, When, How, AtUtc, Warned, _quietSince) = (true, when, how, when == OffWhen.Time ? nowUtc + after : null, false, null);
        Changed?.Invoke();
    }
    public void Stop()
    {
        lock (_gate) { if (!On) return; (On, AtUtc, Warned, _quietSince) = (false, null, false, null); }
        Changed?.Invoke();
    }
    public void Later(TimeSpan more, DateTime nowUtc)
    {
        lock (_gate) { if (!On) return; (AtUtc, When, Warned) = ((AtUtc ?? nowUtc) + more, OffWhen.Time, false); }
        Changed?.Invoke();
    }

    /// <param name="busy">For the two waiting kinds: whether something still downloads or runs.</param>
    public OffStep Tick(DateTime nowUtc, bool busy)
    {
        OffStep step;
        lock (_gate)
        {
            if (!On) return OffStep.None;
            if (When != OffWhen.Time)
            {
                if (busy) { var had = AtUtc is not null; (_quietSince, AtUtc, Warned) = (null, null, false); if (!had) return OffStep.None; step = OffStep.None; goto tell; }
                _quietSince ??= nowUtc;
                // Quiet for a minute first: Steam pauses between two downloads, and a launcher can restart a game.
                if (nowUtc - _quietSince < TimeSpan.FromMinutes(1)) return OffStep.None;
                AtUtc ??= nowUtc + Notice;
            }
            // A PC that slept past the time was not in use as planned, so it does not turn off the moment it wakes.
            if (nowUtc - AtUtc > TimeSpan.FromMinutes(5)) { (On, AtUtc, Warned) = (false, null, false); step = OffStep.None; }
            else if (nowUtc >= AtUtc && Warned) { (On, AtUtc, Warned) = (false, null, false); step = OffStep.Go; }
            else if (!Warned && AtUtc - nowUtc <= Notice) { Warned = true; if (AtUtc < nowUtc + TimeSpan.FromMinutes(1)) AtUtc = nowUtc + TimeSpan.FromMinutes(1); step = OffStep.Warn; }
            else return OffStep.None;
        }
        tell:
        Changed?.Invoke();
        return step;
    }
}
