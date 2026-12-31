using SleekHub.Core.Data;

namespace SleekHub.Core.Games;

/// <param name="Keys">A shortcut that works everywhere, such as "Ctrl+Alt+1", or null.</param>
public sealed record Sound(long Id, string Name, string Path, string? Keys, int Volume);

/// <summary>The soundboard's list. The files stay where they are.</summary>
public sealed class Sounds(Database db)
{
    public static readonly string[] Kinds = [".mp3", ".wav", ".ogg", ".m4a", ".flac", ".wma", ".aac"];
    public event Action? Changed;

    public IReadOnlyList<Sound> All()
    {
        using var c = db.Open();
        using var cmd = Database.Cmd(c, "SELECT id, name, path, keys, volume FROM sounds ORDER BY id", null);
        using var r = cmd.ExecuteReader();
        var l = new List<Sound>();
        while (r.Read()) l.Add(new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), Math.Clamp(r.GetInt32(4), 0, 100)));
        return l;
    }
    /// <returns>How many were new.</returns>
    public int Add(IEnumerable<string> files)
    {
        var have = All().Select(s => s.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var n = 0;
        using (var c = db.Open())
            foreach (var f in files)
                if (Kinds.Contains(Path.GetExtension(f).ToLowerInvariant()) && have.Add(f)) n += Database.Exec(c, "INSERT INTO sounds(name, path) VALUES($n,$p)", null, ("$n", Path.GetFileNameWithoutExtension(f)), ("$p", f));
        if (n > 0) Changed?.Invoke();
        return n;
    }
    public void Save(Sound s)
    {
        using (var c = db.Open())
        {
            // One shortcut cannot play two sounds. The one that asked last gets it.
            if (s.Keys is not null) Database.Exec(c, "UPDATE sounds SET keys=NULL WHERE keys=$k AND id<>$i", null, ("$k", s.Keys), ("$i", s.Id));
            Database.Exec(c, "UPDATE sounds SET name=$n, keys=$k, volume=$v WHERE id=$i", null, ("$n", s.Name.Trim() is { Length: > 0 } n ? n : Path.GetFileNameWithoutExtension(s.Path)), ("$k", s.Keys), ("$v", s.Volume), ("$i", s.Id));
        }
        Changed?.Invoke();
    }
    public void Remove(long id) { using (var c = db.Open()) Database.Exec(c, "DELETE FROM sounds WHERE id=$i", null, ("$i", id)); Changed?.Invoke(); }
}
