using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace SleekHub.Core.Minecraft;

public sealed record WorldBackup(string Path, string WorldFolder, DateTime CreatedUtc, long SizeBytes, bool Automatic);

/// <summary>
/// Zip copies of Minecraft worlds. Restoring always makes a new world next to the old one, so nothing is ever overwritten.
/// Only automatic backups are thinned out; ones the user made stay until the user removes them.
/// </summary>
/// <param name="keepOlder">Whether to keep one automatic backup a day for a week and one a week for two months, besides the newest five.</param>
public sealed class WorldBackups(string root, IAppLog log, Func<bool>? keepOlder = null)
{
    public const int KeepAutomatic = 5;
    private const string Stamp = "yyyyMMdd-HHmmss";

    private string FolderFor(string gameDir, string world)
    {
        // Two instances can hold a world with the same name, so the folder also carries a short hash of the instance path.
        var full = Path.GetFullPath(gameDir).TrimEnd('\\', '/').ToUpperInvariant();
        return Path.Combine(root, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(full)))[..12], CheckName(world));
    }

    private static string CheckName(string world) =>
        world.Length > 0 && world is not ("." or "..") && world.IndexOfAny(['/', '\\', ':']) < 0 ? world : throw new ArgumentException("That is not a world folder name.");

    public IReadOnlyList<WorldBackup> List(string gameDir, string world)
    {
        var l = new List<WorldBackup>();
        foreach (var f in SafeIo.Files(FolderFor(gameDir, world), "*.zip"))
        {
            var n = Path.GetFileNameWithoutExtension(f);
            var auto = n.EndsWith("-auto", StringComparison.Ordinal);
            if (n.Length < Stamp.Length || !DateTime.TryParseExact(n[..Stamp.Length], Stamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at)) continue;
            try { l.Add(new WorldBackup(f, world, at, new FileInfo(f).Length, auto)); } catch (Exception e) when (SafeIo.IsExpected(e)) { }
        }
        return [.. l.OrderByDescending(b => b.CreatedUtc)];
    }

    public WorldBackup Create(string gameDir, string world, bool automatic, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var source = Path.Combine(gameDir, "saves", CheckName(world));
        if (!File.Exists(Path.Combine(source, "level.dat"))) throw new IOException("This folder has no level.dat, so it is not a complete world.");
        // session.lock is Minecraft's own marker for an open world; it holds no data and may be locked.
        var files = FolderZip.Files(source).Where(f => !f.Name.Equals("session.lock", StringComparison.OrdinalIgnoreCase)).ToList();
        var dir = FolderFor(gameDir, world);

        // Names are times, and the newest backup must also have the newest name, even for two in the same second.
        var now = DateTime.UtcNow;
        if (List(gameDir, world).FirstOrDefault() is { } newest && newest.CreatedUtc.AddSeconds(1) > now) now = newest.CreatedUtc.AddSeconds(1);
        var name = Path.Combine(dir, now.ToString(Stamp, CultureInfo.InvariantCulture) + (automatic ? "-auto" : "") + ".zip");
        var total = FolderZip.Pack(source, files, name, [".mca"], progress, ct); // region files are compressed already
        log.Info($"Backed up world {world} ({Format.Bytes(total)})");
        if (automatic) foreach (var old in Surplus([.. List(gameDir, world).Where(b => b.Automatic)], keepOlder?.Invoke() == true)) TryDelete(old.Path);
        return new WorldBackup(name, world, now, new FileInfo(name).Length, automatic);
    }

    /// <returns>The folder name of the new world.</returns>
    public string Restore(WorldBackup b, string gameDir, CancellationToken ct = default)
    {
        var saves = Path.Combine(gameDir, "saves");
        var name = $"{CheckName(b.WorldFolder)} (backup {b.CreatedUtc.ToLocalTime():yyyy-MM-dd HH.mm})";
        var dest = Path.Combine(saves, name);
        for (var n = 2; Directory.Exists(dest); n++) dest = Path.Combine(saves, $"{name} {n}");
        var tmp = Path.Combine(saves, ".sleekhub-restore-" + Guid.NewGuid().ToString("N"));
        FolderZip.Unpack(b.Path, tmp, ct);
        try
        {
            if (!File.Exists(Path.Combine(tmp, "level.dat"))) throw new InvalidDataException("The backup has no level.dat.");
            Directory.Move(tmp, dest);
        }
        catch { try { Directory.Delete(tmp, true); } catch (Exception e) when (SafeIo.IsExpected(e)) { } throw; }
        log.Info($"Restored world {b.WorldFolder} as {Path.GetFileName(dest)}");
        return Path.GetFileName(dest);
    }

    /// <summary>Worlds that changed since a play session began.</summary>
    public static IReadOnlyList<string> ChangedSince(string gameDir, DateTime utc) =>
        [.. SafeIo.Dirs(Path.Combine(gameDir, "saves")).Where(d => { var f = new FileInfo(Path.Combine(d, "level.dat")); return f.Exists && f.LastWriteTimeUtc >= utc; }).Select(d => Path.GetFileName(d)!)];

    /// <summary>Which automatic backups are no longer needed.</summary>
    /// <param name="l">Newest first.</param>
    public static IReadOnlyList<WorldBackup> Surplus(IReadOnlyList<WorldBackup> l, bool older)
    {
        var keep = l.Take(KeepAutomatic).ToHashSet();
        if (older)
        {
            foreach (var d in l.GroupBy(b => b.CreatedUtc.ToLocalTime().Date).Take(7)) keep.Add(d.First());
            foreach (var w in l.GroupBy(b => { var d = b.CreatedUtc.ToLocalTime(); return (ISOWeek.GetYear(d), ISOWeek.GetWeekOfYear(d)); }).Take(8)) keep.Add(w.First());
        }
        return [.. l.Where(b => !keep.Contains(b))];
    }

    // ---------- looking into a backup ----------

    private static bool IsLand(string name) => name.EndsWith(".mca", StringComparison.OrdinalIgnoreCase) && name.Split('/') is [.., "region", _] p && (p.Length == 2 || p[0] == "DIM1" && p.Length == 3 || p is ["dimensions", "minecraft", "overworld" or "the_end", ..]);

    /// <summary>Takes only what the map needs out of a backup: the land and the player's place, without mods' files or the Nether.</summary>
    /// <param name="to">A new folder. The caller removes it.</param>
    public static void UnpackMap(WorldBackup b, string to, CancellationToken ct)
    {
        using var zip = ZipFile.OpenRead(b.Path);
        foreach (var e in zip.Entries.Where(e => e.FullName == "level.dat" || IsLand(e.FullName)))
        {
            ct.ThrowIfCancellationRequested();
            var f = Path.GetFullPath(Path.Combine(to, e.FullName));
            if (!SafeIo.IsInside(f, to)) throw new InvalidDataException("The backup contains a file that points outside its folder.");
            Directory.CreateDirectory(Path.GetDirectoryName(f)!);
            SafeIo.Extract(e, f);
        }
    }

    /// <summary>How much of the world was changed after a backup was made, in chunks of 16 by 16 blocks. Minecraft writes the time of every change into its files.</summary>
    public static int ChunksChangedSince(WorldBackup b, string world, CancellationToken ct)
    {
        var n = 0;
        using var zip = ZipFile.OpenRead(b.Path);
        var there = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Span<byte> then = stackalloc byte[4096], now = stackalloc byte[4096];
        foreach (var e in zip.Entries.Where(e => IsLand(e.FullName)))
        {
            ct.ThrowIfCancellationRequested();
            there.Add(e.FullName);
            if (!Times(Path.Combine(world, e.FullName), now)) continue;
            using var s = e.Open();
            if (s.ReadAtLeast(then, 4096, false) < 4096 || s.ReadAtLeast(then, 4096, false) < 4096) then.Clear();
            n += Count(then, now);
        }
        then.Clear();
        foreach (var dir in new[] { "region", "DIM1/region", "dimensions/minecraft/overworld/region", "dimensions/minecraft/the_end/region" })
            foreach (var f in SafeIo.Files(Path.Combine(world, dir), "*.mca"))
                if (!there.Contains($"{dir}/{Path.GetFileName(f)}") && Times(f, now)) n += Count(then, now);
        return n;
        static int Count(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b) { var n = 0; for (var i = 0; i < 4096; i += 4) if (!a.Slice(i, 4).SequenceEqual(b.Slice(i, 4))) n++; return n; }
        static bool Times(string f, Span<byte> to)
        {
            try { using var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); if (s.Length < 8192) return false; s.Position = 4096; s.ReadExactly(to); return true; }
            catch (Exception e) when (SafeIo.IsExpected(e)) { return false; }
        }
    }

    private static void TryDelete(string f) { try { File.Delete(f); } catch (Exception e) when (SafeIo.IsExpected(e)) { } }
}
