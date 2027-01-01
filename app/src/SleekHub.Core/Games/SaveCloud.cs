using System.Globalization;
using SleekHub.Core.Text;
using System.Text.Json;

namespace SleekHub.Core.Games;

public sealed record CloudFolder(string Name, string Path);
/// <param name="Pc">The PC that made it.</param>
public sealed record CloudSave(string Path, string Pc, DateTime CreatedUtc, long SizeBytes, bool Automatic);

/// <summary>
/// Second copies of save backups in a folder that another program keeps online, such as OneDrive or Google Drive. SleekHub only writes
/// files there: it signs in nowhere, and that program does the uploading.
/// </summary>
public sealed class SaveCloud(Func<string?> chosen, string pc, IAppLog log)
{
    public const string Folder = "SleekHub saves";
    /// <summary>Automatic copies kept for each game and PC. Fewer than here, since free online storage is small.</summary>
    public const int Keep = 5;
    /// <summary>Larger automatic backups stay on this PC only.</summary>
    public const long TooLarge = 500L << 20;
    private const string Stamp = "yyyyMMdd-HHmmss", Auto = " auto";
    private readonly string _pc = Name(pc);

    public string? Root => chosen() is { Length: > 0 } c ? Path.Combine(c, Folder) : null;

    /// <summary>Why a folder cannot be used, or null.</summary>
    public static string? Problem(string folder, string backups)
    {
        if (!Directory.Exists(folder)) return "That folder does not exist.";
        return SafeIo.IsInside(folder, backups) || SafeIo.IsInside(backups, folder) || Path.GetFullPath(folder).TrimEnd('\\', '/').Equals(Path.GetFullPath(backups).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase) ? "SleekHub keeps its own backups there. Choose another folder." : null;
    }

    private static string Name(string s)
    {
        var n = new string([.. s.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.' or '\'' or '!' or '&' or '(' or ')' ? c : ' ')]);
        n = string.Join(' ', n.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim(' ', '.');
        return n.Length == 0 ? "Game" : n.Length > 80 ? n[..80].Trim(' ', '.') : n;
    }
    /// <summary>The same on every PC, whatever the folder of the saves is called there.</summary>
    private static string DirOf(string root, Game g) => Path.Combine(root, Name(g.DetectedTitle ?? g.Title));

    /// <summary>Puts a backup there as well, and thins out the automatic ones this PC made.</summary>
    public void Copy(Game g, SaveBackup b)
    {
        if (Root is not { } root) return;
        if (b.Automatic && b.SizeBytes > TooLarge) { log.Info($"The saves of {g.Title} are too large to copy after every game ({Format.Bytes(b.SizeBytes)})"); return; }
        // A drive that is not there now, such as an unplugged one, must not turn into a plain folder on this PC.
        if (!Directory.Exists(chosen()!)) throw new IOException($"The folder {chosen()} is not there.");
        var dir = DirOf(root, g);
        Directory.CreateDirectory(dir);
        var to = Path.Combine(dir, $"{b.CreatedUtc.ToString(Stamp, CultureInfo.InvariantCulture)} {_pc}{(b.Automatic ? Auto : "")}.zip");
        if (!File.Exists(to))
        {
            var tmp = to + ".part";
            try { File.Copy(b.Path, tmp, true); File.Move(tmp, to); }
            catch { try { File.Delete(tmp); } catch (Exception e) when (SafeIo.IsExpected(e)) { } throw; }
        }
        foreach (var old in List(g).Where(x => x.Automatic && x.Pc == _pc).Skip(Keep)) try { File.Delete(old.Path); } catch (Exception e) when (SafeIo.IsExpected(e)) { }
        log.Info($"Copied the saves of {g.Title} to {dir}");
    }

    /// <summary>Everything there for a game, from every PC, newest first.</summary>
    public IReadOnlyList<CloudSave> List(Game g)
    {
        var l = new List<CloudSave>();
        if (Root is not { } root) return l;
        foreach (var f in SafeIo.Files(DirOf(root, g), "*.zip"))
        {
            var n = Path.GetFileNameWithoutExtension(f);
            if (n.Length < Stamp.Length + 2 || !DateTime.TryParseExact(n[..Stamp.Length], Stamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at)) continue;
            var auto = n.EndsWith(Auto, StringComparison.Ordinal);
            try { l.Add(new CloudSave(f, n[Stamp.Length..(auto ? n.Length - Auto.Length : n.Length)].Trim(), at, new FileInfo(f).Length, auto)); } catch (Exception e) when (SafeIo.IsExpected(e)) { }
        }
        return [.. l.OrderByDescending(x => x.CreatedUtc)];
    }
    /// <summary>What other PCs left there, and what this one made before it was set up anew.</summary>
    public IReadOnlyList<CloudSave> NotHere(Game g, IEnumerable<SaveBackup> here)
    {
        var have = here.Select(b => b.CreatedUtc).ToHashSet();
        return [.. List(g).Where(x => !have.Contains(x.CreatedUtc))];
    }

    // ---------- finding such folders ----------

    private static readonly string[] MyDrive = ["My Drive", "Meine Ablage", "Mi unidad", "Mon Drive", "Meu Drive", "O meu disco", "Il mio Drive", "Mój dysk", "Мой диск", "Мій диск", "Drive'ım", "Drive Saya", "Mijn Drive", "我的云端硬盘", "マイドライブ", "내 드라이브"];

    /// <param name="oneDrive">What Windows says OneDrive's folder is, if anything.</param>
    public static IReadOnlyList<CloudFolder> Find(KnownPaths p, IEnumerable<string?> oneDrive, IEnumerable<string>? drives = null)
    {
        var l = new List<CloudFolder>();
        void Add(string name, string? dir) { if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir) && !l.Any(x => x.Path.TrimEnd('\\', '/').Equals(dir.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))) l.Add(new(name, dir)); }
        foreach (var o in oneDrive) Add("OneDrive", o);
        // Google Drive shows itself as a drive of its own, or keeps a folder in the user's.
        foreach (var d in (drives ?? p.FixedDriveRoots).Append(p.UserProfile)) foreach (var n in MyDrive) Add("Google Drive", Path.Combine(d, n));
        Add("Google Drive", Path.Combine(p.UserProfile, "Google Drive"));
        foreach (var f in new[] { p.LocalAppData, p.RoamingAppData })
            if (SafeIo.ReadText(Path.Combine(f, "Dropbox", "info.json")) is { } t)
                try { using var doc = JsonDocument.Parse(t); if (doc.RootElement.ValueKind == JsonValueKind.Object) foreach (var a in doc.RootElement.EnumerateObject()) if (a.Value.ValueKind == JsonValueKind.Object) Add("Dropbox", a.Value.Str("path")); }
                catch (JsonException) { }
        Add("iCloud Drive", Path.Combine(p.UserProfile, "iCloudDrive"));
        Add("Nextcloud", Path.Combine(p.UserProfile, "Nextcloud"));
        return l;
    }
}
