using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using SleekHub.Core.Data;
using SleekHub.Core.Mods;

namespace SleekHub.Core.Minecraft;

/// <summary>Ties one installation to a mod list that friends share.</summary>
/// <param name="File">The list this PC keeps up to date, or null.</param>
/// <param name="Url">The list a friend keeps up to date, or null.</param>
/// <param name="Seen">Which state of the friend's list was last compared.</param>
/// <param name="Told">Which state the user was last told about.</param>
public sealed record PackLink(string GameDir, string Name, string? File, string? Url, string? Seen, string? Told, DateTime? CheckedUtc, string? Problem);

/// <summary>
/// Shared modpacks that stay in step. The one who makes the pack keeps a small list in a place friends can reach, such as a GitHub page or a Dropbox folder.
/// Friends give SleekHub the link, and it asks them when the list changed. Nothing is installed without their yes.
/// </summary>
public sealed partial class PackLinks(Database db)
{
    private const int MaxFile = 2 << 20;

    public IReadOnlyList<PackLink> All()
    {
        using var c = db.Open();
        using var cmd = Database.Cmd(c, "SELECT game_dir, name, file, url, seen, told, checked_utc, problem FROM pack_links", null);
        using var r = cmd.ExecuteReader();
        var l = new List<PackLink>();
        while (r.Read()) l.Add(new(r.GetString(0), r.GetString(1), r.StrOrNull("file"), r.StrOrNull("url"), r.StrOrNull("seen"), r.StrOrNull("told"), r.DateOrNull("checked_utc"), r.StrOrNull("problem")));
        return l;
    }
    public PackLink? Get(string gameDir) => All().FirstOrDefault(l => l.GameDir.Equals(gameDir, StringComparison.OrdinalIgnoreCase));
    public void Save(PackLink l)
    {
        using var c = db.Open();
        if (l.File is null && l.Url is null) Database.Exec(c, "DELETE FROM pack_links WHERE game_dir=$g COLLATE NOCASE", null, ("$g", l.GameDir));
        else Database.Exec(c, "INSERT OR REPLACE INTO pack_links(game_dir, name, file, url, seen, told, checked_utc, problem) VALUES($g,$n,$f,$u,$s,$t,$c,$p)", null,
            ("$g", Get(l.GameDir)?.GameDir ?? l.GameDir), ("$n", l.Name), ("$f", l.File), ("$u", l.Url), ("$s", l.Seen), ("$t", l.Told), ("$c", Database.Iso(l.CheckedUtc)), ("$p", l.Problem));
    }

    /// <summary>Turns the page a browser shows into the file behind it, for the places people usually put such a list.</summary>
    /// <returns>Null when this is not a link SleekHub would open.</returns>
    public static string? Direct(string text)
    {
        if (!Uri.TryCreate(text.Trim(), UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps || !u.IsDefaultPort || u.UserInfo.Length > 0 || u.HostNameType != UriHostNameType.Dns || !u.Host.Contains('.') || u.IsLoopback) return null;
        var s = u.GetComponents(UriComponents.Path, UriFormat.UriEscaped);
        switch (u.Host.ToLowerInvariant())
        {
            case "github.com" when Blob().Match(s) is { Success: true } m: return $"https://raw.githubusercontent.com/{m.Groups[1].Value}/{m.Groups[2].Value}";
            case "gist.github.com" when Gist().Match(s) is { Success: true } m: return $"https://gist.githubusercontent.com/{m.Value.TrimEnd('/')}/raw";
            case "drive.google.com" when DriveFile().Match(s) is { Success: true } m: return $"https://drive.google.com/uc?export=download&id={m.Groups[1].Value}";
            case "www.dropbox.com" or "dropbox.com":
                var q = u.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Where(x => !x.StartsWith("dl=", StringComparison.Ordinal) && !x.StartsWith("raw=", StringComparison.Ordinal)).Append("dl=1");
                return $"https://www.dropbox.com/{s}?{string.Join("&", q)}";
            default: return u.AbsoluteUri;
        }
    }
    [GeneratedRegex(@"^([\w.-]+/[\w.-]+)/(?:blob|raw)/(.+)$")] private static partial Regex Blob();
    [GeneratedRegex(@"^[\w-]+/[0-9a-f]{20,40}/?$")] private static partial Regex Gist();
    [GeneratedRegex(@"^file/d/([\w-]{10,100})(/|$)")] private static partial Regex DriveFile();

    /// <summary>Tells two states of a list apart by the mods in it. Names, order and layout do not count.</summary>
    public static string State(PackList p) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{p.Minecraft}|{p.Loader}|{string.Join('|', p.Mods.Select(m => m.Sha512).Order(StringComparer.Ordinal))}")))[..32];

    /// <exception cref="ModException">With a reason for the user.</exception>
    public static async Task<PackList> FetchAsync(HttpClient http, string url, CancellationToken ct)
    {
        try
        {
            using var r = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (r.RequestMessage?.RequestUri is { } end && end.Scheme != Uri.UriSchemeHttps) throw new ModException("The link leads to an address that is not secure.");
            if (r.StatusCode == System.Net.HttpStatusCode.NotFound) throw new ModException("There is nothing behind this link any more.");
            if (!r.IsSuccessStatusCode) throw new ModException($"The link could not be read (error {(int)r.StatusCode}).");
            using var ms = new MemoryStream();
            if (!await Http.CopyAsync(r.Content, ms, MaxFile, null, ct)) throw new ModException("What is behind this link is far too big for a mod list.");
            return PackMatch.Parse(new UTF8Encoding(false).GetString(ms.ToArray()).TrimStart('\uFEFF'));
        }
        catch (InvalidDataException e) { throw new ModException("The link does not lead to a mod list from SleekHub. It has to lead to the file itself.", e); }
        catch (Exception e) when (e is HttpRequestException or IOException) { throw new ModException("The link could not be reached. Check your internet connection.", e); }
        catch (OperationCanceledException e) when (!ct.IsCancellationRequested) { throw new ModException("The link took too long to answer.", e); }
    }

    /// <summary>Writes the list only when its mods changed, so that a synced folder has nothing to upload otherwise.</summary>
    /// <returns>Whether the file is new.</returns>
    public static bool Write(string file, PackList list)
    {
        try { if (File.Exists(file) && State(PackMatch.Open(file)) == State(list)) return false; } catch (InvalidDataException) { }
        if (File.Exists(file) && !Path.GetExtension(file).Equals(PackMatch.Extension, StringComparison.OrdinalIgnoreCase)) throw new IOException("That file is not a mod list from SleekHub.");
        var tmp = file + ".part";
        File.WriteAllText(tmp, PackMatch.Write(list));
        File.Move(tmp, file, true);
        return true;
    }
}
