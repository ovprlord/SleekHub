using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

namespace SleekHub.Core.Data;

/// <summary>
/// SleekHub on a USB stick: with a file called portable.txt beside it, it keeps its data in a folder beside it too. What it changed or measured on one PC
/// must never be undone or shown on another, so that part is kept apart for each PC.
/// </summary>
public static class Portable
{
    public const string Marker = "portable.txt", Folder = "SleekHub data";
    /// <summary>In the settings, but true for one PC only. The CurseForge key is locked to a Windows account.</summary>
    private static readonly string[] SettingsOfPc = [nameof(AppSettings.CurseForgeKeyProtected), nameof(AppSettings.PowerSchemeToRestore), nameof(AppSettings.PrismPath), nameof(AppSettings.SessionToEnd)];

    /// <returns>The data folder beside the program, or null for an ordinary copy.</returns>
    public static string? DataFor(string? exe) =>
        exe is not null && Path.GetDirectoryName(Path.GetFullPath(exe)) is { } dir && File.Exists(Path.Combine(dir, Marker)) ? Path.Combine(dir, Folder) : null;

    /// <summary>Puts a copy of the program with the user's library and settings into a new folder. This PC's own data stays as it is.</summary>
    public static string Make(string exe, string where, Database db, string dataDir, string words)
    {
        var to = Path.Combine(where, "SleekHub");
        if (Path.Exists(to)) throw new IOException($"There already is something called SleekHub in {where}. Choose another folder.");
        var tmp = to + ".part";
        if (Path.Exists(tmp)) throw new IOException($"{tmp} is left from an earlier try. Remove it first.");
        var data = Path.Combine(tmp, Folder);
        try
        {
            Directory.CreateDirectory(data);
            File.Copy(exe, Path.Combine(tmp, "SleekHub.exe"));
            File.WriteAllText(Path.Combine(tmp, Marker), words);
            var file = Path.Combine(data, "sleekhub.db");
            new DataBackup(db).Save(file);
            var covers = Path.Combine(dataDir, "covers");
            if (Directory.Exists(covers))
            {
                Directory.CreateDirectory(Path.Combine(data, "covers"));
                foreach (var f in Directory.EnumerateFiles(covers)) File.Copy(f, Path.Combine(data, "covers", Path.GetFileName(f)));
            }
            using (var c = Open(file)) { MoveCovers(c, null, dataDir, Path.Combine(to, Folder)); Keep(c, null, Place, Path.Combine(to, Folder)); }
            Directory.Move(tmp, to);
            return to;
        }
        catch { try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch (Exception e) when (SafeIo.IsExpected(e)) { } throw; }
    }

    /// <summary>Call before the data is used. When the stick was last in another PC, puts that PC's part away and brings back this one's.</summary>
    /// <param name="pc">Tells PCs and Windows accounts apart; only letters and digits.</param>
    public static void Arrive(string data, string pc)
    {
        Directory.CreateDirectory(data);
        var db = new Database(OwnFolder.Database(data)); // up to date, so that both parts have the same columns
        string? last, place;
        using (var c = db.Open()) (last, place) = (Kept(c, Pc), Kept(c, Place));
        if (last is null) { using var c = db.Open(); Keep(c, null, Pc, pc); }
        else if (last != pc) Swap(db, Part(data, last), Part(data, pc), pc);
        if (place == data) return;
        using (var c = db.Open())
        {
            using var tx = c.BeginTransaction();
            if (place is not null) MoveCovers(c, tx, place, data);
            Keep(c, tx, Place, data);
            tx.Commit();
        }
    }
    // Kept in the database itself, so that it changes together with what it describes or not at all.
    private const string Pc = "portable-pc", Place = "portable-place";
    private static string? Kept(SqliteConnection c, string key) => Database.Scalar(c, "SELECT value FROM settings WHERE key=$k", null, ("$k", key)) as string;
    private static void Keep(SqliteConnection c, SqliteTransaction? tx, string key, string v) => Database.Exec(c, "INSERT OR REPLACE INTO settings(key, value) VALUES($k, $v)", tx, ("$k", key), ("$v", v));
    private static string Part(string data, string pc)
    {
        if (pc.Length is 0 or > 64 || !pc.All(char.IsAsciiLetterOrDigit)) throw new IOException("SleekHub's data on this stick is damaged.");
        return Path.Combine(data, "pcs", pc + ".db");
    }

    private static void Swap(Database db, string away, string back, string pc)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(away)!);
        // Written whole before anything is taken out of the one in use. If the PC stops in between, the next start does it again.
        var tmp = away + ".part";
        File.Delete(tmp);
        using (var c = db.Open()) Database.Exec(c, "VACUUM INTO $f", null, ("$f", tmp));
        if (File.Exists(back)) _ = new Database(back); // may be from an older version
        SqliteConnection.ClearAllPools();
        using (var c = db.Open())
        {
            if (File.Exists(back)) Database.Exec(c, "ATTACH DATABASE $f AS b", null, ("$f", back));
            try
            {
                using var tx = c.BeginTransaction();
                foreach (var t in DataBackup.OfThisPc)
                {
                    Database.Exec(c, $"DELETE FROM main.{t}", tx);
                    if (File.Exists(back)) Database.Exec(c, $"INSERT INTO main.{t} SELECT * FROM b.{t}", tx);
                }
                var mine = Database.Scalar(c, "SELECT value FROM main.settings WHERE key='app'", tx) as string;
                var here = File.Exists(back) ? Database.Scalar(c, "SELECT value FROM b.settings WHERE key='app'", tx) as string : null;
                if (mine is not null) Database.Exec(c, "UPDATE main.settings SET value=$v WHERE key='app'", tx, ("$v", DataBackup.Merge(mine, here, SettingsOfPc)));
                Keep(c, tx, Pc, pc);
                File.Move(tmp, away, true); // the last moment at which the old part is still in both places
                tx.Commit();
            }
            finally { if (File.Exists(back)) Database.Exec(c, "DETACH DATABASE b"); }
        }
        SqliteConnection.ClearAllPools();
    }

    // A stick is E: on one PC and F: on the next, and saved covers are remembered with their whole path.
    internal static void MoveCovers(SqliteConnection c, SqliteTransaction? tx, string from, string to)
    {
        string a = from.TrimEnd('\\', '/'), b = to.TrimEnd('\\', '/');
        foreach (var col in new[] { "cover_path", "custom_cover" })
            Database.Exec(c, $"UPDATE games SET {col} = $b || substr({col}, length($a) + 1) WHERE lower(substr({col}, 1, length($a) + 1)) IN (lower($a) || '\\', lower($a) || '/')", tx, ("$a", a), ("$b", b));
    }
    private static SqliteConnection Open(string file)
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString());
        c.Open();
        return c;
    }
}
