using System.Text.Json;
using SleekHub.Core.Data;

namespace SleekHub.Core.Games;

/// <param name="Volume">How loud this one should be, 0 to 100, or null to leave it alone.</param>
/// <param name="CloseAfter">Asks it to close when the game ends, if the session opened it.</param>
public sealed record SetupApp(string Name, LaunchSpec Launch, int? Volume = null, bool CloseAfter = false);
/// <param name="Game">Null when the game was removed since.</param>
/// <param name="Master">How loud the whole PC should be, or null.</param>
public sealed record PlaySetup(long Id, string Name, long? Game, int? Master, IReadOnlyList<SetupApp> Apps);

/// <summary>What a running session changed.</summary>
/// <param name="Master">How loud the PC was before.</param>
/// <param name="Volumes">Program files and how loud they were before.</param>
/// <param name="Close">Programs the session opened itself and may ask to close.</param>
public sealed record SessionTrace(long Game, string Name, int? Master, Dictionary<string, int> Volumes, List<string> Close, DateTime SinceUtc, int? MasterSet = null, Dictionary<string, int>? VolumesSet = null);

/// <summary>Game sessions: one button for a game with everything around it.</summary>
public sealed class PlaySetups(Database db)
{
    private sealed record Info(long? Game, int? Master, List<SetupApp> Apps);
    public event Action? Changed;

    public IReadOnlyList<PlaySetup> All()
    {
        using var c = db.Open();
        using var cmd = Database.Cmd(c, "SELECT s.id, s.name, s.info, g.id FROM setups s LEFT JOIN games g ON g.id=json_extract(s.info, '$.Game') ORDER BY s.id", null);
        using var r = cmd.ExecuteReader();
        var l = new List<PlaySetup>();
        while (r.Read())
            try { if (JsonSerializer.Deserialize<Info>(r.GetString(2)) is { } i) l.Add(new(r.GetInt64(0), r.GetString(1), r.IsDBNull(3) ? null : i.Game, Level(i.Master), [.. (i.Apps ?? []).Where(a => a?.Launch?.Target is { Length: > 0 }).Select(a => a with { Volume = Level(a.Volume) })])); }
            catch (JsonException) { }
        return l;
    }
    public PlaySetup? For(long game) => All().FirstOrDefault(s => s.Game == game);
    /// <param name="s">Id 0 is a new one.</param>
    public long Save(PlaySetup s)
    {
        var info = JsonSerializer.Serialize(new Info(s.Game, Level(s.Master), [.. s.Apps]));
        long id;
        using (var c = db.Open())
            id = s.Id == 0
                ? Convert.ToInt64(Database.Scalar(c, "INSERT INTO setups(name, info) VALUES($n,$i) RETURNING id", null, ("$n", s.Name.Trim()), ("$i", info)))
                : Database.Exec(c, "UPDATE setups SET name=$n, info=$i WHERE id=$d", null, ("$n", s.Name.Trim()), ("$i", info), ("$d", s.Id)) > 0 ? s.Id : 0;
        Changed?.Invoke();
        return id;
    }
    public void Remove(long id) { using (var c = db.Open()) Database.Exec(c, "DELETE FROM setups WHERE id=$i", null, ("$i", id)); Changed?.Invoke(); }
    private static int? Level(int? v) => v is { } n ? Math.Clamp(n, 0, 100) : null;
}

/// <param name="App">The program's file name in small letters, such as "discord.exe".</param>
public sealed record AppVolume(string App, string Name, int Percent);

/// <summary>How loud each program should be. Windows forgets this for some programs and mixes it up for others.</summary>
public sealed class AppVolumes(Database db)
{
    public event Action? Changed;
    public static string Key(string file) => file[(file.LastIndexOfAny(['\\', '/']) + 1)..].ToLowerInvariant();
    public IReadOnlyList<AppVolume> All()
    {
        using var c = db.Open();
        using var cmd = Database.Cmd(c, "SELECT app, name, percent FROM volumes ORDER BY name COLLATE NOCASE", null);
        using var r = cmd.ExecuteReader();
        var l = new List<AppVolume>();
        while (r.Read()) l.Add(new(r.GetString(0), r.GetString(1), Math.Clamp(r.GetInt32(2), 0, 100)));
        return l;
    }
    public void Set(AppVolume v)
    {
        using (var c = db.Open()) Database.Exec(c, "INSERT OR REPLACE INTO volumes(app, name, percent) VALUES($a,$n,$p)", null, ("$a", Key(v.App)), ("$n", v.Name), ("$p", Math.Clamp(v.Percent, 0, 100)));
        Changed?.Invoke();
    }
    public void Remove(string app) { using (var c = db.Open()) Database.Exec(c, "DELETE FROM volumes WHERE app=$a", null, ("$a", Key(app))); Changed?.Invoke(); }
}

/// <summary>Sets a remembered loudness once for each program that starts to make sound. Whatever the user does to it afterwards stays.</summary>
public sealed class VolumeKeeper
{
    private readonly HashSet<(int Pid, string App)> _done = [];
    /// <param name="sounding">Programs that have a place in Windows' volume mixer now.</param>
    /// <returns>What has to be set.</returns>
    public IReadOnlyList<(int Pid, string App, int Percent)> Step(IReadOnlyCollection<(int Pid, string App)> sounding, IReadOnlyDictionary<string, int> want)
    {
        var l = new List<(int, string, int)>();
        foreach (var x in sounding)
            if (want.TryGetValue(x.App, out var p) && _done.Add(x)) l.Add((x.Pid, x.App, p));
        _done.RemoveWhere(d => !sounding.Contains(d) || !want.ContainsKey(d.App));
        return l;
    }
}
