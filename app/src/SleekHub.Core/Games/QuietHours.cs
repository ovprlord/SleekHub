namespace SleekHub.Core.Games;

/// <summary>Says that it is late: when the chosen hours begin during a game, when a game is started in them, and every half hour while it goes on.</summary>
public sealed class QuietHours
{
    public static readonly TimeSpan Again = TimeSpan.FromMinutes(30);
    private DateTime? _told;

    /// <param name="from">Minutes after midnight. Later than <paramref name="to"/> when the night is in between.</param>
    public static bool Within(DateTime now, int from, int to)
    {
        var m = (int)now.TimeOfDay.TotalMinutes;
        return from == to ? false : from < to ? m >= from && m < to : m >= from || m < to;
    }
    public bool Due(DateTime now, bool on, int from, int to, bool playing)
    {
        if (!on || !Within(now, from, to)) { _told = null; return false; }
        // Whoever stops for a while and comes back is told again, but not at every second start.
        if (!playing || _told is { } t && now - t < Again) return false;
        _told = now;
        return true;
    }
}
