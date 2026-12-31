using System.Globalization;
using System.Text.RegularExpressions;
using SleekHub.Core.Data;

namespace SleekHub.Core.Games;

/// <summary>A note with a title and text, one thing to do, or a place in a world.</summary>
public enum NoteKind { Note, Todo, Place }
/// <param name="Text">For a place: its coordinates, or whatever the user wrote instead.</param>
public sealed record GameNote(long Id, long GameId, NoteKind Kind, string Title, string Text, bool Done, DateTime AddedUtc);

/// <summary>What the user writes down about their games.</summary>
public sealed partial class GameNotes(Database db)
{
    public const int MostText = 20_000, MostTitle = 200;

    public IReadOnlyList<GameNote> Of(long game)
    {
        using var c = db.Open();
        using var cmd = Database.Cmd(c, "SELECT id, game_id, kind, title, text, done, added_utc FROM game_notes WHERE game_id=$g ORDER BY done, id", null, ("$g", game));
        using var r = cmd.ExecuteReader();
        var l = new List<GameNote>();
        while (r.Read()) if (Enum.TryParse<NoteKind>(r.GetString(2), out var k)) l.Add(new(r.GetInt64(0), r.GetInt64(1), k, r.GetString(3), r.GetString(4), r.GetInt64(5) != 0, Database.Date(r.GetString(6))));
        return l;
    }
    /// <summary>For each game with open things to do: how many.</summary>
    public IReadOnlyDictionary<long, int> Open()
    {
        using var c = db.Open();
        using var cmd = Database.Cmd(c, "SELECT game_id, COUNT(*) FROM game_notes WHERE kind='Todo' AND done=0 GROUP BY game_id", null);
        using var r = cmd.ExecuteReader();
        var d = new Dictionary<long, int>();
        while (r.Read()) d[r.GetInt64(0)] = r.GetInt32(1);
        return d;
    }
    public GameNote Add(long game, NoteKind kind, string title, string text, DateTime utc)
    {
        (title, text) = (Cut(title.Trim(), MostTitle), Cut(text, MostText));
        using var c = db.Open();
        var id = Convert.ToInt64(Database.Scalar(c, "INSERT INTO game_notes(game_id, kind, title, text, added_utc) VALUES($g,$k,$t,$x,$a) RETURNING id", null, ("$g", game), ("$k", kind.ToString()), ("$t", title), ("$x", text), ("$a", Database.Iso(utc))), CultureInfo.InvariantCulture);
        return new(id, game, kind, title, text, false, utc);
    }
    public void Save(GameNote n)
    {
        using var c = db.Open();
        Database.Exec(c, "UPDATE game_notes SET title=$t, text=$x, done=$d WHERE id=$i", null, ("$t", Cut(n.Title.Trim(), MostTitle)), ("$x", Cut(n.Text, MostText)), ("$d", n.Done ? 1 : 0), ("$i", n.Id));
    }
    public void Remove(long id) { using var c = db.Open(); Database.Exec(c, "DELETE FROM game_notes WHERE id=$i", null, ("$i", id)); }
    private static string Cut(string s, int most) => s.Length > most ? s[..most] : s;

    /// <summary>Two or three whole numbers, as Minecraft and others write a place: "120 64 -300", "x: 120, z: -300", "120/64/-300".</summary>
    public static (int X, int? Y, int Z)? Place(string text)
    {
        var n = Number().Matches(text).Select(m => double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && Math.Abs(v) < 40_000_000 ? (int?)Math.Floor(v) : null).ToList();
        return n switch { [{ } x, { } z] => (x, null, z), [{ } x, { } y, { } z] => (x, y, z), _ => null };
    }
    [GeneratedRegex(@"(?<![\w.])-?\d+(\.\d+)?(?![\w])")] private static partial Regex Number();
}
