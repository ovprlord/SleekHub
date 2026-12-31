namespace SleekHub.Core.Games;

public sealed record Clip(string Path, long Size, DateTime ChangedUtc)
{
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);
    public string Folder => System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(Path) ?? "");
}
/// <param name="Height">Null keeps the picture size.</param>
public sealed record ClipPlan(uint VideoBitrate, uint AudioBitrate, uint? Height);

public static class Clips
{
    private static readonly string[] Types = [".mp4", ".mov", ".mkv", ".webm", ".avi", ".wmv", ".m4v"];

    /// <summary>Recordings in the Videos folder, where Game Bar, NVIDIA, AMD and OBS put theirs. Newest first.</summary>
    public static IReadOnlyList<Clip> Find(IEnumerable<string> folders, int max = 1000)
    {
        var o = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden };
        var l = new Dictionary<string, Clip>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in folders.Where(Directory.Exists))
            try { foreach (var i in new DirectoryInfo(f).EnumerateFiles("*", o)) if (Types.Contains(i.Extension.ToLowerInvariant())) l[i.FullName] = new Clip(i.FullName, i.Length, i.LastWriteTimeUtc); }
            catch (Exception e) when (SafeIo.IsExpected(e)) { }
        return [.. l.Values.OrderByDescending(c => c.ChangedUtc).Take(max)];
    }

    public const string Unknown = "Other videos";
    /// <summary>Which game a recording is of, from the folder its recorder made or the name it gave. Null when nothing says so.</summary>
    /// <param name="titles">From <see cref="Titles"/>.</param>
    public static string? GameOf(Clip c, IReadOnlyDictionary<string, string> titles)
    {
        if (titles.TryGetValue(Captures.Key(c.Folder), out var byFolder)) return byFolder;
        // "Rally Unlimited 2026-03-01 20-15-33", "Rally Unlimited 2026.03.01 - 20.15.33.02.DVR", "Rally Unlimited_2026.03.01-20.15".
        var n = System.Text.RegularExpressions.Regex.Replace(c.Name, @"[\s_-]+(19|20)\d\d[-_. ]\d{1,2}[-_. ]\d{1,2}.*$", "");
        return titles.GetValueOrDefault(Captures.Key(n)) ?? titles.GetValueOrDefault(Captures.Key(Captures.BeforeDate(c.Name)));
    }
    public static IReadOnlyDictionary<string, string> Titles(IEnumerable<Game> games)
    {
        var d = new Dictionary<string, string>();
        foreach (var g in games) foreach (var t in new[] { g.Title, g.DetectedTitle }) if (Captures.Key(t) is { Length: > 1 } k) d.TryAdd(k, g.Title);
        return d;
    }

    /// <summary>Where each video would go when every game gets its own folder. What is there already, or is of no known game, stays.</summary>
    public static IReadOnlyList<(string From, string To)> Sort(IEnumerable<Clip> clips, IReadOnlyDictionary<string, string> titles, string videos)
    {
        var l = new List<(string, string)>();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in clips)
        {
            if (GameOf(c, titles) is not { } g || titles.TryGetValue(Captures.Key(c.Folder), out var there) && there == g) continue;
            var dir = Path.Combine(videos, SafeName(g));
            var to = Path.Combine(dir, Path.GetFileName(c.Path));
            for (var n = 2; File.Exists(to) || !taken.Add(to); n++) to = Path.Combine(dir, $"{c.Name} {n}{Path.GetExtension(c.Path)}");
            l.Add((c.Path, to));
        }
        return l;
    }
    /// <summary>Moves within one drive, so nothing is copied and nothing can be half done.</summary>
    /// <returns>What was moved, to be able to go back.</returns>
    public static IReadOnlyList<(string From, string To)> Move(IEnumerable<(string From, string To)> plan, Action<string, Exception> failed)
    {
        var done = new List<(string, string)>();
        foreach (var (from, to) in plan)
            try { Directory.CreateDirectory(Path.GetDirectoryName(to)!); File.Move(from, to); done.Add((from, to)); }
            catch (Exception e) when (SafeIo.IsExpected(e)) { failed(from, e); }
        return done;
    }
    private static string SafeName(string s)
    {
        var bad = "<>:\"/\\|?*".ToCharArray();
        var n = new string([.. s.Where(c => !bad.Contains(c) && !char.IsControl(c))]).Trim(' ', '.');
        return n.Length == 0 ? "Game" : n.Length > 80 ? n[..80].Trim() : n;
    }

    /// <summary>The bitrate that fits a clip into a size, with a tenth to spare because encoders overshoot. Null when it could only look awful.</summary>
    public static ClipPlan? Fit(double seconds, long maxBytes, uint height)
    {
        if (seconds <= 0) return null;
        var total = maxBytes * 8 * 0.9 / seconds;
        var audio = total > 1_500_000 ? 128_000u : 96_000u;
        var video = total - audio;
        if (video < 250_000) return null;
        // Fewer pixels look better than a full picture that is starved of data.
        uint want = video >= 6_000_000 ? 1440u : video >= 3_000_000 ? 1080u : video >= 1_300_000 ? 720u : video >= 700_000 ? 540u : 360u;
        return new ClipPlan((uint)Math.Min(video, 20_000_000), audio, want < height ? want : null);
    }

    /// <summary>A name for a new clip in the game's folder under Videos.</summary>
    public static string NewFile(string videos, string game, DateTime now)
    {
        var name = SafeName(game);
        var dir = Path.Combine(videos, name);
        Directory.CreateDirectory(dir);
        var p = Path.Combine(dir, $"{name} {now:yyyy-MM-dd HH-mm-ss}.mp4");
        for (var n = 2; File.Exists(p); n++) p = Path.Combine(dir, $"{name} {now:yyyy-MM-dd HH-mm-ss} {n}.mp4");
        return p;
    }

    public static string FreeName(string source, string suffix)
    {
        var dir = Path.GetDirectoryName(source)!;
        var name = Path.GetFileNameWithoutExtension(source) + " " + suffix;
        var f = Path.Combine(dir, name + ".mp4");
        for (var n = 2; File.Exists(f); n++) f = Path.Combine(dir, $"{name} {n}.mp4");
        return f;
    }
}
