using SleekHub.Core.Data;

namespace SleekHub.Core.Games;

/// <summary>How long games take, as the user looked it up or guessed. No website offers this for other programs to read.</summary>
public sealed class GameLengths(Database db)
{
    public const int Most = 5000 * 60;
    public IReadOnlyDictionary<long, int> All()
    {
        using var c = db.Open();
        using var cmd = Database.Cmd(c, "SELECT game_id, minutes FROM game_lengths", null);
        using var r = cmd.ExecuteReader();
        var d = new Dictionary<long, int>();
        while (r.Read()) d[r.GetInt64(0)] = r.GetInt32(1);
        return d;
    }
    public void Set(long game, int? minutes)
    {
        using var c = db.Open();
        if (minutes is not > 0) Database.Exec(c, "DELETE FROM game_lengths WHERE game_id=$g", null, ("$g", game));
        else Database.Exec(c, "INSERT OR REPLACE INTO game_lengths(game_id, minutes) VALUES($g,$m)", null, ("$g", game), ("$m", Math.Min(minutes.Value, Most)));
    }
}

/// <param name="Left">Null when nobody said how long the game takes.</param>
/// <param name="Done">Null when the plan has no pace yet, or the length is not known.</param>
public sealed record PlanRow(Game Game, PlayStatus Status, int? Minutes, TimeSpan? Left, double Part, DateOnly? Done)
{
    /// <summary>Played longer than the game was said to take.</summary>
    public bool Over => Minutes is { } m && Left == TimeSpan.Zero && Game.Playtime.TotalMinutes >= m;
}
public sealed record PlanResult(IReadOnlyList<PlanRow> Rows, TimeSpan Left, int Unknown, DateOnly? Done, PlanRow? First);

/// <summary>Unfinished games one after another, at the pace the user really plays.</summary>
public static class PlayPlan
{
    /// <summary>Hours a week over the last eight weeks, or fewer when SleekHub has not been counting that long. Null with too little to go by.</summary>
    public static double? HoursAWeek(IEnumerable<PlaySession> sessions, DateTime nowUtc)
    {
        var l = sessions.Where(s => s.Length > TimeSpan.Zero && s.StartUtc <= nowUtc && s.StartUtc >= nowUtc.AddDays(-56)).ToList();
        if (l.Count == 0) return null;
        var weeks = Math.Max(1, (nowUtc - l.Min(s => s.StartUtc)).TotalDays / 7);
        var h = l.Sum(s => s.Length.TotalHours) / weeks;
        return h < 0.25 ? null : h;
    }

    /// <summary>Begun games come first, and among them the one with the least left. Games without a length follow at the end.</summary>
    public static PlanResult Make(IEnumerable<Game> games, IReadOnlyDictionary<long, StatusEntry> status, IReadOnlyDictionary<long, int> lengths, double? hoursAWeek, DateOnly today)
    {
        var rows = new List<PlanRow>();
        foreach (var g in games.Where(g => !g.Hidden))
        {
            var s = status.GetValueOrDefault(g.Id)?.Status ?? PlayStatus.None;
            int? m = lengths.TryGetValue(g.Id, out var v) ? v : null;
            // Without a word from the user a game counts only once its length is known. Many games have no end at all.
            if (s is PlayStatus.Finished or PlayStatus.Dropped || (s == PlayStatus.None && m is null)) continue;
            TimeSpan? left = m is { } n ? TimeSpan.FromMinutes(Math.Max(0, n - g.Playtime.TotalMinutes)) : null;
            rows.Add(new(g, s, m, left, m is { } all ? Math.Clamp(g.Playtime.TotalMinutes / all, 0, 1) : 0, null));
        }
        rows = [.. rows.OrderBy(r => r.Left is null).ThenByDescending(r => r.Status == PlayStatus.Playing || r.Part > 0.05).ThenBy(r => r.Left).ThenBy(r => r.Game.Title, StringComparer.CurrentCultureIgnoreCase)];
        double hours = 0;
        for (var i = 0; i < rows.Count && rows[i].Left is { } l; i++)
        {
            hours += l.TotalHours;
            if (hoursAWeek is { } pace && hours / pace < 520) rows[i] = rows[i] with { Done = today.AddDays((int)Math.Ceiling(hours / pace * 7)) };
        }
        var known = rows.Where(r => r.Left is not null).ToList();
        return new(rows, TimeSpan.FromHours(hours), rows.Count - known.Count, known.LastOrDefault()?.Done, known.FirstOrDefault(r => r.Left > TimeSpan.Zero && r.Game.Installed) ?? known.FirstOrDefault(r => r.Left > TimeSpan.Zero));
    }
}

/// <param name="Idle">Days since it was played, or since it turned up here when it never was.</param>
public sealed record SpaceRow(Game Game, long Bytes, int Idle, bool Never);

/// <summary>Big games nobody has touched for a while, and which of them would make the room that is needed.</summary>
public static class SpaceAdvice
{
    public static IReadOnlyList<SpaceRow> Rows(IEnumerable<(Game Game, long Bytes)> games, DateTime nowUtc, int idleDays) =>
        [.. games.Where(x => x.Bytes > 0).Select(x => new SpaceRow(x.Game, x.Bytes, (int)Math.Max(0, (nowUtc - (x.Game.LastPlayedUtc ?? x.Game.AddedUtc)).TotalDays), x.Game.LastPlayedUtc is null))
            .Where(r => r.Idle >= idleDays && !r.Game.Favorite).OrderByDescending(Weight)];
    // A game twice as big or left alone twice as long is twice as good a candidate, but a year and five years are nearly the same.
    private static double Weight(SpaceRow r) => r.Bytes * Math.Log2(1 + r.Idle / 30.0);

    /// <summary>As few games as possible that together make this much room, starting with the best candidates.</summary>
    public static IReadOnlyList<SpaceRow> Enough(IReadOnlyList<SpaceRow> rows, long want)
    {
        if (want <= 0) return [];
        var l = new List<SpaceRow>();
        foreach (var r in rows) { if (l.Sum(x => x.Bytes) >= want) break; l.Add(r); }
        // The last one may have made an earlier, smaller one unnecessary.
        foreach (var r in l.OrderBy(x => x.Bytes).ToList()) if (l.Sum(x => x.Bytes) - r.Bytes >= want) l.Remove(r);
        return l;
    }
}
