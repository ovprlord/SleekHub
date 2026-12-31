using System.Security.Cryptography;

namespace SleekHub.Core.Games;

/// <summary>
/// Moves a game that belongs to no launcher. Everything is copied and read back to compare first; the old folder is only let go once the game has
/// started from its new place.
/// </summary>
public static class FolderMove
{
    /// <summary>Why this game's folder cannot be moved by SleekHub, or null.</summary>
    /// <param name="kept">Folders that are more than one game: Windows, Program Files, the user's own folders.</param>
    public static string? Problem(Game g, IEnumerable<Game> all, IEnumerable<string> kept)
    {
        if (g.ExePath is not { } exe || !File.Exists(exe)) return "SleekHub does not know which program this game starts with.";
        if (Folder(g) is not { } dir) return "This game sits right on the drive, not in a folder of its own.";
        string Full(string p) => Path.GetFullPath(p).TrimEnd('\\', '/');
        if (kept.Where(k => k.Length > 0).Any(k => Full(k).Equals(Full(dir), StringComparison.OrdinalIgnoreCase) || SafeIo.IsInside(k, dir))) return $"{dir} holds more than this game.";
        if (all.Any(o => o.Id != g.Id && (o.ExePath ?? o.InstallDir) is { } p && SafeIo.IsInside(p, dir))) return "Another game is in the same folder.";
        return null;
    }
    /// <summary>The folder with the game's program, or the one above it for the usual "bin" folders.</summary>
    public static string? Folder(Game g)
    {
        var d = Path.GetDirectoryName(g.ExePath);
        if (d is not null && Path.GetFileName(d).ToLowerInvariant() is "bin" or "bin64" or "x64" or "win64" or "binaries") d = Path.GetDirectoryName(d);
        return d is null || Path.GetPathRoot(d)?.TrimEnd('\\', '/') == d.TrimEnd('\\', '/') ? null : d;
    }

    /// <exception cref="IOException">Nothing is left behind at the new place then, and the old one is untouched.</exception>
    public static void Copy(string from, string to, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (Directory.Exists(to) || File.Exists(to)) throw new IOException($"{to} is there already.");
        if (SafeIo.IsInside(to, from)) throw new IOException("The new place is inside the old one.");
        var files = new List<FileInfo>();
        foreach (var e in new DirectoryInfo(from).EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = 0 }))
        {
            // Following a link could copy half the drive, and leaving it out could break the game.
            if ((e.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException($"{e.Name} is a link to another place, so this folder cannot be moved safely.");
            if (e is FileInfo f) files.Add(f);
        }
        var total = Math.Max(1, files.Sum(f => f.Length));
        if (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(to))!).AvailableFreeSpace < total + (500L << 20)) throw new IOException($"There is not enough space. The game needs {Format.Bytes(total)}.");
        try
        {
            Directory.CreateDirectory(to);
            foreach (var d in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, d)));
            long done = 0;
            var buf = new byte[1 << 20];
            foreach (var f in files)
            {
                var dest = Path.Combine(to, Path.GetRelativePath(from, f.FullName));
                using var sum = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                int n;
                using (var i = f.OpenRead())
                using (var o = new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.WriteThrough))
                    while ((n = i.Read(buf)) > 0) { ct.ThrowIfCancellationRequested(); o.Write(buf, 0, n); sum.AppendData(buf, 0, n); done += n; progress?.Report(done / 2.0 / total); }
                var want = sum.GetHashAndReset();
                using (var i = File.OpenRead(dest))
                    while ((n = i.Read(buf)) > 0) { ct.ThrowIfCancellationRequested(); sum.AppendData(buf, 0, n); done += n; progress?.Report(done / 2.0 / total); }
                if (!want.AsSpan().SequenceEqual(sum.GetHashAndReset())) throw new IOException($"{f.Name} did not arrive the way it was.");
                File.SetLastWriteTimeUtc(dest, f.LastWriteTimeUtc);
            }
        }
        catch { try { Directory.Delete(to, true); } catch (Exception e) when (SafeIo.IsExpected(e)) { } throw; }
    }
}
