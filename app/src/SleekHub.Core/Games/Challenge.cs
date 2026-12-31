using System.Globalization;
using System.Text.Json;
using SleekHub.Core.Data;

namespace SleekHub.Core.Games;

public sealed record ChallengeGame(string Title, int Minutes);
/// <param name="Achievements">Reached in this month, from Steam's files, or null when there were none to read.</param>
public sealed record FriendMonth(string Name, DateOnly Month, int Minutes, int Days, int Games, int? Achievements, IReadOnlyList<ChallengeGame> Top, DateTime MadeUtc);
/// <param name="Values">In the order of the people. Null for someone whose file does not say.</param>
public sealed record ChallengeRow(string What, IReadOnlyList<int?> Values, bool Time)
{
    /// <summary>Who leads. More than one when it is a tie, nobody when all are at nothing.</summary>
    public IReadOnlyList<int> Best => Values.Max() is { } m && m > 0 ? [.. Enumerable.Range(0, Values.Count).Where(i => Values[i] == m)] : [];
}

/// <summary>Friends' months next to each other. Each month travels as a small file; nothing is sent anywhere by itself.</summary>
public sealed class Challenge(Database db)
{
    public const string Extension = ".sleekmonth";
    private const string Kind = "sleekhub-month";
    private const int MaxBytes = 200_000, MostTop = 30;
    private sealed record Wire(string? Format, string? Name, string? Month, int Minutes, int Days, int Games, int? Achievements, List<ChallengeGame?>? Top, DateTime Made);

    public static FriendMonth Mine(string name, DateOnly month, IEnumerable<PlaySession> sessions, IReadOnlyDictionary<long, string> titles, int? achievements, DateTime utc, TimeZoneInfo zone)
    {
        var r = MonthReview.For([.. sessions], [], month, zone);
        return new(name.Trim(), new(month.Year, month.Month, 1), (int)r.Total.TotalMinutes, r.DaysPlayed, r.Games.Count, achievements,
            [.. r.Games.OrderByDescending(g => g.Played).Where(g => titles.ContainsKey(g.GameId) && g.Played >= TimeSpan.FromMinutes(1)).Take(MostTop).Select(g => new ChallengeGame(titles[g.GameId], (int)g.Played.TotalMinutes))], utc);
    }

    public static string Write(FriendMonth m) => JsonSerializer.Serialize(new Wire(Kind, m.Name, m.Month.ToString("yyyy-MM", CultureInfo.InvariantCulture), m.Minutes, m.Days, m.Games, m.Achievements, [.. m.Top], m.MadeUtc), new JsonSerializerOptions { WriteIndented = true });

    /// <summary>The file comes from somebody else, so every number is kept within what a month can hold.</summary>
    public static FriendMonth Read(string text)
    {
        if (text.Length > MaxBytes) throw new InvalidDataException("That file is far too large for one month.");
        Wire? w;
        try { w = JsonSerializer.Deserialize<Wire>(text, new JsonSerializerOptions { MaxDepth = 6 }); }
        catch (JsonException e) { throw new InvalidDataException("That is not a month from SleekHub.", e); }
        if (w is not { Format: Kind, Name: not null, Month: not null } || !DateOnly.TryParseExact(w.Month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month)) throw new InvalidDataException("That is not a month from SleekHub.");
        var days = DateTime.DaysInMonth(month.Year, month.Month);
        int Time(int m) => Math.Clamp(m, 0, days * 24 * 60);
        var name = Clean(w.Name, 40);
        return new(name.Length > 0 ? name : "Friend", month, Time(w.Minutes), Math.Clamp(w.Days, 0, days), Math.Clamp(w.Games, 0, 10_000), w.Achievements is { } a ? Math.Clamp(a, 0, 100_000) : null,
            [.. (w.Top ?? []).Where(g => g?.Title is not null && Clean(g.Title, 200).Length > 0).Take(MostTop).Select(g => new ChallengeGame(Clean(g!.Title, 200), Time(g.Minutes)))], w.Made);
    }
    private static string Clean(string s, int most) => new string([.. s.Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != UnicodeCategory.Format).Take(most)]).Trim();

    public IReadOnlyList<FriendMonth> Friends(DateOnly month)
    {
        using var c = db.Open();
        using var cmd = Database.Cmd(c, "SELECT info FROM friend_months WHERE month=$m ORDER BY name", null, ("$m", month.ToString("yyyy-MM", CultureInfo.InvariantCulture)));
        using var r = cmd.ExecuteReader();
        var l = new List<FriendMonth>();
        while (r.Read()) try { l.Add(Read(r.GetString(0))); } catch (InvalidDataException) { }
        return l;
    }
    public IReadOnlyList<DateOnly> Months()
    {
        using var c = db.Open();
        using var cmd = Database.Cmd(c, "SELECT DISTINCT month FROM friend_months ORDER BY month DESC", null);
        using var r = cmd.ExecuteReader();
        var l = new List<DateOnly>();
        while (r.Read()) if (DateOnly.TryParseExact(r.GetString(0) + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) l.Add(d);
        return l;
    }
    /// <summary>A newer file from the same friend replaces the old one.</summary>
    public void Add(FriendMonth m)
    {
        using var c = db.Open();
        Database.Exec(c, "INSERT OR REPLACE INTO friend_months(name, month, info) VALUES($n,$m,$i)", null, ("$n", m.Name), ("$m", m.Month.ToString("yyyy-MM", CultureInfo.InvariantCulture)), ("$i", Write(m)));
    }
    public void Remove(string name, DateOnly month) { using var c = db.Open(); Database.Exec(c, "DELETE FROM friend_months WHERE name=$n AND month=$m", null, ("$n", name), ("$m", month.ToString("yyyy-MM", CultureInfo.InvariantCulture))); }

    /// <summary>The totals, then the games at least two people played, the most played first.</summary>
    public static IReadOnlyList<ChallengeRow> Compare(IReadOnlyList<FriendMonth> people)
    {
        var l = new List<ChallengeRow> { new("Time played", [.. people.Select(p => (int?)p.Minutes)], true), new("Days played", [.. people.Select(p => (int?)p.Days)], false), new("Different games", [.. people.Select(p => (int?)p.Games)], false) };
        if (people.Any(p => p.Achievements is not null)) l.Add(new("Achievements", [.. people.Select(p => p.Achievements)], false));
        var by = people.Select(p => p.Top.GroupBy(t => GameNight.Plain(t.Title)).Where(g => g.Key.Length > 0).ToDictionary(g => g.Key, g => (g.First().Title, Minutes: g.Sum(t => t.Minutes)))).ToList();
        l.AddRange(by.SelectMany(d => d.Keys).Distinct().Where(k => by.Count(d => d.ContainsKey(k)) > 1).OrderByDescending(k => by.Sum(d => d.GetValueOrDefault(k).Minutes)).Take(20)
            .Select(k => new ChallengeRow(by.First(d => d.ContainsKey(k))[k].Title, [.. by.Select(d => (int?)d.GetValueOrDefault(k).Minutes)], true)));
        return l;
    }
}
