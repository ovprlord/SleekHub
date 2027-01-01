using System.Globalization;
using System.Text;

namespace SleekHub.Core.Mods;

/// <summary>One thing a person can ask for, with the words mod authors use for it.</summary>
/// <param name="Words">What to search for, the best first.</param>
/// <param name="Also">Other beginnings of words that count when they stand in a description.</param>
public sealed record WishIdea(WishKind Kind, IReadOnlyList<string> Words, IReadOnlyList<string> Also, string? Subject)
{
    public IReadOnlyList<string> All { get; } = [.. Words.Concat(Also).Distinct()];
    /// <summary>Stays the same when another of its words goes first.</summary>
    public string Name { get; } = Words[0];
}
public enum WishKind { Feeling, Topic, Complaint }

public sealed record WishQuery(string Text, ModCategory? Category);
/// <param name="Mentions">The words that stand in the mod's own name or description.</param>
/// <param name="Full">It has everything that was asked for, and not only a part.</param>
public sealed record WishHit(ModProject Project, IReadOnlyList<string> Mentions, bool Full, double Score);

/// <summary>
/// Turns a wish in plain words, such as "scarier caves", into searches, and puts what they find in order.
/// It works with a word list that comes with SleekHub. Nothing is understood beyond that, and nothing is sent anywhere but the searches.
/// </summary>
public sealed class ModWish
{
    public string Text { get; }
    public IReadOnlyList<WishIdea> Wanted { get; }
    public IReadOnlyList<WishIdea> Unwanted { get; }
    /// <summary>Words that are not in the list. They are searched for as they are.</summary>
    public IReadOnlyList<string> Unknown { get; }
    public bool Empty => Wanted.Count == 0 && Unknown.Count == 0;
    /// <summary>"No creepers" on its own: then mods that take creepers away are what is wanted.</summary>
    private readonly bool _away;

    private const int MostQueries = 7;

    private ModWish(string text, List<WishIdea> wanted, List<WishIdea> unwanted, List<string> unknown)
    {
        _away = wanted.Count == 0 && unknown.Count == 0 && unwanted.Count > 0;
        (Text, Wanted, Unwanted, Unknown) = (text, _away ? unwanted : wanted, _away ? [] : unwanted, unknown);
    }

    public static ModWish Parse(string text)
    {
        var s = Plain(text);
        var (wanted, unwanted, unknown) = (new List<WishIdea>(), new List<WishIdea>(), new List<string>());
        // Two words can mean the same idea, and it may be there with its words in another order.
        void Add(List<WishIdea> to, WishIdea i) { if (!wanted.Concat(unwanted).Any(x => x.Also == i.Also)) to.Add(i); }
        var not = 0;
        foreach (var word in Split(s))
        {
            if (word.Any(IsJoined))
            {
                // Chinese, Japanese and Korean do not put spaces where a word ends, so the longest known piece is taken each time.
                for (var at = 0; at < word.Length;)
                {
                    var best = List.Pieces.FirstOrDefault(p => string.CompareOrdinal(word, at, p.Text, 0, p.Text.Length) == 0);
                    if (best.Idea is not { } found) { at++; continue; }
                    Add(wanted, found);
                    at += best.Text.Length;
                }
                continue;
            }
            if (Negations.Contains(word)) { not = 2; continue; }
            if (Fillers.Contains(word) || word.Length < 2) continue;
            var idea = Find(word);
            if (idea is not null) Add(not > 0 && idea.Kind != WishKind.Complaint ? unwanted : wanted, First(idea, word));
            else if (not == 0 && word.Length > 2 && !unknown.Contains(word)) unknown.Add(word);
            not = Math.Max(0, not - 1);
        }
        return new ModWish(text.Trim(), [.. wanted.Take(5)], unwanted, [.. unknown.Take(4)]);
    }

    /// <summary>Who types an English word of the idea means just that one most of all.</summary>
    private static WishIdea First(WishIdea i, string word) => i.Kind == WishKind.Topic && i.All.FirstOrDefault(w => w.Length > 2 && (w == word || word == w + "s")) is { } own && own != i.Words[0] ? i with { Words = [own, .. i.Words.Where(w => w != own)] } : i;

    private static WishIdea? Find(string word)
    {
        if (List.Exact.TryGetValue(word, out var i)) return i;
        for (var n = word.Length; n > 1; n--) if (List.Starts.TryGetValue(word[..n], out i)) return i;
        return null;
    }

    /// <summary>The searches to make, the most promising first.</summary>
    public IReadOnlyList<WishQuery> Queries(ContentKind kind)
    {
        var l = new List<WishQuery>();
        void Add(string q, string? subject = null)
        {
            var c = kind == ContentKind.Mod && subject is not null ? ModCategories.For(kind).FirstOrDefault(x => x.Modrinth == subject) : null;
            // The sites find "caves" with "cave" as well.
            if (!l.Any(x => x.Text.TrimEnd('s') == q.TrimEnd('s') && x.Category == c)) l.Add(new WishQuery(q, c));
        }
        var topics = Wanted.Where(w => w.Kind == WishKind.Topic).ToList();
        var others = Wanted.Where(w => w.Kind != WishKind.Topic).ToList();
        // Against lag the best known mods are the best answer, and a search without words lists those.
        foreach (var c in others.Where(o => o.Kind == WishKind.Complaint)) if (kind == ContentKind.Mod && c.Subject is not null) Add("", c.Subject);
        if (_away)
        {
            foreach (var w in Wanted) { Add("no " + w.Words[0]); Add("disable " + w.Words[0]); Add("remove " + w.Words[0]); }
            return [.. l.Take(MostQueries)];
        }
        if (Unknown.Count > 0)
        {
            var own = string.Join(' ', Unknown);
            if (topics.Count + others.Count > 0) Add($"{own} {(topics.Count > 0 ? topics : others)[0].Words[0]}");
            Add(own);
        }
        foreach (var t in topics.Take(2))
            foreach (var f in others.Take(2)) Add($"{f.Words[0]} {t.Words[0]}");
        if (topics.Count > 1) Add($"{topics[0].Words[0]} {topics[1].Words[0]}");
        foreach (var t in topics.Take(1))
            foreach (var f in others.Take(1)) { if (f.Words.Count > 1) Add($"{f.Words[1]} {t.Words[0]}"); if (t.Words.Count > 1) Add($"{f.Words[0]} {t.Words[1]}"); }
        // One part alone finds mods that say the other part in different words.
        foreach (var t in topics.Take(3)) Add(t.Words[0], others.Select(o => o.Subject).OfType<string>().FirstOrDefault());
        foreach (var t in topics.Take(2)) Add(t.Words[0], t.Subject);
        foreach (var f in others.Take(2)) Add(f.Words[0], topics.Select(o => o.Subject).OfType<string>().FirstOrDefault() ?? f.Subject);
        foreach (var w in Wanted) foreach (var x in w.Words.Skip(1)) Add(x, w.Subject);
        return [.. l.Take(MostQueries)];
    }

    /// <summary>Puts what the searches found into one list. Something that mentions nothing of the wish is left out, however popular it is.</summary>
    public IReadOnlyList<WishHit> Rank(IEnumerable<IReadOnlyList<ModProject>> found)
    {
        var seen = new Dictionary<(ModSource, string), (ModProject Project, double Place)>();
        foreach (var l in found)
            for (var i = 0; i < l.Count; i++)
            {
                var key = (l[i].Source, l[i].Id);
                var place = Math.Max(0, 1.5 - i * 0.075);
                seen[key] = seen.TryGetValue(key, out var s) ? (s.Project, Math.Min(4, s.Place + place)) : (l[i], place);
            }
        var hits = new List<WishHit>();
        var parts = new Dictionary<ModProject, int>();
        // With a single idea most of what is found fits, and then it matters more what others chose.
        var known = _away ? 0.9 : Wanted.Count + Unknown.Count == 1 ? 2.5 : 1.2;
        foreach (var (p, place) in seen.Values)
        {
            var (title, about) = (Split(Plain(p.Title)), Split(Plain(p.Summary)));
            if (Unwanted.Any(u => Said(u.All, title) is not null || Said(u.Words, about) is not null)) continue;
            var (score, had, mentions, n, part) = (place, 0, new List<string>(), 0, 0);
            foreach (var w in Wanted.Select(w => w.All).Concat(Unknown.Select(u => (IReadOnlyList<string>)[u])))
            {
                n++;
                var (t, a) = (Said(w, title), Said(w, about));
                if ((t ?? a) is not { } word) continue;
                had++;
                part |= 1 << n;
                score += (t is null ? 0 : 5) + (a is null ? 0 : 3);
                if (!mentions.Contains(word)) mentions.Add(word);
            }
            if (had == 0) continue;
            if (_away && !title.Concat(about).Any(x => x is "no" or "without" or "anti" or "never" or "stop" or "stops" || x.StartsWith("disabl", StringComparison.Ordinal) || x.StartsWith("remov", StringComparison.Ordinal) || x.StartsWith("prevent", StringComparison.Ordinal))) continue;
            var full = had == Wanted.Count + Unknown.Count;
            score += had * 6 + Math.Log10(p.Downloads + 1) * known;
            if (title.Any(x => x is "api" or "lib" or "library")) score -= 8; // what other mods are made with, and nothing to play with
            hits.Add(new WishHit(p, mentions, full, score));
            parts[p] = part;
        }
        // The same mod is often on both sites. The first one stays.
        var all = hits.OrderByDescending(h => h.Score).DistinctBy(h => Plain(h.Project.Title)).ToList();
        // Of those with only a part, each part gets its turn. Otherwise well known cave mods would push out every horror mod.
        return [.. all.Where(h => h.Full), .. all.Where(h => !h.Full).GroupBy(h => parts[h.Project]).SelectMany(g => g.Select((h, i) => (h, i))).OrderBy(x => x.i).ThenByDescending(x => x.h.Score).Select(x => x.h)];
    }

    /// <returns>The word as it stands in the text, or null.</returns>
    private static string? Said(IReadOnlyList<string> stems, IReadOnlyList<string> words)
    {
        foreach (var s in stems)
        {
            var parts = s.Split(' ');
            for (var i = 0; i + parts.Length <= words.Count; i++)
            {
                var ok = true;
                for (var k = 0; k < parts.Length && ok; k++) ok = Same(parts[k], words[i + k]);
                if (ok) return string.Join(' ', words.Skip(i).Take(parts.Length));
            }
        }
        return null;
        // Short beginnings fit too much: "car" is in "carpet" and "end" in "endless".
        static bool Same(string stem, string word) => stem.Length >= 5 ? word.StartsWith(stem, StringComparison.Ordinal) || stem[^1] == 'y' && word.StartsWith(stem[..^1] + "i", StringComparison.Ordinal) : word == stem || word == stem + "s" || word == stem + "es";
    }

    // ---------- words ----------

    /// <summary>Lower case and without accents, so that "más fácil" and "mas facil" are the same.</summary>
    internal static string Plain(string s)
    {
        var b = new StringBuilder(s.Length);
        foreach (var c in s.ToLowerInvariant().Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) b.Append(c switch { 'ı' => 'i', 'ł' => 'l', 'ø' => 'o', 'đ' => 'd', _ => c });
        return b.Replace("ß", "ss").ToString().Normalize(NormalizationForm.FormC);
    }
    private static List<string> Split(string plain)
    {
        var l = new List<string>();
        var start = -1;
        for (var i = 0; i <= plain.Length; i++)
        {
            var letter = i < plain.Length && char.IsLetterOrDigit(plain[i]);
            if (letter && start < 0) start = i;
            else if (!letter && start >= 0)
            {
                // "don't" and "l'eau": what is short before an apostrophe says nothing by itself.
                if (!(i < plain.Length && plain[i] is '\'' or '’') || i - start > 2) l.Add(plain[start..i]);
                start = -1;
            }
        }
        return l;
    }
    private static bool IsJoined(char c) => c is >= '\u3040' and <= '\u30ff' or >= '\u3400' and <= '\u9fff' or >= '\uac00' and <= '\ud7a3';

    private sealed record WordList(Dictionary<string, WishIdea> Exact, Dictionary<string, WishIdea> Starts, List<(string Text, WishIdea Idea)> Pieces);
    private static readonly Lazy<WordList> Loaded = new(Read);
    private static WordList List => Loaded.Value;
    public static int Ideas => List.Exact.Values.Concat(List.Starts.Values).Distinct().Count();

    private static WordList Read()
    {
        var l = new WordList(new(StringComparer.Ordinal), new(StringComparer.Ordinal), []);
        using var r = new StreamReader(typeof(ModWish).Assembly.GetManifestResourceStream("wishes.txt")!, Encoding.UTF8);
        while (r.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            var p = line.Split('|');
            var idea = new WishIdea(p[0] switch { "F" => WishKind.Feeling, "L" => WishKind.Complaint, _ => WishKind.Topic }, p[1].Split(','), p[2].Split('|', ','), p[3] is "-" ? null : p[3]);
            foreach (var w in p[4].Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var word = Plain(w.TrimEnd('*'));
                if (word.Any(IsJoined)) l.Pieces.Add((word, idea));
                // The first one that claims a word keeps it.
                else if (w[^1] == '*') l.Starts.TryAdd(word, idea);
                else l.Exact.TryAdd(word, idea);
            }
        }
        l.Pieces.Sort((a, b) => b.Text.Length.CompareTo(a.Text.Length));
        return l;
    }

    private static HashSet<string> Set(string words) => [.. words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Plain)];
    private static readonly HashSet<string> Negations = Set("""
        no not without less fewer never remove disable stop anti don doesn
        sem não menos sin без меньше нет sans moins pas ohne kein keine keinen weniger nicht senza meno niente bez mniej nie değil az менше немає zonder geen minder niet tanpa jangan kurang sedikit
        """);
    private static readonly HashSet<string> Fillers = Set("""
        a an the and or but of to in on at for from with that which this these those it its is are be been am i me my mine you your we us our they them their he she
        want wants would like need needs make makes making made get gets give add adds adding something anything thing things some any all more most much many very really so too also just even than then when where while
        mod mods modded modpack minecraft game games play playing feel feels feeling look looks looking seem better best good great cool new different change changes improve improved improves overhaul can could should will do does did have has had
        bit little lot kind sort stuff way please pls into up out about through during as if by
        o os as um uma uns umas e ou de do da dos das no na nos nas em para por com que eu meu minha mais muito algo alguma algum quero queria gostaria tipo seja sejam fique fiquem ficar deixar deixe jogo melhor melhores novo nova novos novas mas
        el la los las un una unos unas y del al en con lo mi más muy quiero quisiera algún alguna que sea sean hacer haga hagan haz juego mejor mejores nuevo nueva nuevos nuevas
        и или в во на с со для что чтобы как это мне мой моя я хочу хочется нужен нужно сделать сделай сделать более больше самый очень мод моды мода майнкрафт игра игры игру лучше лучший новый новые было были быть
        le la les un une des du et ou à au aux dans sur avec pour par qui que plus très je veux voudrais mon ma mes rendre rend rendent jeu meilleur meilleurs meilleure mieux nouveau nouveaux nouvelle nouvelles est sont soit soient quelque chose ce ces
        der die das den dem ein eine einen einer und oder im mit für von zu zum zur auf ich will möchte hätte gern mehr sehr etwas mein meine spiel machen macht mach sein sind ist wird werden besser bessere besseres neue neuer neues dass
        il lo gli i uno di da del della dei delle nel nella con per che più molto voglio vorrei mio mia qualcosa rendere rende gioco migliore migliori meglio nuovo nuova nuovi nuove è sono sia siano
        w we z ze do od dla na i lub żeby aby który która które jest są być bardziej bardzo więcej chcę chciałbym chciałabym mój moja moje coś gra gry grę lepsze lepszy lepsza nowe nowy nowa
        ve veya bir bu için ile gibi daha çok en istiyorum isterim olsun olan yap yapan yapsın oyun oyunu iyi yeni şey mı mi da de
        і або й у в на з зі для що щоб як це мені мій моя хочу хотів хотіла потрібен потрібно зробити зроби більш більше дуже найбільш гра гри гру кращий краще кращі новий нові
        de het een en of in op met voor van naar die dat ik wil zou graag meer heel erg iets mijn spel maken maakt zijn is worden beter betere nieuwe nieuw
        yang dan atau di ke dari untuk dengan saya aku ingin mau lebih sangat sesuatu buat membuat jadi permainan baik baru itu ini agar supaya
        """);
}
