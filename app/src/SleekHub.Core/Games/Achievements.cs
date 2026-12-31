using System.Text;
using System.Text.Json;

namespace SleekHub.Core.Games;

/// <param name="Hidden">Steam keeps what it is for secret until you have it.</param>
/// <param name="Rarity">How many players have it, in percent, when Steam has noted that on this PC.</param>
public sealed record Achievement(string Id, string Name, string Text, bool Hidden, DateTime? UnlockedUtc, bool Unlocked, double? Rarity);
public sealed record AchievementList(string AppId, IReadOnlyList<Achievement> All)
{
    public int Done => All.Count(a => a.Unlocked);
}

/// <summary>
/// Reads achievements from the two files Steam itself keeps for each game: what there is, and what you have. Nothing is asked over the internet,
/// and nothing is written. Steam makes these files when a game with achievements has been started on this PC.
/// </summary>
public static class Achievements
{
    private const int Largest = 40_000_000;

    /// <summary>The account that used Steam last on this PC, from the folders Steam has for each.</summary>
    public static IReadOnlyList<string> Accounts(string steam) =>
        [.. SafeIo.Dirs(Path.Combine(steam, "userdata")).Where(d => Path.GetFileName(d) is var n && n != "0" && n.All(char.IsAsciiDigit)).OrderByDescending(d => { try { return File.GetLastWriteTimeUtc(Path.Combine(d, "config", "localconfig.vdf")); } catch (Exception e) when (SafeIo.IsExpected(e)) { return default; } }).Select(d => Path.GetFileName(d))];

    /// <returns>Null when Steam has nothing about this game here.</returns>
    public static AchievementList? Read(string steam, string account, string appId, string language = "english")
    {
        if (!appId.All(char.IsAsciiDigit) || !account.All(char.IsAsciiDigit)) return null;
        var stats = Path.Combine(steam, "appcache", "stats");
        if (Load(Path.Combine(stats, $"UserGameStatsSchema_{appId}.bin")) is not { } schema) return null;
        var mine = Load(Path.Combine(stats, $"UserGameStats_{account}_{appId}.bin"));
        var l = Parse(schema, mine, language, Rarities(Path.Combine(steam, "userdata", account, "config", "librarycache", appId + ".json")));
        return l.Count == 0 ? null : new(appId, l);
    }
    private static BinaryVdf? Load(string file)
    {
        try { return File.Exists(file) && new FileInfo(file).Length < Largest ? BinaryVdf.Parse(File.ReadAllBytes(file)) : null; }
        catch (Exception e) when (SafeIo.IsExpected(e) || e is InvalidDataException) { return null; }
    }

    public static IReadOnlyList<Achievement> Parse(BinaryVdf schema, BinaryVdf? mine, string language, IReadOnlyDictionary<string, double> rarity)
    {
        var l = new List<Achievement>();
        var stats = schema.Children.Values.Select(c => c["stats"]).FirstOrDefault(s => s is not null);
        var have = mine?["cache"] ?? mine?.Children.Values.FirstOrDefault(c => c.Children.Count > 0);
        foreach (var (id, stat) in stats?.Children ?? [])
        {
            // Other kinds of statistics, such as kills, have no "bits".
            if (stat["bits"] is not { } bits) continue;
            var got = have?[id];
            var data = (uint)(got?["data"]?.Number ?? 0);
            foreach (var (bit, a) in bits.Children)
            {
                if (a["name"]?.Text is not { Length: > 0 } name || !int.TryParse(bit, out var n) || n is < 0 or > 31) continue;
                var show = a["display"];
                string Say(string part) => show?[part] is not { } p ? "" : p.Text ?? p[language]?.Text ?? p["english"]?.Text ?? "";
                var on = (data >> n & 1) == 1;
                var at = got?["AchievementTimes"]?[bit]?.Number is > 0 and var t ? DateTimeOffset.FromUnixTimeSeconds(t).UtcDateTime : (DateTime?)null;
                l.Add(new(name, Say("name") is { Length: > 0 } s ? s : name, Say("desc"), show?["hidden"] is { } h && (h.Text == "1" || h.Number == 1), on ? at : null, on, rarity.TryGetValue(name, out var r) ? r : null));
            }
        }
        return l;
    }

    /// <summary>Steam's library page notes how rare achievements are. Not every game has been looked at there.</summary>
    public static IReadOnlyDictionary<string, double> Rarities(string file)
    {
        var d = new Dictionary<string, double>();
        void Walk(JsonElement e, int deep)
        {
            if (deep > 12) return;
            if (e.ValueKind == JsonValueKind.Array) foreach (var x in e.EnumerateArray()) Walk(x, deep + 1);
            if (e.ValueKind != JsonValueKind.Object) return;
            if (e.TryGetProperty("strID", out var id) && id.ValueKind == JsonValueKind.String && e.TryGetProperty("flAchieved", out var f) && f.TryGetDouble(out var v) && v is > 0 and <= 100) { d.TryAdd(id.GetString()!, v); return; }
            foreach (var p in e.EnumerateObject()) Walk(p.Value, deep + 1);
        }
        try { if (File.Exists(file) && new FileInfo(file).Length < Largest) { using var j = JsonDocument.Parse(File.ReadAllBytes(file)); Walk(j.RootElement, 0); } }
        catch (Exception e) when (SafeIo.IsExpected(e) || e is JsonException or InvalidOperationException) { }
        return d;
    }

    /// <summary>What is left, the ones most players have first: those are the nearest.</summary>
    public static IReadOnlyList<Achievement> Left(AchievementList l) => [.. l.All.Where(a => !a.Unlocked).OrderBy(a => a.Hidden).ThenByDescending(a => a.Rarity ?? -1)];

    /// <summary>Steam's names for the languages SleekHub has.</summary>
    public static string SteamLanguage(string code) => code switch { "pt" => "brazilian", "es" => "spanish", "ru" => "russian", "fr" => "french", "de" => "german", "it" => "italian", "pl" => "polish", "tr" => "turkish", "uk" => "ukrainian", "nl" => "dutch", "id" => "indonesian", "zh" => "schinese", "ja" => "japanese", "ko" => "koreana", _ => "english" };
}

/// <summary>Valve's KeyValues in binary form.</summary>
public sealed class BinaryVdf
{
    public string? Text { get; private init; }
    public long? Number { get; private init; }
    public Dictionary<string, BinaryVdf> Children { get; } = new(StringComparer.OrdinalIgnoreCase);
    public BinaryVdf? this[string key] => Children.GetValueOrDefault(key);

    /// <exception cref="InvalidDataException">Damaged, or another kind of file.</exception>
    public static BinaryVdf Parse(ReadOnlySpan<byte> b)
    {
        var root = new BinaryVdf();
        var pos = 0;
        Into(root, b, ref pos, 0);
        return root;
    }

    private static void Into(BinaryVdf node, ReadOnlySpan<byte> b, ref int pos, int depth)
    {
        if (depth > 40) throw new InvalidDataException("Too deep.");
        while (pos < b.Length)
        {
            var type = b[pos++];
            if (type is 8 or 11) return;
            var key = Str(b, ref pos);
            BinaryVdf v;
            switch (type)
            {
                case 0: v = new(); Into(v, b, ref pos, depth + 1); break;
                case 1: v = new() { Text = Str(b, ref pos) }; break;
                case 2 or 4 or 6: v = new() { Number = BitConverter.ToInt32(Take(b, ref pos, 4)) }; break;
                case 3: v = new() { Number = (long)Math.Clamp(BitConverter.ToSingle(Take(b, ref pos, 4)), -1e15f, 1e15f) }; break;
                case 7 or 10: v = new() { Number = BitConverter.ToInt64(Take(b, ref pos, 8)) }; break;
                default: throw new InvalidDataException("Not a file of this kind.");
            }
            node.Children[key] = v;
        }
    }
    private static ReadOnlySpan<byte> Take(ReadOnlySpan<byte> b, ref int pos, int n) { if (pos + n > b.Length) throw new InvalidDataException("It ends too early."); pos += n; return b.Slice(pos - n, n); }
    private static string Str(ReadOnlySpan<byte> b, ref int pos)
    {
        var n = b[pos..].IndexOf((byte)0);
        if (n < 0) throw new InvalidDataException("It ends too early.");
        var s = Encoding.UTF8.GetString(b.Slice(pos, n));
        pos += n + 1;
        return s;
    }
}
