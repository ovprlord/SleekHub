namespace SleekHub.Core.Games;

/// <summary>A knockout tournament. Whoever has no opponent in the first round goes through.</summary>
public sealed class Bracket
{
    public sealed class Match { public string? A { get; internal set; } public string? B { get; internal set; } public string? Winner { get; internal set; } public bool Free { get; internal set; } }
    public IReadOnlyList<IReadOnlyList<Match>> Rounds { get; }
    public string? Champion => Rounds[^1][0].Winner;

    public Bracket(IReadOnlyList<string> players)
    {
        if (players.Count < 2) throw new ArgumentException("A tournament needs two players.");
        var size = 2; while (size < players.Count) size *= 2;
        var rounds = new List<IReadOnlyList<Match>>();
        for (var n = size / 2; n >= 1; n /= 2) rounds.Add([.. Enumerable.Range(0, n).Select(_ => new Match())]);
        Rounds = rounds;
        // The free places are spread out, so no match is between two of them.
        var first = Rounds[0]; var next = 0; var free = size - players.Count;
        for (var i = 0; i < first.Count; i++)
        {
            first[i].A = players[next++];
            if (i < free) first[i].Free = true; else first[i].B = players[next++];
        }
        for (var i = 0; i < free; i++) Win(0, i, true);
    }

    public bool CanWin(int round, int match, bool a) => Rounds[round][match] is var m && !m.Free && m.A is not null && m.B is not null && (a ? m.A : m.B) is not null;

    /// <summary>Sends one side on. Choosing the other side later takes back what followed from it.</summary>
    public void Win(int round, int match, bool a)
    {
        var m = Rounds[round][match];
        var who = a ? m.A : m.B;
        if (who is null || m.Winner == who) return;
        m.Winner = who;
        while (round + 1 < Rounds.Count)
        {
            var n = Rounds[++round][match / 2];
            if (match % 2 == 0) n.A = who; else n.B = who;
            match /= 2;
            if (n.Winner is null) break;
            (n.Winner, who) = (null, null);
        }
    }
}

public static class Teams
{
    /// <summary>One name a line, or separated by commas. The same name twice gets a number.</summary>
    public static IReadOnlyList<string> Names(string text)
    {
        var l = new List<string>();
        foreach (var n in text.Split(['\n', '\r', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var name = n; for (var i = 2; l.Contains(name, StringComparer.CurrentCultureIgnoreCase); i++) name = $"{n} {i}";
            l.Add(name);
        }
        return [.. l.Take(64)];
    }
    public static IReadOnlyList<string> Mix(IReadOnlyList<string> names, Random r) { var a = names.ToArray(); r.Shuffle(a); return a; }
    /// <summary>Sizes differ by one at most.</summary>
    public static IReadOnlyList<IReadOnlyList<string>> Split(IReadOnlyList<string> names, int teams) =>
        [.. Enumerable.Range(0, Math.Clamp(teams, 1, Math.Max(1, names.Count))).Select(t => names.Where((_, i) => i % Math.Clamp(teams, 1, names.Count) == t).ToList())];
}
