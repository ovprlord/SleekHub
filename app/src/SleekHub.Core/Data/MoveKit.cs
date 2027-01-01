using System.IO.Compression;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using SleekHub.Core.Games;
using SleekHub.Core.Minecraft;

namespace SleekHub.Core.Data;

public sealed record MovedGame(string Title, GamePlatform Platform, string PlatformId, long? Bytes);
/// <param name="Folder">Where the saves were on the old PC.</param>
public sealed record MovedSave(long GameId, string Title, string Folder, long Bytes);
/// <param name="Folder">The instance's folder name in Prism.</param>
public sealed record MovedPack(string Folder, string Name, string? Version, long Bytes);
/// <summary>What a file for moving holds.</summary>
public sealed record MoveList(int Format, DateTime MadeUtc, string Profile, string DataDir, IReadOnlyList<MovedGame> Games, IReadOnlyList<MovedSave> Saves, IReadOnlyList<MovedPack> Packs);

/// <summary>One file that takes everything to a new PC: the library with playtime, themes, pins and notes, the saves, and the modpacks. The games themselves are only listed.</summary>
public sealed class MoveKit(Database db, GameSaves saves, string dataDir, KnownPaths paths, IAppLog log)
{
    public const string Extension = ".sleekmove";
    private const int Format = 1;
    private static readonly string[] Own = ["covers", "look", "skins"], NotWorthIt = ["logs", "crash-reports", ".cache"], Packed = [".zip", ".jar", ".mca", ".png", ".jpg", ".jpeg", ".ogg", ".mp3"];
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, MaxDepth = 12 };

    // ---------- on the old PC ----------

    /// <summary>Everything that could go along, with its size.</summary>
    public MoveList Look(IReadOnlyList<Game> games, IEnumerable<PrismInstance> packs, DateTime utc, CancellationToken ct)
    {
        var s = new List<MovedSave>();
        foreach (var g in games)
            if (saves.Folder(g.Id) is { } f && saves.Problem(f.Path) is null) { ct.ThrowIfCancellationRequested(); if (Size(f.Path, ct) is > 0 and var b) s.Add(new(g.Id, g.Title, f.Path, b)); }
        var p = packs.Select(i => { ct.ThrowIfCancellationRequested(); return new MovedPack(i.Id, i.Name, i.VersionLabel, PackFiles(i.Dir, ct).Sum(f => f.Length)); }).ToList();
        return new(Format, utc, paths.UserProfile, dataDir,
            [.. games.Where(g => g is { Installed: true, Hidden: false } && g.Platform is not (GamePlatform.Prism or GamePlatform.Minecraft)).OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase).Select(g => new MovedGame(g.Title, g.Platform, g.PlatformId, g.SizeBytes))],
            s, p);
    }
    private static long Size(string dir, CancellationToken ct) { try { return FolderZip.Files(dir).Sum(f => { ct.ThrowIfCancellationRequested(); return f.Length; }); } catch (Exception e) when (SafeIo.IsExpected(e)) { return 0; } }
    /// <summary>Links are left out: they can lead anywhere, or in a circle.</summary>
    private static IEnumerable<FileInfo> PackFiles(string dir, CancellationToken ct)
    {
        var game = new[] { Path.Combine(dir, ".minecraft"), Path.Combine(dir, "minecraft") };
        foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
        {
            ct.ThrowIfCancellationRequested();
            if (!game.Any(g => NotWorthIt.Any(n => SafeIo.IsInside(f.FullName, Path.Combine(g, n)))) && f.Name != "session.lock") yield return f;
        }
    }

    /// <param name="list">What <see cref="Look"/> found, less what the user does not want to take along.</param>
    public void Save(string file, MoveList list, IReadOnlyDictionary<string, string> packDirs, IProgress<string>? progress, CancellationToken ct)
    {
        var total = Math.Max(1, list.Saves.Sum(s => s.Bytes) + list.Packs.Sum(p => p.Bytes));
        var root = Path.GetDirectoryName(Path.GetFullPath(file))!;
        if (new DriveInfo(root).AvailableFreeSpace is var free && free < total + (300L << 20)) throw new IOException($"That drive has {Format2(free)} free, and this may need {Format2(total + (300L << 20))}.");
        var tmp = file + ".part";
        var data = Path.Combine(Path.GetTempPath(), $"sleekhub-move-{Guid.NewGuid():N}.db");
        try
        {
            progress?.Report("Packing your library…");
            new DataBackup(db).Save(data);
            using (var z = ZipFile.Open(tmp, ZipArchiveMode.Create))
            {
                using (var w = z.CreateEntry("move.json").Open()) JsonSerializer.Serialize(w, list, Json);
                Put(z, data, "data.db");
                foreach (var d in Own)
                    foreach (var f in SafeIo.Files(Path.Combine(dataDir, d))) Put(z, f, $"own/{d}/{Path.GetFileName(f)}");
                long done = 0;
                var shown = -1;
                void Went(long n, string name) { done += n; var p = (int)Math.Min(99, 100 * done / total); if (p != shown) { shown = p; progress?.Report($"{name}, {p}%"); } }
                foreach (var s in list.Saves)
                    foreach (var f in FolderZip.Files(s.Folder)) { ct.ThrowIfCancellationRequested(); Put(z, f.FullName, $"saves/{s.GameId}/{Slash(Path.GetRelativePath(s.Folder, f.FullName))}"); Went(f.Length, s.Title); }
                foreach (var p in list.Packs)
                    if (packDirs.GetValueOrDefault(p.Folder) is { } dir)
                        foreach (var f in PackFiles(dir, ct)) { Put(z, f.FullName, $"packs/{p.Folder}/{Slash(Path.GetRelativePath(dir, f.FullName))}"); Went(f.Length, p.Name); }
            }
            File.Move(tmp, file, true);
            log.Info($"Packed for a new PC: {list.Games.Count} games listed, {list.Saves.Count} saves, {list.Packs.Count} packs");
        }
        finally { foreach (var f in new[] { tmp, data }) try { File.Delete(f); } catch (Exception e) when (SafeIo.IsExpected(e)) { } }
        static string Slash(string s) => s.Replace('\\', '/');
        static string Format2(long b) => Core.Format.Bytes(b);
        static void Put(ZipArchive z, string from, string name)
        {
            var e = z.CreateEntry(name, Packed.Contains(Path.GetExtension(from), StringComparer.OrdinalIgnoreCase) ? CompressionLevel.NoCompression : CompressionLevel.Fastest);
            var at = File.GetLastWriteTime(from);
            if (at.Year is >= 1980 and <= 2107) e.LastWriteTime = at;
            using var i = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var o = e.Open();
            i.CopyTo(o);
        }
    }

    // ---------- on the new PC ----------

    /// <exception cref="InvalidDataException">Not such a file, or damaged.</exception>
    public static MoveList Read(string file)
    {
        using var z = ZipFile.OpenRead(file);
        var e = z.GetEntry("move.json");
        if (e is null || z.GetEntry("data.db") is null) throw new InvalidDataException("This file was not made by SleekHub for moving to a new PC.");
        MoveList? l;
        using (var s = e.Open())
            try { l = JsonSerializer.Deserialize<MoveList>(SafeIo.ReadAtMost(s, 20 << 20, 1 << 16), Json); }
            catch (JsonException x) { throw new InvalidDataException("This file is damaged.", x); }
        if (l is { Format: > Format }) throw new InvalidDataException("This file was made by a newer SleekHub. Update this one first.");
        if (l is not { Format: >= 1, Games: not null, Saves: not null, Packs: not null, Profile: not null, DataDir: not null }) throw new InvalidDataException("This file is damaged.");
        return l;
    }

    /// <summary>Replaces what SleekHub knows on this PC with what the file holds. All or nothing. Games count as not installed until they are found here.</summary>
    public void TakeLibrary(string file, MoveList l)
    {
        var data = Path.Combine(Path.GetTempPath(), $"sleekhub-move-{Guid.NewGuid():N}.db");
        try
        {
            using var z = ZipFile.OpenRead(file);
            SafeIo.HasRoom(z.Entries.Where(e => e.FullName == "data.db" || e.FullName.StartsWith("own/", StringComparison.Ordinal)), data);
            SafeIo.Extract(z.GetEntry("data.db")!, data);
            _ = DataBackup.Check(data);
            foreach (var d in Own) Unpack(z, $"own/{d}/", Path.Combine(dataDir, d), true, CancellationToken.None);
            new DataBackup(db).Restore(data);
            using var c = db.Open();
            using var tx = c.BeginTransaction();
            Portable.MoveCovers(c, tx, l.DataDir, dataDir);
            // Folders in the old Windows account are in this account now, under another name perhaps.
            foreach (var (table, col) in new[] { ("game_saves", "folder"), ("sounds", "path"), ("mod_sets", "game_dir"), ("pack_links", "game_dir"), ("pack_links", "file") })
                Database.Exec(c, $"UPDATE OR IGNORE {table} SET {col} = $b || substr({col}, length($a) + 1) WHERE lower(substr({col}, 1, length($a) + 1)) IN (lower($a) || '\\', lower($a) || '/')", tx, ("$a", l.Profile.TrimEnd('\\', '/')), ("$b", paths.UserProfile.TrimEnd('\\', '/')));
            Database.Exec(c, "UPDATE games SET installed=0 WHERE platform<>$m", tx, ("$m", nameof(GamePlatform.Manual)));
            tx.Commit();
        }
        finally { try { File.Delete(data); } catch (Exception e) when (SafeIo.IsExpected(e)) { } }
        log.Info("Took over the library from another PC");
    }

    /// <summary>Puts saves where the game will look for them. Where saves are already, those stay and the ones from the old PC go into the game's list of backups.</summary>
    /// <returns>Whether they are in place, or waiting in the list.</returns>
    public bool TakeSave(string file, MoveList l, MovedSave s, IProgress<string>? progress, CancellationToken ct)
    {
        var folder = saves.Folder(s.GameId)?.Path ?? throw new IOException("Take over the library first.");
        using var z = ZipFile.OpenRead(file);
        var free = !Directory.Exists(folder) || FolderZip.Files(folder).Count == 0;
        // The file names the folder, so only places where games keep saves, and nothing that Windows could run. Everything else waits in the list.
        if (free && saves.Trusted(folder) && !z.Entries.Any(e => e.FullName.StartsWith($"saves/{s.GameId}/", StringComparison.Ordinal) && GameSaves.IsProgram(e.FullName)))
        {
            Unpack(z, $"saves/{s.GameId}/", folder, false, ct);
            if (saves.Problem(folder) is { } why) throw new IOException(why);
            return true;
        }
        var tmp = Path.Combine(Path.GetTempPath(), $"sleekhub-move-{Guid.NewGuid():N}");
        try
        {
            Unpack(z, $"saves/{s.GameId}/", tmp, false, ct);
            var zip = tmp + ".zip";
            FolderZip.Pack(tmp, FolderZip.Files(tmp), zip, null, progress, ct);
            saves.Adopt(s.GameId, zip, l.MadeUtc);
            File.Delete(zip);
            return false;
        }
        finally { try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch (Exception e) when (SafeIo.IsExpected(e)) { } }
    }

    /// <summary>Adds a modpack to Prism beside those that are there. A pack of the same name is never touched.</summary>
    /// <returns>The folder name it got.</returns>
    public string TakePack(string file, MovedPack p, PrismInstall prism, CancellationToken ct)
    {
        if (p.Folder.Length == 0 || p.Folder is "." or ".." || p.Folder.IndexOfAny(['/', '\\', ':']) >= 0) throw new InvalidDataException("This file is damaged.");
        var dest = Path.Combine(prism.InstancesDir, p.Folder);
        for (var n = 2; prism.Has(Path.GetFileName(dest)); n++) dest = Path.Combine(prism.InstancesDir, $"{p.Folder} {n}");
        // Prism ignores a folder that starts with a dot, so it never sees a half-made instance.
        var tmp = Path.Combine(prism.InstancesDir, ".sleekhub-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var z = ZipFile.OpenRead(file)) Unpack(z, $"packs/{p.Folder}/", tmp, false, ct);
            if (!File.Exists(Path.Combine(tmp, "instance.cfg"))) throw new InvalidDataException($"{p.Name} is not complete in this file.");
            NoCommands(Path.Combine(tmp, "instance.cfg"));
            Directory.Move(tmp, dest);
        }
        catch { try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch (Exception e) when (SafeIo.IsExpected(e)) { } throw; }
        log.Info($"Took over modpack {p.Name}");
        return Path.GetFileName(dest);
    }

    /// <summary>
    /// A pack can name programs that Prism runs before, around and after the game, and a Java of its own. A file from elsewhere must not bring those
    /// along unseen, and the Java of the old PC is not at the same place anyway. Prism then uses its own settings; the lines stay to be switched on again.
    /// </summary>
    public static void NoCommands(string cfg)
    {
        var lines = File.ReadAllLines(cfg);
        for (var i = 0; i < lines.Length; i++)
            if (lines[i].Split('=')[0].Trim() is var k && (k.Equals("OverrideCommands", StringComparison.OrdinalIgnoreCase) || k.Equals("OverrideJavaLocation", StringComparison.OrdinalIgnoreCase))) lines[i] = k + "=false";
        File.WriteAllLines(cfg, lines);
    }

    /// <summary>Where to get a game again: a link its launcher understands, or null when there is only the launcher itself.</summary>
    public static string? InstallLink(MovedGame g) => g.Platform switch
    {
        GamePlatform.Steam when g.PlatformId.Length > 0 && g.PlatformId.All(char.IsAsciiDigit) => "steam://install/" + g.PlatformId,
        GamePlatform.Epic => "com.epicgames.launcher://store/library",
        GamePlatform.Gog => "goggalaxy://openStoreUrl/www.gog.com/account",
        GamePlatform.Itch => "itch://library",
        GamePlatform.Ubisoft => "uplay://launch/",
        _ => null,
    };
    /// <summary>The page to get a launcher from.</summary>
    public static string? LauncherPage(GamePlatform p) => p switch
    {
        GamePlatform.Steam => "https://store.steampowered.com/about/", GamePlatform.Epic => "https://store.epicgames.com/download", GamePlatform.Gog => "https://www.gog.com/galaxy",
        GamePlatform.Xbox => "https://www.xbox.com/apps/xbox-app-for-pc", GamePlatform.Minecraft => "https://www.minecraft.net/download", GamePlatform.Prism => "https://prismlauncher.org/download/", GamePlatform.Ea => "https://www.ea.com/ea-app",
        GamePlatform.Ubisoft => "https://www.ubisoft.com/ubisoft-connect", GamePlatform.BattleNet => "https://download.battle.net/", GamePlatform.Riot => "https://www.riotgames.com/", GamePlatform.Rockstar => "https://socialclub.rockstargames.com/rockstar-games-launcher",
        GamePlatform.Amazon => "https://gaming.amazon.com/", GamePlatform.Itch => "https://itch.io/app", GamePlatform.Roblox => "https://www.roblox.com/download", _ => null,
    };

    private static void Unpack(ZipArchive z, string prefix, string to, bool replace, CancellationToken ct)
    {
        SafeIo.HasRoom(z.Entries.Where(e => e.FullName.StartsWith(prefix, StringComparison.Ordinal)), to);
        foreach (var e in z.Entries)
        {
            if (!e.FullName.StartsWith(prefix, StringComparison.Ordinal) || e.FullName.EndsWith('/')) continue;
            ct.ThrowIfCancellationRequested();
            var f = Path.GetFullPath(Path.Combine(to, e.FullName[prefix.Length..]));
            if (!SafeIo.IsInside(f, to)) throw new InvalidDataException("This file contains something that points outside its folder.");
            Directory.CreateDirectory(Path.GetDirectoryName(f)!);
            SafeIo.Extract(e, f, replace);
        }
    }
}
