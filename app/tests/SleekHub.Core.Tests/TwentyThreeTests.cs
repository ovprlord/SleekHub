using SleekHub.Core.Minecraft;
using SleekHub.Core.Mods;
using Xunit;

namespace SleekHub.Core.Tests;

public sealed class TwentyThreeTests : IDisposable
{
    private readonly Sandbox _box = new();
    public void Dispose() => _box.Dispose();

    // ---------- worlds ----------
    private string World(string name, string version, DateTime saved)
    {
        var f = _box.Bytes(new NbtWriter().Compound("Data").String("LevelName", name + "!").Long("LastPlayed", new DateTimeOffset(saved).ToUnixTimeMilliseconds()).Compound("Version").String("Name", version).End().End().DoneGzip(), "mc", "saves", name, "level.dat");
        _box.File("land", "mc", "saves", name, "region", "r.0.0.mca");
        File.SetLastWriteTimeUtc(f, saved);
        return f;
    }
    private WorldBackups Backups => new(Path.Combine(_box.Root, "backups"), new NullLog());
    private string Mc => Path.Combine(_box.Root, "mc");

    [Fact]
    public void Worlds_are_due_until_they_have_a_backup_from_after_they_were_played()
    {
        var now = DateTime.UtcNow;
        World("Old", "1.20.1", now.AddDays(-9));
        var f = World("New", "1.21.1", now.AddHours(-1));
        var b = Backups;
        Assert.Equal(["New", "Old"], b.Due(Mc).Select(w => w.Folder));
        Assert.Equal(("New!", "1.21.1"), (b.Due(Mc)[0].Name, b.Due(Mc)[0].Version));
        Assert.Equal(["Old"], b.Due(Mc, "1.21.1").Select(w => w.Folder)); // only what the version would convert
        Assert.Equal(new FileInfo(f).Length + 4, b.Due(Mc)[0].SizeBytes);
        foreach (var w in b.Due(Mc)) b.Create(Mc, w.Folder, true, before: true);
        Assert.Empty(b.Due(Mc));
        File.SetLastWriteTimeUtc(f, now.AddMinutes(5));
        Assert.Equal(["New"], b.Due(Mc).Select(w => w.Folder));
        Assert.Empty(b.Due(Path.Combine(_box.Root, "nowhere")));
    }

    [Fact]
    public void Backups_from_before_a_change_are_kept_apart_from_those_after_playing()
    {
        World("W", "1.21.1", DateTime.UtcNow.AddDays(-1));
        var b = Backups;
        var mine = b.Create(Mc, "W", false);
        for (var i = 0; i < WorldBackups.KeepBefore + 1; i++) b.Create(Mc, "W", true, before: true);
        for (var i = 0; i < WorldBackups.KeepAutomatic + 2; i++) b.Create(Mc, "W", true);
        var l = b.List(Mc, "W");
        Assert.Equal((WorldBackups.KeepBefore, WorldBackups.KeepAutomatic, 1), (l.Count(x => x.BeforeChange), l.Count(x => x is { Automatic: true, BeforeChange: false }), l.Count(x => !x.Automatic)));
        Assert.Contains(l, x => x.Path == mine.Path);
    }

    [Fact]
    public void A_world_is_only_copied_beside_a_running_game_while_it_is_closed()
    {
        var f = World("W", "1.20.1", DateTime.UtcNow.AddDays(-1));
        var (b, start) = (Backups, DateTime.UtcNow.AddMinutes(-1));
        var due = b.Due(Mc, "1.21.1")[0];
        Assert.NotNull(b.CreateUnopened(due, start, default));
        var kept = b.List(Mc, "W").Count;
        File.SetLastWriteTimeUtc(_box.File("", "mc", "saves", "W", "session.lock"), DateTime.UtcNow.AddSeconds(9)); // Minecraft opened it
        Assert.Null(b.CreateUnopened(due, start, default));
        Assert.Equal(kept, b.List(Mc, "W").Count);
        Assert.Single(b.Due(Mc));
        Assert.True(File.Exists(f));
    }

    // ---------- wishes ----------
    private static ModProject P(string id, string title, string about, long downloads = 100_000) => new(ModSource.Modrinth, id, id, title, about, null, null, downloads, null, "https://modrinth.com/mod/" + id);
    private static string Ideas(string wish) => string.Join("+", ModWish.Parse(wish).Wanted.Select(w => w.Name).Order());

    [Theory]
    [InlineData("scarier caves", "cave+horror")]
    [InlineData("Make my caves scarier!", "cave+horror")]
    [InlineData("I want cozier villages with more furniture", "cozy+furniture+villagers")]
    [InlineData("less lag", "optimization")]
    [InlineData("cavernas mais assustadoras", "cave+horror")]
    [InlineData("cuevas más terroríficas", "cave+horror")]
    [InlineData("более страшные пещеры", "cave+horror")]
    [InlineData("des grottes plus effrayantes", "cave+horror")]
    [InlineData("gruseligere Höhlen", "cave+horror")]
    [InlineData("caverne più spaventose", "cave+horror")]
    [InlineData("straszniejsze jaskinie", "cave+horror")]
    [InlineData("daha korkunç mağaralar", "cave+horror")]
    [InlineData("страшніші печери", "cave+horror")]
    [InlineData("enger grotten", "cave+horror")]
    [InlineData("gua yang lebih seram", "cave+horror")]
    [InlineData("更恐怖的洞穴", "cave+horror")]
    [InlineData("もっと怖い洞窟", "cave+horror")]
    [InlineData("더 무서운 동굴", "cave+horror")]
    [InlineData("menos lag", "optimization")]
    [InlineData("bessere Bäume und Blumen", "flowers+forest")]
    [InlineData("realistic physics", "realistic")]
    public void A_wish_is_understood_in_every_language(string wish, string ideas) => Assert.Equal(ideas, Ideas(wish));

    /// <summary>The buttons under the box say these, in the language of the app.</summary>
    [Theory]
    [InlineData("scarier caves", "cave+horror")]
    [InlineData("cavernas mais assustadoras", "cave+horror")]
    [InlineData("cuevas más terroríficas", "cave+horror")]
    [InlineData("более страшные пещеры", "cave+horror")]
    [InlineData("des grottes plus effrayantes", "cave+horror")]
    [InlineData("gruseligere Höhlen", "cave+horror")]
    [InlineData("caverne più spaventose", "cave+horror")]
    [InlineData("straszniejsze jaskinie", "cave+horror")]
    [InlineData("daha korkunç mağaralar", "cave+horror")]
    [InlineData("страшніші печери", "cave+horror")]
    [InlineData("engere grotten", "cave+horror")]
    [InlineData("gua yang lebih seram", "cave+horror")]
    [InlineData("更恐怖的洞穴", "cave+horror")]
    [InlineData("もっと怖い洞窟", "cave+horror")]
    [InlineData("더 무서운 동굴", "cave+horror")]
    [InlineData("cozier villages", "cozy+villagers")]
    [InlineData("vilas mais aconchegantes", "cozy+villagers")]
    [InlineData("aldeas más acogedoras", "cozy+villagers")]
    [InlineData("более уютные деревни", "cozy+villagers")]
    [InlineData("des villages plus chaleureux", "cozy+villagers")]
    [InlineData("gemütlichere Dörfer", "cozy+villagers")]
    [InlineData("villaggi più accoglienti", "cozy+villagers")]
    [InlineData("przytulniejsze wioski", "cozy+villagers")]
    [InlineData("daha sevimli köyler", "cozy+villagers")]
    [InlineData("затишніші селища", "cozy+villagers")]
    [InlineData("gezelligere dorpen", "cozy+villagers")]
    [InlineData("desa yang lebih nyaman", "cozy+villagers")]
    [InlineData("更温馨的村庄", "cozy+villagers")]
    [InlineData("もっと居心地のいい村", "cozy+villagers")]
    [InlineData("더 아늑한 마을", "cozy+villagers")]
    [InlineData("realistic weather", "realistic+weather")]
    [InlineData("clima realista", "realistic+weather")]
    [InlineData("реалистичная погода", "realistic+weather")]
    [InlineData("une météo réaliste", "realistic+weather")]
    [InlineData("realistisches Wetter", "realistic+weather")]
    [InlineData("meteo realistico", "realistic+weather")]
    [InlineData("realistyczna pogoda", "realistic+weather")]
    [InlineData("gerçekçi hava", "realistic+weather")]
    [InlineData("реалістична погода", "realistic+weather")]
    [InlineData("realistisch weer", "realistic+weather")]
    [InlineData("cuaca realistis", "realistic+weather")]
    [InlineData("真实的天气", "realistic+weather")]
    [InlineData("リアルな天気", "realistic+weather")]
    [InlineData("현실적인 날씨", "realistic+weather")]
    [InlineData("harder monsters", "difficulty+mobs")]
    [InlineData("monstros mais difíceis", "difficulty+mobs")]
    [InlineData("monstruos más difíciles", "difficulty+mobs")]
    [InlineData("более сложные монстры", "difficulty+mobs")]
    [InlineData("des monstres plus difficiles", "difficulty+mobs")]
    [InlineData("schwierigere Monster", "difficulty+mobs")]
    [InlineData("mostri più difficili", "difficulty+mobs")]
    [InlineData("trudniejsze potwory", "difficulty+mobs")]
    [InlineData("daha zorlu canavarlar", "difficulty+mobs")]
    [InlineData("складніші монстри", "difficulty+mobs")]
    [InlineData("moeilijkere monsters", "difficulty+mobs")]
    [InlineData("monster yang lebih sulit", "difficulty+mobs")]
    [InlineData("更难的怪物", "difficulty+mobs")]
    [InlineData("もっと難しいモンスター", "difficulty+mobs")]
    [InlineData("더 어려운 몬스터", "difficulty+mobs")]
    [InlineData("beautiful forests", "beautiful+forest")]
    [InlineData("florestas bonitas", "beautiful+forest")]
    [InlineData("bosques hermosos", "beautiful+forest")]
    [InlineData("красивый лес", "beautiful+forest")]
    [InlineData("de belles forêts", "beautiful+forest")]
    [InlineData("schöne Wälder", "beautiful+forest")]
    [InlineData("belle foreste", "beautiful+forest")]
    [InlineData("piękne lasy", "beautiful+forest")]
    [InlineData("güzel ormanlar", "beautiful+forest")]
    [InlineData("гарний ліс", "beautiful+forest")]
    [InlineData("mooie bossen", "beautiful+forest")]
    [InlineData("hutan yang indah", "beautiful+forest")]
    [InlineData("漂亮的森林", "beautiful+forest")]
    [InlineData("きれいな森", "beautiful+forest")]
    [InlineData("아름다운 숲", "beautiful+forest")]
    [InlineData("less lag", "optimization")]
    [InlineData("menos lag", "optimization")]
    [InlineData("меньше лагов", "optimization")]
    [InlineData("moins de lag", "optimization")]
    [InlineData("weniger Lag", "optimization")]
    [InlineData("meno lag", "optimization")]
    [InlineData("mniej lagów", "optimization")]
    [InlineData("daha az lag", "optimization")]
    [InlineData("менше лагів", "optimization")]
    [InlineData("minder lag", "optimization")]
    [InlineData("lebih sedikit lag", "optimization")]
    [InlineData("减少卡顿", "optimization")]
    [InlineData("ラグを減らす", "optimization")]
    [InlineData("렉 줄이기", "optimization")]
    public void Every_example_is_understood(string wish, string ideas) { Assert.Equal(ideas, Ideas(wish)); Assert.Empty(ModWish.Parse(wish).Unknown); }

    [Fact]
    public void A_wish_becomes_a_few_searches()
    {
        var q = ModWish.Parse("scarier caves").Queries(ContentKind.Mod);
        Assert.InRange(q.Count, 4, 7);
        Assert.Equal("horror cave", q[0].Text);
        Assert.Contains(q, x => x.Text == "cave" && x.Category?.Modrinth == "worldgen");
        Assert.All(ModWish.Parse("scarier caves").Queries(ContentKind.Shader), x => Assert.Null(x.Category));
        Assert.Equal(["bigger cave", "bigger"], ModWish.Parse("bigger caves").Queries(ContentKind.Mod).Take(2).Select(x => x.Text));
        var (own, none) = (ModWish.Parse("backrooms"), ModWish.Parse("I want a mod"));
        Assert.Equal((false, true, "backrooms"), (own.Empty, none.Empty, own.Queries(ContentKind.Mod)[0].Text));
        Assert.Empty(none.Queries(ContentKind.Mod));
    }

    [Fact]
    public void What_fits_the_whole_wish_comes_first_and_what_was_ruled_out_is_gone()
    {
        var w = ModWish.Parse("scarier caves without zombies");
        var l = w.Rank([
            [P("big", "Terrain World", "Huge mountains", 90_000_000), P("cave", "Better Caves", "New caves everywhere", 50_000_000), P("dweller", "Cave Dweller", "A terrifying monster stalks you", 2_000), P("z", "Zombie Caves", "Scary undead")],
            [P("dweller", "Cave Dweller", "A terrifying monster stalks you", 2_000), P("lib", "Cave Horror API", "Scary library for cave mods", 9_000_000)]]);
        Assert.Equal(["lib", "dweller", "cave"], l.Select(h => h.Project.Id).OrderBy(i => i == "lib" ? 0 : 1).ThenBy(i => l.Select(h => h.Project.Id).ToList().IndexOf(i)));
        var d = l.First(h => h.Project.Id == "dweller");
        Assert.True(d.Full);
        Assert.Equal(["cave", "dweller"], d.Mentions.Order());
        Assert.False(l.Last().Full);
        Assert.Equal("cave", l.Last().Project.Id);
    }

    [Fact]
    public void Parts_of_a_wish_take_turns_and_the_typed_word_is_searched_first()
    {
        var l = ModWish.Parse("scarier caves").Rank([[P("a", "Better Caves", "New caves", 9_000_000), P("b", "More Caves", "Even more caves", 8_000_000), P("c", "Horror Nights", "Scary", 900)]]);
        Assert.Equal(["a", "c", "b"], l.Select(h => h.Project.Id));
        Assert.Equal("beautiful water", ModWish.Parse("prettier water without sharks").Queries(ContentKind.Mod)[0].Text);
        Assert.Equal("rivers", ModWish.Parse("rivers").Queries(ContentKind.Mod)[0].Text);
        var lag = ModWish.Parse("less lag");
        Assert.Equal(("", "optimization"), (lag.Queries(ContentKind.Mod)[0].Text, lag.Queries(ContentKind.Mod)[0].Category!.Modrinth));
        Assert.Equal(["s", "f"], lag.Rank([[P("f", "FPS Boost", "More performance", 265_000), P("s", "Sodium", "The fastest rendering optimization mod", 90_000_000)]]).Select(h => h.Project.Id));
    }

    [Theory]
    [InlineData("1.20.1", "1.21.1", true)]
    [InlineData("1.21.1", "1.21.1", false)]
    [InlineData(null, "1.21.1", true)]
    [InlineData(null, "1.8.9", false)]
    [InlineData(null, "26.1", true)]
    public void Only_another_version_converts_a_world(string? saved, string opens, bool converts) => Assert.Equal(converts, WorldBackups.Converts(saved, opens));

    [Fact]
    public void Wanting_something_gone_looks_for_mods_that_take_it_away()
    {
        var w = ModWish.Parse("no creepers");
        Assert.Equal("no creeper", w.Queries(ContentKind.Mod)[0].Text);
        Assert.Equal(["a"], w.Rank([[P("a", "No Creeper Grief", "Stops explosions"), P("b", "More Creepers", "Many new creepers")]]).Select(h => h.Project.Id));
    }
}
