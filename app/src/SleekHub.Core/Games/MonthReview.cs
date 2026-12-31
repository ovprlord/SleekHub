namespace SleekHub.Core.Games;

/// <summary>One month of play, next to the one before it.</summary>
/// <param name="New">Games first played in this month, as far as SleekHub was counting.</param>
public sealed record MonthReview(DateOnly Month, TimeSpan Total, TimeSpan Before, int Sessions, int DaysPlayed, IReadOnlyList<GameTotal> Games, IReadOnlyList<long> New, PlaySession? Longest, IReadOnlyList<DayTotal> Days, int Finished)
{
    public static MonthReview For(IEnumerable<PlaySession> all, IEnumerable<StatusEntry> status, DateOnly month, TimeZoneInfo zone)
    {
        month = new DateOnly(month.Year, month.Month, 1);
        DateOnly Day(DateTime utc) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone));
        static bool In(DateOnly d, DateOnly m) => d.Year == m.Year && d.Month == m.Month;
        static TimeSpan Sum(IEnumerable<PlaySession> l) => new(l.Sum(s => s.Length.Ticks));
        var s = all.Where(x => x.Length > TimeSpan.Zero).Select(x => (S: x, Day: Day(x.StartUtc))).ToList();
        var now = s.Where(x => In(x.Day, month)).ToList();
        var first = s.GroupBy(x => x.S.GameId).ToDictionary(g => g.Key, g => g.Min(x => x.Day));
        var days = DateTime.DaysInMonth(month.Year, month.Month);
        return new(month, Sum(now.Select(x => x.S)), Sum(s.Where(x => In(x.Day, month.AddMonths(-1))).Select(x => x.S)), now.Count, now.Select(x => x.Day).Distinct().Count(),
            [.. now.GroupBy(x => x.S.GameId).Select(g => new GameTotal(g.Key, Sum(g.Select(x => x.S)), g.Count())).OrderByDescending(g => g.Played)],
            // In the very first month everything would be new, which says nothing.
            s.Count > 0 && s.Min(x => x.Day) < month ? [.. first.Where(f => In(f.Value, month)).Select(f => f.Key)] : [],
            now.Count == 0 ? null : now.MaxBy(x => x.S.Length).S,
            [.. Enumerable.Range(0, days).Select(i => new DayTotal(month.AddDays(i), Sum(now.Where(x => x.Day == month.AddDays(i)).Select(x => x.S))))],
            status.Count(x => x.Status == PlayStatus.Finished && In(Day(x.SinceUtc), month)));
    }
    /// <summary>"3 h more than in November", or null when there is nothing to compare with.</summary>
    public string? Compared()
    {
        if (Before <= TimeSpan.Zero) return null;
        var d = Total - Before;
        var name = Month.AddMonths(-1).ToString("MMMM");
        return Math.Abs(d.TotalMinutes) < 30 ? $"About as much as in {name}" : d > TimeSpan.Zero ? $"{Format.Playtime(d)} more than in {name}" : $"{Format.Playtime(-d)} less than in {name}";
    }
}
