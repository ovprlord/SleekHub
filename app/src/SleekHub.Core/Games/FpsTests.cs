using SleekHub.Core.Data;

namespace SleekHub.Core.Games;

/// <param name="Low">The average of the slowest tenth of the seconds: what stutter feels like.</param>
public sealed record FpsTest(long Id, DateTime AtUtc, string Game, string Note, double Average, double Low, int Seconds)
{
    /// <param name="perSecond">Pictures in each second.</param>
    public static (double Average, double Low)? Of(IReadOnlyList<double> perSecond)
    {
        if (perSecond.Count < 5) return null;
        var slow = perSecond.Order().Take(Math.Max(1, perSecond.Count / 10)).Average();
        return (perSecond.Average(), slow);
    }
    /// <summary>The same scene twice never gives the same number. Less than this is no result.</summary>
    public static bool Same(double a, double b) => Math.Abs(a - b) < Math.Max(2, Math.Max(a, b) * 0.03);
}

/// <summary>Frames per second in a game, before and after a change. Newest first.</summary>
public sealed class FpsTests(Database db)
{
    public IReadOnlyList<FpsTest> All()
    {
        using var c = db.Open();
        using var cmd = Database.Cmd(c, "SELECT id, at_utc, game, note, average, low, seconds FROM fps_tests ORDER BY at_utc DESC, id DESC", null);
        using var r = cmd.ExecuteReader();
        var l = new List<FpsTest>();
        while (r.Read()) l.Add(new(r.GetInt64(0), Database.Date(r.GetString(1)), r.GetString(2), r.GetString(3), r.GetDouble(4), r.GetDouble(5), r.GetInt32(6)));
        return l;
    }
    public void Add(FpsTest t)
    {
        using var c = db.Open();
        Database.Exec(c, "INSERT INTO fps_tests(at_utc, game, note, average, low, seconds) VALUES($a,$g,$n,$v,$l,$s)", null, ("$a", Database.Iso(t.AtUtc)), ("$g", t.Game), ("$n", t.Note), ("$v", t.Average), ("$l", t.Low), ("$s", t.Seconds));
    }
    public void Remove(long id) { using var c = db.Open(); Database.Exec(c, "DELETE FROM fps_tests WHERE id=$i", null, ("$i", id)); }
}
