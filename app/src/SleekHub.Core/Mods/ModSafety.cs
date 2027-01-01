using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using SleekHub.Core.Data;
using SleekHub.Core.Minecraft;

namespace SleekHub.Core.Mods;

public enum SafetyKind { Changed, Signs, Removed, Pulled, Imitates, Unknown }
/// <param name="Weight">2 is a reason to turn the mod off, 1 is worth a look, 0 is only good to know.</param>
/// <param name="Url">The mod's page, when there is one to go to.</param>
public sealed record SafetyFinding(SafetyKind Kind, int Weight, MinecraftMod Mod, string Title, string Text, IReadOnlyList<string> Signs, string? Url = null);
/// <param name="Known">How many files are exactly what a site published and still offers.</param>
/// <param name="Problem">Why a site could not be asked. Nothing is called removed then.</param>
public sealed record SafetyReport(IReadOnlyList<SafetyFinding> Findings, int Checked, int Known, string? Problem);

/// <summary>
/// Compares installed mods with what the two sites publish today. It can tell that a file was changed after it was downloaded and that a
/// mod was taken down, and it reads a few plain warning signs out of files nobody vouches for. It is no virus scanner and never says "safe".
/// </summary>
public sealed class ModSafety(Database db, ModManager mods)
{
    public async Task<SafetyReport> CheckAsync(IReadOnlyList<MinecraftMod> all, CancellationToken ct)
    {
        var files = all.Where(m => File.Exists(m.FilePath)).ToList();
        var inv = await mods.IdentifyAsync([.. files.Select(m => m.FilePath)], ct);
        var known = inv.Known.ToDictionary(k => k.Path, StringComparer.OrdinalIgnoreCase);
        var hashes = await Task.Run(() => files.ToDictionary(m => m.FilePath, m => { ct.ThrowIfCancellationRequested(); return Hash(m.FilePath, "sha512"); }, StringComparer.OrdinalIgnoreCase), ct);
        Remember(inv.Known.Select(k => (hashes.GetValueOrDefault(k.Path), k.Current)));

        var index = files.Select(m => Path.GetDirectoryName(m.FilePath)!).Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(d => d, PrismIndex.Read, StringComparer.OrdinalIgnoreCase);
        var strangers = files.Where(m => !known.ContainsKey(m.FilePath) && !m.FileName.StartsWith("sleek-host", StringComparison.OrdinalIgnoreCase)).ToList();
        var from = new Dictionary<MinecraftMod, IndexEntry>();
        foreach (var m in strangers)
            if (index[Path.GetDirectoryName(m.FilePath)!].GetValueOrDefault(ModHunt.Plain(m.FileName)) is { } e) from[m] = e;
            else if (hashes[m.FilePath] is { } h && Seen(h) is { } seen) from[m] = seen;

        // Whether the project itself is still there. A site that cannot be asked says nothing about that.
        var there = new Dictionary<(ModSource, string), ModProject>();
        var asked = new HashSet<ModSource>();
        var problem = inv.Problems.FirstOrDefault();
        var ids = strangers.Where(m => !from.ContainsKey(m)).ToDictionary(m => m, m => ModCheck.IdsOf(m.FilePath));
        if (problem is null)
            foreach (var s in new[] { ModSource.Modrinth, ModSource.CurseForge }.Where(s => mods.Get(s).Available))
            {
                // Asking also for the names that unknown files give themselves shows which of them use a well-known mod's name.
                var want = from.Values.Where(e => e.Source == s).Select(e => e.ProjectId).Concat(s == ModSource.Modrinth ? ids.Values.SelectMany(x => x).Where(IsSlug) : []).Distinct().ToList();
                try { if (want.Count > 0) foreach (var p in await mods.Get(s).ProjectsAsync(want, ct)) there[(s, p.Id)] = p; asked.Add(s); }
                catch (ModException e) { problem = e.Message; }
            }

        return await Task.Run(() =>
        {
            var l = new List<SafetyFinding>();
            foreach (var m in strangers)
            {
                ct.ThrowIfCancellationRequested();
                var signs = Signs(m.FilePath, ct);
                var site = from.TryGetValue(m, out var e) ? e.Source == ModSource.Modrinth ? "Modrinth" : "CurseForge" : "";
                var page = e is null ? null : there.GetValueOrDefault((e.Source, e.ProjectId))?.PageUrl;
                var same = e?.Hash is { Length: > 0 } h ? Hash(m.FilePath, e.HashFormat) is { } now ? now.Equals(h, StringComparison.OrdinalIgnoreCase) : (bool?)null : null;
                if (e is not null && same == false)
                    l.Add(new(SafetyKind.Changed, 2, m, $"{m.Name} is not the file that was downloaded", $"It came from {site}, but its contents changed since. Some viruses write themselves into mods this way. If you did not change it yourself, turn it off and download it again.", signs.Lines, page));
                else if (signs.Weight > 0)
                    l.Add(new(SafetyKind.Signs, signs.Weight, m, signs.Weight == 2 ? $"{m.Name} does things a mod should not need" : $"{m.Name} does something unusual", "No site vouches for this file. The program code in it has:", signs.Lines, page));
                else if (e is not null && same == true && asked.Contains(e.Source) && page is null)
                    l.Add(new(SafetyKind.Removed, 2, m, $"{m.Name} was removed from {site}", "Its whole page is gone. Sites do that with harmful mods, but authors also take their own work down. Look up why before you play with it again.", signs.Lines));
                else if (e is not null && same == true && asked.Contains(e.Source) && page is not null)
                    l.Add(new(SafetyKind.Pulled, 1, m, $"This version of {m.Name} was taken down", $"The mod is still on {site}, but not this file. Updating to another version is the safe choice.", signs.Lines, page));
                else if (ids.GetValueOrDefault(m) is { } own && there.Values.FirstOrDefault(p => own.Contains(p.Slug) && p.Downloads > 50_000) is { } name)
                    l.Add(new(SafetyKind.Imitates, mods.Get(ModSource.CurseForge).Available ? 1 : 0, m, $"{m.Name} is not a file Modrinth knows", $"It calls itself the same as {name.Title}, which Modrinth has. Files from CurseForge or GitHub look like this too. If it came from anywhere else, take the one from the page.", signs.Lines, name.PageUrl));
                else l.Add(new(SafetyKind.Unknown, 0, m, $"{m.Name} is not known to the sites", "Nothing odd was found in it, but nobody vouches for it either.", signs.Lines));
            }
            return new SafetyReport([.. l.OrderByDescending(f => f.Weight).ThenBy(f => f.Kind).ThenBy(f => f.Mod.Name, StringComparer.CurrentCultureIgnoreCase)], files.Count, known.Count, problem);
        }, ct);
    }

    private static bool IsSlug(string s) => s.Length is > 2 and < 65 && s.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    // ---------- what the sites once knew ----------

    private void Remember(IEnumerable<(string? Hash, ModFile File)> l)
    {
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        foreach (var (h, f) in l)
            if (h is not null) Database.Exec(c, "INSERT INTO mods_seen(hash, source, project, version, seen_utc) VALUES($h,$s,$p,$v,$t) ON CONFLICT(hash) DO UPDATE SET seen_utc=$t", tx, ("$h", h), ("$s", f.Source.ToString()), ("$p", f.ProjectId), ("$v", f.VersionId), ("$t", Database.Iso(DateTime.UtcNow)));
        tx.Commit();
    }
    private IndexEntry? Seen(string hash)
    {
        using var c = db.Open();
        using var cmd = Database.Cmd(c, "SELECT source, project, version FROM mods_seen WHERE hash=$h", null, ("$h", hash));
        using var r = cmd.ExecuteReader();
        return r.Read() && Enum.TryParse<ModSource>(r.GetString(0), out var s) ? new IndexEntry(s, r.GetString(1), r.GetString(2), hash, "sha512") : null;
    }

    /// <summary>Null for a kind of hash that is not known here, or a file that cannot be read.</summary>
    private static string? Hash(string file, string format)
    {
        try
        {
            using HashAlgorithm? a = format.ToLowerInvariant() switch { "sha512" => SHA512.Create(), "sha256" => SHA256.Create(), "sha1" => SHA1.Create(), "md5" => MD5.Create(), _ => null };
            if (a is null) return null;
            using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 17);
            return Convert.ToHexStringLower(a.ComputeHash(s));
        }
        catch (Exception e) when (SafeIo.IsExpected(e)) { return null; }
    }

    // ---------- warning signs ----------

    private const long MostRead = 192L << 20;
    private static readonly string[] Logins = ["launcher_accounts", "launcher_msa_credentials", "Login Data", "Local Storage\\leveldb", "Local Storage/leveldb", "cookies.sqlite", "wallet.dat", "discordcanary", "\\discord\\", "/discord/Local"];
    private static readonly string[] Sends = ["discord.com/api/webhooks", "discordapp.com/api/webhooks", "api.telegram.org/bot"];
    private static readonly string[] Stays = ["CurrentVersion\\Run", "schtasks", "Start Menu\\Programs\\Startup", "Start Menu/Programs/Startup", "Add-MpPreference", "DisableRealtimeMonitoring"];
    private static readonly string[] Programs = [".exe", ".bat", ".cmd", ".ps1", ".vbs", ".scr", ".hta"];

    /// <summary>Looks for a few plain texts that programs stealing logins are known for. Anyone can hide from this, so finding nothing proves nothing.</summary>
    public static (int Weight, IReadOnlyList<string> Lines) Signs(string jar, CancellationToken ct = default)
    {
        bool logins = false, sends = false, stays = false;
        var inside = new List<string>();
        var left = MostRead;
        try
        {
            using var fs = new FileStream(jar, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Look(fs, 0);
        }
        catch (Exception e) when (SafeIo.IsExpected(e) || e is InvalidDataException) { }
        var l = new List<string>();
        if (logins) l.Add("names of the files where launchers, browsers or Discord keep logins");
        if (sends) l.Add("an address for sending messages to a Discord or Telegram channel");
        if (stays) l.Add("a way to start with Windows or to switch its protection off");
        if (inside.Count > 0) l.Add("a program inside the mod: " + string.Join(", ", inside.Take(3)));
        return (stays || logins && (sends || inside.Count > 0) ? 2 : logins || inside.Count > 0 ? 1 : 0, l);

        void Look(Stream s, int depth)
        {
            using var zip = new ZipArchive(s, ZipArchiveMode.Read, true);
            foreach (var e in zip.Entries)
            {
                ct.ThrowIfCancellationRequested();
                if (left <= 0) return;
                var x = Path.GetExtension(e.Name).ToLowerInvariant();
                if (Programs.Contains(x)) { if (!inside.Contains(e.Name)) inside.Add(e.Name); continue; }
                if (x is not (".class" or ".jar") || e.Length is <= 0 or > 64 << 20) continue;
                byte[] b;
                try { using var from = e.Open(); b = SafeIo.ReadAtMost(from, (int)Math.Min(64 << 20, left), (int)Math.Min(e.Length, 1 << 20)); }
                catch (InvalidDataException) { continue; }
                left -= b.Length;
                if (x == ".jar") { if (depth < 2) try { using var inner = new MemoryStream(b); Look(inner, depth + 1); } catch (InvalidDataException) { } continue; }
                logins |= Any(b, Logins);
                sends |= Any(b, Sends);
                stays |= Any(b, Stays);
            }
        }
    }
    private static bool Any(ReadOnlySpan<byte> b, string[] words)
    {
        foreach (var w in words)
        {
            if (b.IndexOf(Encoding.ASCII.GetBytes(w)) >= 0) return true;
        }
        return false;
    }
}
