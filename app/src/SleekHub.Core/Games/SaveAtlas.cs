using System.Net;
using System.Text;

namespace SleekHub.Core.Games;

/// <param name="Registry">The game keeps saves in Windows' registry, which a copy of a folder does not hold.</param>
public sealed record SavePlaces(IReadOnlyList<string> Folders, bool Registry);

/// <summary>
/// Where about twenty thousand games keep their saves, from the free list of the Ludusavi project, which is made from PCGamingWiki. The list is
/// fetched from its own page when it is first needed, and cut down to what matters on Windows. It is read from the drive, never kept in memory.
/// </summary>
public sealed class SaveAtlas(HttpClient http, KnownPaths paths, string file, IAppLog log)
{
    public const string Page = "https://github.com/mtkennerly/ludusavi-manifest";
    private const string Source = "https://raw.githubusercontent.com/mtkennerly/ludusavi-manifest/master/data/manifest.yaml";
    private static readonly TimeSpan Fresh = TimeSpan.FromDays(14);
    private readonly SemaphoreSlim _one = new(1);
    private DateTime _tried;

    public bool There => File.Exists(file);

    /// <summary>Fetches the list when there is none or it is two weeks old. Without a connection the old one does.</summary>
    public async Task EnsureAsync(CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            if (There && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < Fresh || DateTime.UtcNow - _tried < TimeSpan.FromMinutes(10)) return;
            _tried = DateTime.UtcNow;
            using var r = await http.GetAsync(Source, HttpCompletionOption.ResponseHeadersRead, ct);
            if (r.StatusCode != HttpStatusCode.OK) { log.Info($"The list of save folders answered {(int)r.StatusCode}"); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var tmp = file + ".part";
            int n;
            await using (var s = await r.Content.ReadAsStreamAsync(ct))
                n = await Task.Run(() => { using var from = new StreamReader(s, Encoding.UTF8, false, 1 << 16); using var to = new StreamWriter(tmp, false, new UTF8Encoding(false), 1 << 16); return Shrink(from, to, ct); }, ct);
            if (n < 1000) { File.Delete(tmp); log.Info("The list of save folders looks different from before, so the old one stays"); return; }
            File.Move(tmp, file, true);
            log.Info($"Save folders of {n} games are known");
        }
        catch (Exception e) when (e is HttpRequestException or InvalidDataException || SafeIo.IsExpected(e) || e is OperationCanceledException && !ct.IsCancellationRequested) { log.Error("The list of save folders", e); }
        finally { _one.Release(); }
    }

    // ---------- making it small ----------

    /// <summary>
    /// The list is YAML written by a program, always with the same indents, so it can be read line by line. One line is kept for each game:
    /// name, numbers in the stores, folder names, places and whether the registry is used, with tabs between.
    /// </summary>
    public static int Shrink(TextReader from, TextWriter to, CancellationToken ct = default)
    {
        var count = 0;
        long read = 0;
        string? name = null, part = null, path = null, list = null;
        var ids = new List<string>();
        var dirs = new List<string>();
        var places = new List<string>();
        bool registry = false, save = false, anyTag = false, windows = false, anySystem = false;
        void EndPath()
        {
            if (path is null) return;
            var ok = (save || !anyTag) && (windows || !anySystem);
            if (ok && part == "files" && !places.Contains(path)) places.Add(path);
            if (ok && part == "registry") registry = true;
            path = null;
        }
        void EndGame()
        {
            EndPath();
            if (name is not null && (places.Count > 0 || registry)) { to.Write($"{Clean(name)}\t{string.Join(',', ids)}\t{string.Join('|', dirs.Select(Clean))}\t{string.Join('|', places.Select(Clean))}\t{(registry ? 1 : 0)}\n"); count++; }
            (name, part, list, registry) = (null, null, null, false);
            ids.Clear(); dirs.Clear(); places.Clear();
        }
        while (from.ReadLine() is { } line)
        {
            if ((read += line.Length) > 200L << 20) throw new InvalidDataException("The list is far longer than expected.");
            if ((count & 1023) == 0) ct.ThrowIfCancellationRequested();
            var t = line.TrimStart(' ');
            if (t.Length == 0 || t[0] == '#' || t == "---") continue;
            var indent = line.Length - t.Length;
            if (indent == 0) { EndGame(); name = Key(t); continue; }
            if (name is null) continue;
            if (indent == 2) { EndPath(); part = Key(t); continue; }
            switch (part)
            {
                case "files" or "registry":
                    if (indent == 4) { EndPath(); path = Key(t); list = null; (save, anyTag, windows, anySystem) = (false, false, false, false); }
                    else if (t is "tags:" or "when:") list = t;
                    else if (list == "tags:" && t.StartsWith("- ", StringComparison.Ordinal)) { anyTag = true; save |= t == "- save"; }
                    else if (list == "when:" && t.TrimStart('-', ' ') is var w && w.StartsWith("os: ", StringComparison.Ordinal)) { anySystem = true; windows |= w == "os: windows"; }
                    break;
                case "installDir" when indent == 4: dirs.Add(Key(t)); break;
                case "steam" when t.StartsWith("id: ", StringComparison.Ordinal): ids.Add("s" + t[4..]); break;
                case "gog" when t.StartsWith("id: ", StringComparison.Ordinal): ids.Add("g" + t[4..]); break;
                case "id" when indent == 4: list = t; break;
                case "id" when t.StartsWith("- ", StringComparison.Ordinal): if (list is "steamExtra:" or "gogExtra:") ids.Add(list[0] + t[2..]); break;
            }
        }
        EndGame();
        return count;
    }

    private static string Clean(string s) => s.Replace('\t', ' ').Replace('\n', ' ').Replace('|', ' ');
    /// <summary>The name before the colon, with YAML's quotes taken off.</summary>
    private static string Key(string t)
    {
        if (t[0] == '"')
        {
            var sb = new StringBuilder();
            for (var i = 1; i < t.Length && t[i] != '"'; i++)
            {
                if (t[i] != '\\' || i + 1 >= t.Length) { sb.Append(t[i]); continue; }
                var c = t[++i];
                var n = c switch { 'x' => 2, 'u' => 4, 'U' => 8, _ => 0 };
                if (n > 0 && i + n < t.Length && int.TryParse(t.AsSpan(i + 1, n), System.Globalization.NumberStyles.HexNumber, null, out var u) && Rune.IsValid(u)) { sb.Append(new Rune(u)); i += n; }
                else sb.Append(c switch { 't' => '\t', 'n' => '\n', _ => c });
            }
            return sb.ToString();
        }
        if (t[0] == '\'') { var end = 1; while (end < t.Length && (t[end] != '\'' || end + 1 < t.Length && t[end + 1] == '\'')) end += t[end] == '\'' ? 2 : 1; return t[1..Math.Min(end, t.Length)].Replace("''", "'"); }
        var at = t.EndsWith(':') ? t.Length - 1 : t.IndexOf(": ", StringComparison.Ordinal);
        return at < 0 ? t : t[..at];
    }

    // ---------- looking a game up ----------

    /// <param name="steam">Steam's own folder.</param>
    /// <returns>Folders that are really there. Null when the list does not know the game.</returns>
    public SavePlaces? Find(Game g, string? steam, CancellationToken ct = default)
    {
        if (!There) return null;
        var id = g.Platform switch { GamePlatform.Steam => "s" + g.PlatformId, GamePlatform.Gog => "g" + g.PlatformId, _ => null };
        var names = new[] { g.DetectedTitle, g.Title }.OfType<string>().Select(Plain).Where(n => n.Length > 1).ToHashSet();
        var dir = g.InstallDir is { Length: > 3 } d ? Path.GetFileName(d.TrimEnd('\\', '/')) : null;
        string[]? best = null;
        var rank = 0;
        try
        {
            foreach (var line in File.ReadLines(file))
            {
                ct.ThrowIfCancellationRequested();
                var f = line.Split('\t');
                if (f.Length < 5) continue;
                var r = id is not null && f[1].Split(',').Contains(id) ? 3 : names.Contains(Plain(f[0])) ? 2 : dir is not null && f[2].Split('|').Contains(dir, StringComparer.OrdinalIgnoreCase) ? 1 : 0;
                if (r > rank) (best, rank) = (f, r);
                if (rank == 3) break;
            }
        }
        catch (Exception e) when (SafeIo.IsExpected(e)) { return null; }
        if (best is null) return null;
        var found = new List<string>();
        foreach (var p in best[3].Split('|', StringSplitOptions.RemoveEmptyEntries)) foreach (var x in Expand(p, g, steam)) if (!found.Contains(x, StringComparer.OrdinalIgnoreCase)) found.Add(x);
        return new SavePlaces(found, best[4] == "1");
    }
    private static string Plain(string s) => new([.. s.ToLowerInvariant().Where(char.IsLetterOrDigit)]);

    private IEnumerable<string> Expand(string place, Game g, string? steam)
    {
        var docs = Path.Combine(paths.UserProfile, "Documents");
        var end = place.IndexOf('>');
        if (place[0] != '<' || end < 0) return [];
        string?[] roots = place[1..end] switch
        {
            "base" => [g.InstallDir],
            "root" => [steam],
            "game" => [], // only makes sense below the folder of a store
            "home" => [paths.UserProfile],
            "winAppData" => [paths.RoamingAppData],
            "winLocalAppData" => [paths.LocalAppData],
            "winLocalAppDataLow" => [Path.Combine(paths.UserProfile, "AppData", "LocalLow")],
            "winDocuments" => [docs, Path.Combine(paths.UserProfile, "OneDrive", "Documents")],
            "winProgramData" => [paths.ProgramData],
            "winPublic" => [Path.Combine(Path.GetDirectoryName(paths.UserProfile) ?? paths.UserProfile, "Public")],
            _ => [],
        };
        var parts = place[(end + 1)..].Split('/', StringSplitOptions.RemoveEmptyEntries).Select(p => p
            .Replace("<storeGameId>", g.PlatformId, StringComparison.Ordinal).Replace("<osUserName>", Path.GetFileName(paths.UserProfile), StringComparison.Ordinal).Replace("<storeUserId>", "*", StringComparison.Ordinal)).ToList();
        if (parts.Any(p => p is ".." or "." || p.Contains('<') || p.Contains(':'))) return [];
        // What is left open at the end, such as *.sav or one folder for each account, belongs to the folder above it.
        while (parts.Count > 0 && parts[^1].IndexOfAny(['*', '?', '[', '{']) >= 0) parts.RemoveAt(parts.Count - 1);
        var now = roots.OfType<string>().Where(r => r.Length > 0).ToList();
        foreach (var p in parts) now = [.. (p.IndexOfAny(['*', '?', '[', '{']) >= 0 ? now.SelectMany(n => SafeIo.Dirs(n)).Where(d => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(p, Path.GetFileName(d))) : now.Select(n => Path.Combine(n, p))).Take(40)];
        // A place can also name a file. Its folder is what gets copied, unless that is the whole game.
        return now.Select(n => File.Exists(n) ? Path.GetDirectoryName(n)! : n).Where(n => Directory.Exists(n) && !(g.InstallDir is { } i && n.TrimEnd('\\', '/').Equals(i.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)));
    }
}
