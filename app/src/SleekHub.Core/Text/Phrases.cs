using System.Collections.Concurrent;
using System.Text;

namespace SleekHub.Core.Text;

/// <summary>
/// Turns SleekHub's English text into another language at the moment it is shown. The program itself keeps working with the English text, so what
/// it stores and compares is the same in every language. A sentence with changing parts is written as "{0} was added"; {n} stands for a number, {d}
/// for something with a number in it such as a date, and {t} for another whole sentence.
/// Text without a translation stays English.
/// </summary>
public sealed class Phrases
{
    /// <param name="Culture">For dates and numbers when Windows itself speaks another language.</param>
    /// <param name="Whole">False while only the texts seen most are translated.</param>
    public sealed record Language(string Code, string Name, string Culture = "", bool Whole = false);
    /// <summary>English first. Each other one has a file in Languages, with an English line followed by its translation.</summary>
    public static IReadOnlyList<Language> All { get; } = 
    [
        new("en", "English", "en-US", true), new("pt", "Português (Brasil)", "pt-BR", true), new("es", "Español", "es-ES", true),
        new("ru", "Русский", "ru-RU", true), new("fr", "Français", "fr-FR", true), new("de", "Deutsch", "de-DE", true), new("it", "Italiano", "it-IT", true), new("pl", "Polski", "pl-PL", true), new("tr", "Türkçe", "tr-TR", true),
        new("uk", "Українська", "uk-UA", true), new("nl", "Nederlands", "nl-NL", true), new("id", "Bahasa Indonesia", "id-ID", true), new("zh", "简体中文", "zh-CN", true), new("ja", "日本語", "ja-JP", true), new("ko", "한국어", "ko-KR", true),
    ];

    private sealed record Pattern(string[] Literals, string[] Holes, string To, int Weight);
    private readonly Dictionary<string, string> _exact = new(StringComparer.Ordinal);
    private readonly Dictionary<char, List<Pattern>> _starts = [];
    private readonly List<Pattern> _open = []; // these begin with a changing part
    private readonly ConcurrentDictionary<string, string> _seen = new(StringComparer.Ordinal);
    public string Code { get; }
    /// <summary>Called with each text that has no translation. Only used to find what was forgotten.</summary>
    public Action<string>? Missing { get; set; }

    public Phrases(string code, IEnumerable<KeyValuePair<string, string>> pairs)
    {
        Code = code;
        foreach (var (en, to) in pairs)
        {
            if (!en.Contains('{')) { _exact[en] = to; continue; }
            var (literals, holes) = Split(en);
            var p = new Pattern(literals, holes, to, literals.Sum(l => l.Length));
            if (literals[0].Length == 0) _open.Add(p);
            else if (_starts.TryGetValue(literals[0][0], out var l)) l.Add(p); else _starts[literals[0][0]] = [p];
        }
        // The pattern that says the most wins.
        foreach (var l in _starts.Values.Append(_open)) l.Sort((a, b) => b.Weight.CompareTo(a.Weight));
    }

    /// <summary>The language for a setting. "" follows Windows. Null means English, where nothing has to be done.</summary>
    public static Phrases? Load(string setting, string windows)
    {
        var code = Pick(setting, windows);
        if (code == "en") return null;
        using var s = typeof(Phrases).Assembly.GetManifestResourceStream($"Languages.{code}.txt");
        return s is null ? null : new(code, Read(new StreamReader(s, Encoding.UTF8)));
    }
    public static string Pick(string setting, string windows)
    {
        // Taiwan and Hong Kong write other characters, which are not here yet.
        if (setting.Length == 0 && windows is "zh-TW" or "zh-HK" or "zh-MO" || setting.Length == 0 && windows.StartsWith("zh-Hant", StringComparison.OrdinalIgnoreCase)) return "en";
        var want = (setting.Length > 0 ? setting : windows).Split('-')[0].ToLowerInvariant();
        return All.Any(l => l.Code == want) ? want : "en";
    }

    /// <summary>An English line, then its translation, then an empty line. "\n" stands for a line break, and lines starting with # are notes.</summary>
    public static IEnumerable<KeyValuePair<string, string>> Read(TextReader r)
    {
        string? en = null;
        while (r.ReadLine() is { } line)
        {
            if (line.Length == 0) { en = null; continue; }
            if (en is null && line[0] == '#') continue;
            line = line.Replace("\\n", "\n", StringComparison.Ordinal);
            if (en is null) en = line; else { yield return new(en, line); en = null; }
        }
    }

    public string Show(string s)
    {
        if (s.Length < 2 || s.Length > 2000 || !s.Any(char.IsAsciiLetter)) return s;
        if (_seen.TryGetValue(s, out var known)) return known;
        if (_seen.Count > 3000) _seen.Clear();
        var core = s.Trim(' ');
        if (core.Length < 2) return s;
        return _seen[s] = Find(core, 0, true) is { } to ? core.Length == s.Length ? to : s.Replace(core, to, StringComparison.Ordinal) : s;
    }

    private string? Find(string s, int depth, bool report)
    {
        if (_exact.TryGetValue(s, out var e)) return e;
        _starts.TryGetValue(s[0], out var l);
        List<(string Text, string Gap, string? To)>? done = null;
        // "It crashed {0}" must not take the sentences that follow for its changing part, so the sentences alone go first when most of them are known. The rest are names.
        if ((l is null ? null : Match(l, s, depth, whole: true)) is { } wa) return wa;
        if (Match(_open, s, depth, whole: true) is { } wb) return wb;
        if (depth < 4 && Pieces(s) is { } pieces)
        {
            done = [.. pieces.Select(p => (p.Text, p.Gap, p.Text.Length > 1 ? Find(p.Text, depth + 1, false) : null))];
            if (done.Count(p => p.To is not null) * 2 > done.Count) { if (report) Forgotten(done, depth); return Join(done); }
        }
        // A short text that became a sentence: "Installed" is known, "Installed." is the same with a full stop.
        if (done is null && s.Length > 2 && s[^1] == '.' && s[^2] != '.' && depth < 4 && Find(s[..^1], depth + 1, false) is { } dot) return dot + (Code is "zh" or "ja" ? "。" : ".");
        if ((l is null ? null : Match(l, s, depth)) is { } a) return a;
        if (Match(_open, s, depth) is { } b) return b;
        if (done is not null)
        {
            if (report) Forgotten(done, depth);
            return done.Any(p => p.To is not null) ? Join(done) : null;
        }
        if (Part(s, depth) is { } list) return list;
        if (report) Missing?.Invoke(s);
        return null;
    }

    private void Forgotten(List<(string Text, string Gap, string? To)> l, int depth) { foreach (var p in l) if (p.To is null && p.Text.Length > 1) Find(p.Text, depth + 1, true); }
    private static string Join(List<(string Text, string Gap, string? To)> l) => string.Concat(l.Select(p => (p.To ?? p.Text) + p.Gap));

    /// <summary>What fills a hole is often the name of a game or mod, so only whole known texts and counts such as "3 mods" are looked up there.</summary>
    private string? Part(string s, int depth)
    {
        if (_exact.TryGetValue(s, out var e)) return e;
        if (Match(_open, s, depth, true) is { } c) return c;
        if (!s.Contains(", ", StringComparison.Ordinal)) return null;
        var l = s.Split(", ").Select(x => x.Length > 0 ? Part(x, depth) : null).ToList();
        return l.Contains(null) ? null : string.Join(", ", l);
    }

    private string? Match(List<Pattern> patterns, string s, int depth, bool counts = false, bool whole = false)
    {
        foreach (var p in patterns)
        {
            if (counts && p.Holes[0][0] != 'n') continue;
            var n = p.Holes.Length;
            if (s.Length <= p.Weight || !s.StartsWith(p.Literals[0], StringComparison.Ordinal) || !s.EndsWith(p.Literals[n], StringComparison.Ordinal)) continue;
            var parts = new string[n]; var at = p.Literals[0].Length; var end = s.Length - p.Literals[n].Length; var ok = true;
            for (var i = 0; i < n && ok; i++)
            {
                var next = i == n - 1 ? end : s.IndexOf(p.Literals[i + 1], Math.Min(at + 1, s.Length), StringComparison.Ordinal);
                if (next <= at || next > end) { ok = false; break; }
                parts[i] = s[at..next];
                if (whole && (SeveralPieces(parts[i]) || parts[i][^1] == '.')) { ok = false; break; }
                ok = p.Holes[i][0] switch
                {
                    'n' => parts[i].Any(char.IsDigit) && parts[i].All(c => char.IsDigit(c) || c is '.' or ',' or '\u00A0' or '\u202F' or '-'),
                    'd' => parts[i].Any(char.IsDigit),
                    _ => true,
                };
                at = next + p.Literals[i + 1].Length;
            }
            if (!ok) continue;
            var (lit, holes) = Split(p.To);
            var to = new StringBuilder(lit[0]);
            for (var i = 0; i < holes.Length; i++)
            {
                var k = Array.IndexOf(p.Holes, holes[i]);
                if (k >= 0) to.Append(p.Holes[k][0] == 'n' || depth > 3 ? parts[k] : (p.Holes[k][0] == 't' ? Find(parts[k], depth + 1, false) : Part(parts[k], depth + 1)) ?? parts[k]);
                to.Append(lit[i + 1]);
            }
            return to.ToString();
        }
        return null;
    }

    private static readonly string[] Gaps = ["\n", "  ·  ", " · ", "  "];
    /// <summary>Texts are often put together from sentences or from parts with a dot between them. Each part is then looked up alone.</summary>
    private static List<(string Text, string Gap)>? Pieces(string s)
    {
        foreach (var g in Gaps)
            if (s.Contains(g, StringComparison.Ordinal)) { var p = s.Split(g); return [.. p.Select((x, i) => (x, i < p.Length - 1 ? g : ""))]; }
        List<(string, string)> l = []; var from = 0;
        for (var i = 1; i < s.Length - 2; i++)
            if (Ends(s, i, from)) { l.Add((s[from..(i + 1)], " ")); from = i + 2; }
        if (l.Count == 0) return null;
        l.Add((s[from..], ""));
        return l;
    }

    /// <summary>A full stop with a new sentence after it. The one in "1. First" belongs to the number.</summary>
    private static bool Ends(string s, int i, int from) => s[i] is '.' or '!' or '?' && s[i + 1] == ' ' && (char.IsUpper(s[i + 2]) || char.IsDigit(s[i + 2])) && !(i - from < 3 && char.IsDigit(s[i - 1]));
    private static bool SeveralPieces(string s)
    {
        if (Gaps.Any(g => s.Contains(g, StringComparison.Ordinal))) return true;
        for (var i = 1; i < s.Length - 1; i++) if (i < s.Length - 2 ? Ends(s, i, 0) : s[i] is '.' && s[i + 1] == ' ') return true;
        return false;
    }

    /// <summary>"a {0} b" is the fixed parts "a " and " b" around the changing part "0".</summary>
    public static (string[] Literals, string[] Holes) Split(string p)
    {
        List<string> lit = [], holes = []; var from = 0;
        for (int a; (a = p.IndexOf('{', from)) >= 0;)
        {
            var b = p.IndexOf('}', a);
            if (b < 0) break;
            lit.Add(p[from..a]); holes.Add(p[(a + 1)..b]); from = b + 1;
        }
        lit.Add(p[from..]);
        return ([.. lit], [.. holes]);
    }
}
