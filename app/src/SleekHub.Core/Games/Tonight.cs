namespace SleekHub.Core.Games;

public sealed record TonightPick(Game Game, string Why, double Score);

/// <summary>What fits the time there is tonight, from what is installed, how long sessions with each game usually are and what is not finished.</summary>
public static class Tonight
{
    /// <param name="minutes">How long there is to play.</param>
    /// <param name="skip">Games already turned down.</param>
    /// <param name="chance">Between 0 and 1 for each game, so two evenings are not the same.</param>
    public static IReadOnlyList<TonightPick> Pick(IEnumerable<Game> games, IEnumerable<PlaySession> sessions, IReadOnlyDictionary<long, StatusEntry> status, int minutes, DateTime nowUtc, IReadOnlySet<long> skip, Func<long, double> chance, int count = 3)
    {
        // The middle session says more than the average: one night of twelve hours would spoil that.
        var usual = sessions.Where(s => s.Length > TimeSpan.FromMinutes(3)).GroupBy(s => s.GameId).ToDictionary(g => g.Key, g => { var l = g.Select(s => s.Length.TotalMinutes).Order().ToList(); return (Mid: l[l.Count / 2], Count: l.Count); });
        var l = new List<TonightPick>();
        foreach (var g in games)
        {
            if (!g.Installed || g.Hidden || skip.Contains(g.Id)) continue;
            var s = status.GetValueOrDefault(g.Id)?.Status ?? PlayStatus.None;
            if (s is PlayStatus.Finished or PlayStatus.Dropped) continue;
            var score = chance(g.Id) * 1.5;
            var why = new List<(double Weight, string Text)>();
            void Say(double w, string t) { score += w; why.Add((w, t)); }
            if (s == PlayStatus.Playing) Say(3, "You are in the middle of it.");
            if (s == PlayStatus.WantToPlay) Say(2.5, "You wanted to play this.");
            if (g.Favorite) Say(1.2, "It is one of your favourites.");
            if (usual.TryGetValue(g.Id, out var u) && u.Count >= 2)
            {
                if (u.Mid <= minutes * 1.15) Say(minutes < 60 ? 2.2 : 1.4, $"You usually play it for {Format.Playtime(TimeSpan.FromMinutes(Math.Max(5, Math.Round(u.Mid / 5) * 5)))}.");
                else score -= Math.Min(3, u.Mid / minutes);
            }
            else if (minutes >= 120 && g.Playtime < TimeSpan.FromMinutes(30)) Say(1.6, "Enough time to start something new.");
            if (g.LastPlayedUtc is { } last)
            {
                var days = (nowUtc - last).TotalDays;
                if (days < 0.5) score -= 1;
                else if (days is >= 1 and <= 7) Say(1.3, "You played it this week.");
                else if (days > 60 && g.Playtime > TimeSpan.FromHours(2)) Say(1, $"You last played it {Format.Ago(last)}.");
            }
            l.Add(new(g, why.Count == 0 ? "You have not played it much yet." : why.MaxBy(w => w.Weight).Text, score));
        }
        return [.. l.OrderByDescending(p => p.Score).Take(count)];
    }
}
