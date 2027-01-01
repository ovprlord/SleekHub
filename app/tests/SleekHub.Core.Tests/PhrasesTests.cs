using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using SleekHub.Core.Text;

namespace SleekHub.Core.Tests;

public class PhrasesTests
{
    private static Phrases Make(string text) => new("pt", Phrases.Read(new StringReader(text)));

    [Fact]
    public void Follows_windows_unless_a_language_was_chosen()
    {
        Assert.Equal("pt", Phrases.Pick("", "pt-BR"));
        Assert.Equal("es", Phrases.Pick("", "es-MX"));
        Assert.Equal("ja", Phrases.Pick("", "ja-JP"));
        Assert.Equal("en", Phrases.Pick("", "fi-FI"));
        Assert.Equal("zh", Phrases.Pick("", "zh-CN")); Assert.Equal("en", Phrases.Pick("", "zh-TW")); Assert.Equal("en", Phrases.Pick("", "zh-Hant-HK")); Assert.Equal("zh", Phrases.Pick("zh", "zh-TW"));
        Assert.Equal("en", Phrases.Pick("en", "pt-BR"));
        Assert.Null(Phrases.Load("", "en-US"));
    }

    [Fact]
    public void Fills_changing_parts_and_leaves_the_rest_in_English()
    {
        var p = Make("# note\n\nSettings\nConfigurações\n\n{n} mods\n{n} mods!\n\n{0} was added\n{0} foi adicionado\n\nMove {0} to {1}\nMover {0} para {1}\n\nUntil {d}\nAté {d}\n\nCould not save: {t}\nNão foi salvo: {t}\n");
        Assert.Equal("Configurações", p.Show("Settings"));
        Assert.Equal("Sodium foi adicionado", p.Show("Sodium was added"));
        Assert.Equal("3 mods! foi adicionado", p.Show("3 mods was added"));
        Assert.Equal("Mover {1} para D:", p.Show("Move {1} to D:")); // a name may look like a hole
        Assert.Equal("Até 14 dez", p.Show("Until 14 dez"));
        Assert.Equal("Until Dawn", p.Show("Until Dawn")); // a game
        Assert.Equal("Não foi salvo: X foi adicionado", p.Show("Could not save: X was added"));
        Assert.Equal("Unknown text", p.Show("Unknown text"));
        Assert.Equal("Configurações  ·  3 mods!", p.Show("Settings  ·  3 mods"));
        Assert.Equal("X foi adicionado. Something else.", Make("{0} was added.\n{0} foi adicionado.\n").Show("X was added. Something else."));
    }

    [Theory, InlineData("pt"), InlineData("es")]
    public void Every_language_reads_well(string code)
    {
        var p = Phrases.Load(code, "")!;
        Assert.NotEqual("Settings", p.Show("Settings"));
        foreach (var s in (string[])["3 mods could not be found and are listed on the page.", "Looked 3 hours ago. SleekHub looks once a day while it runs.", "Opening Steam, Epic Games so your games can update.",
            "120 mods, 3 turned off, 2 updates ready", "It holds 12 games, 1 play session and 2 pins. Your library, playtime, pins, mod sets and settings are replaced. Your games and the Restore Center's history stay as they are.",
            "Remove Until Dawn from SleekHub?", "4 error lines, 1 warning", "in 2 days 4 h", "3 entries, 2 can be undone", "1.2 GB freed from 10 files. 2 files skipped because they are in use or changed."])
        {
            var to = p.Show(s);
            Assert.DoesNotMatch(@"\b(are|the|and|hours|days|files|games|from|of|your)\b", to);
        }
        // Names of games are not taken for sentences.
        foreach (var s in (string[])["God of War", "Until Dawn", "Life is Strange", "Hearts of Iron IV", "Left 4 Dead 2", "7 Days to Die", "Stardew Valley", "Red Dead Redemption 2", "Call of Duty: Modern Warfare", "Among Us", "It Takes Two", "Sea of Thieves", "Beyond: Two Souls", "Middle-earth: Shadow of War", "Just Create"])
            Assert.Equal(s, p.Show(s));
    }

    [Fact]
    public void Languages_have_the_same_texts_with_the_same_holes()
    {
        static List<KeyValuePair<string, string>> File(string code) => [.. Phrases.Read(new StreamReader(typeof(Phrases).Assembly.GetManifestResourceStream($"Languages.{code}.txt")!))];
        static string Holes(string s) => string.Join(",", Phrases.Split(s).Holes.Order());
        var codes = Phrases.All.Skip(1).Select(l => l.Code).ToList();
        var first = File(codes[0]).Select(p => p.Key).ToHashSet();
        foreach (var c in codes)
        {
            var l = File(c);
            Assert.Equal(l.Count, l.Select(p => p.Key).Distinct().Count());
            if (Phrases.All.First(x => x.Code == c).Whole) Assert.Equal([], first.SymmetricExceptWith_(l.Select(p => p.Key)));
            else { Assert.Equal([], l.Select(p => p.Key).Except(first)); Assert.True(l.Count > 600, c); }
            Assert.NotNull(System.Globalization.CultureInfo.GetCultureInfo(Phrases.All.First(x => x.Code == c).Culture));
            Assert.Equal([], l.Where(p => Holes(p.Key) != Holes(p.Value) || p.Value.Trim().Length == 0).Select(p => $"{c}: {p.Key}"));
        }
    }

    // The same in every language, or not for reading.
    private static readonly string[] Same = ["SleekHub", "Steam", "Minecraft", "Modrinth", "CurseForge", "Netflix", "Crunchyroll", "Counter-Strike", "Prism Launcher", "AniList", "TVmaze", "Windows", "Status", "Mods", "netflix.com", "Demos", "Anime", "sleek-join-…"];

    [Fact]
    public void Every_text_on_the_pages_is_translated()
    {
        var src = Path.GetFullPath(Path.Combine(Here(), "..", "..", "src", "SleekHub.App"));
        if (!Directory.Exists(src)) return; // tests that run away from the source
        var pt = Phrases.Load("pt", "")!;
        List<string> missing = [];
        pt.Missing = missing.Add;
        foreach (var f in Directory.EnumerateFiles(src, "*.xaml", SearchOption.AllDirectories).Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
            foreach (Match m in Regex.Matches(File.ReadAllText(f), """\b(?:Text|Content|ToolTip|c:Ui\.Hint|AutomationProperties\.Name|FallbackValue)="([^"{][^"]*)""" + "\""))
                pt.Show(System.Net.WebUtility.HtmlDecode(m.Groups[1].Value));
        Assert.Equal([], missing.Distinct().Where(m => m.Length > 5 && m.Contains(' ') && !Same.Contains(m)));
    }
    [Theory]
    [InlineData("It crashed after this update. The crash names none of these mods, but one of them may still be the reason.", "Nach diesem Update ist es abgestürzt. Der Absturz nennt keinen dieser Mods, aber einer davon kann trotzdem der Grund sein.")]
    [InlineData("Installed, version 4.6.6. It is the kind of program that works while you play. Close it for a try.", "Installiert, Version 4.6.6. So ein Programm arbeitet auch, während du spielst. Schließ es zum Testen.")]
    [InlineData("NVIDIA GeForce RTX 4070. Changed from version 32.0.15.6094 to 32.0.15.7247. Noticed at 09:21. SleekHub does not touch drivers.", "NVIDIA GeForce RTX 4070. Von Version 32.0.15.6094 auf 32.0.15.7247 geändert. Bemerkt um 09:21. SleekHub rührt Treiber nicht an.")]
    [InlineData("Installed, version 8.9. Noticed at 09:21", "Installiert, Version 8.9. Bemerkt um 09:21")]
    public void A_changing_part_does_not_swallow_the_next_sentence(string en, string de) => Assert.Equal(de, Phrases.Load("de", "de-DE")!.Show(en));
    private static string Here([CallerFilePath] string f = "") => Path.GetDirectoryName(f)!;
}

file static class Sets
{
    public static List<string> SymmetricExceptWith_(this HashSet<string> a, IEnumerable<string> b) { var c = a.ToHashSet(); c.SymmetricExceptWith(b); return [.. c]; }
}
