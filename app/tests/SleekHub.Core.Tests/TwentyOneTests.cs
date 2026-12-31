using System.Text;
using SleekHub.Core.Data;
using SleekHub.Core.Games;
using SleekHub.Core.Minecraft;
using SleekHub.Core.Mods;

namespace SleekHub.Core.Tests;

public sealed class TwentyOneTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("sleekhub-21").FullName;
    public void Dispose() { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(_dir, true); }
    private static readonly DateTime T0 = new(2026, 12, 30, 20, 0, 0, DateTimeKind.Utc);
    private string Put(string rel, string text = "x") { var p = Path.Combine(_dir, rel); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, text); return p; }
    private static Game G(long id, string title, GamePlatform p = GamePlatform.Steam) => new() { Id = id, DetectedTitle = title, Platform = p, PlatformId = id.ToString() };

    // ---------- looks ----------

    private static Dictionary<string, Rgb> Theme(string name)
    {
        var x = System.Xml.Linq.XDocument.Load(Path.Combine(Root(), "src", "SleekHub.App", "Themes", name + ".xaml"));
        System.Xml.Linq.XNamespace k = "http://schemas.microsoft.com/winfx/2006/xaml";
        return x.Descendants().Where(e => e.Name.LocalName == "SolidColorBrush" && ((string?)e.Attribute("Color"))?.Length == 7).ToDictionary(e => (string)e.Attribute(k + "Key")!, e => Rgb.Parse((string)e.Attribute("Color")!)!.Value);
    }
    private static string Root() { var d = AppContext.BaseDirectory; while (!Directory.Exists(Path.Combine(d, "src", "SleekHub.App"))) d = Path.GetDirectoryName(d)!; return d; }

    [Theory, InlineData(true), InlineData(false)]
    public void Any_two_colours_stay_readable(bool dark)
    {
        var basis = Theme(dark ? "Dark" : "Light");
        var some = new List<string> { "#000000", "#FFFFFF", "#808080", "#FF0000", "#00FF00", "#0000FF", "#FFFF00", "#00FFFF", "#FF00FF", "#3DDC84", "#101030", "#F5C2E7" };
        foreach (var accent in some.Prepend(""))
        foreach (var tint in some.Prepend(""))
        foreach (var strength in new[] { 30, 100 })
        {
            var made = LookColors.Make(new Look { Accent = accent, Tint = tint, TintStrength = strength }, dark, basis);
            Rgb C(string k) => made.TryGetValue(k, out var c) ? c : basis[k];
            var what = $"{accent} on {tint} at {strength}";
            foreach (var s in new[] { "Bg", "Surface" })
            {
                Assert.True(C("Text").Contrast(C(s)) >= 7, what + " Text " + C("Text").Contrast(C(s)));
                Assert.True(C("Text2").Contrast(C(s)) >= 4.5, what + " Text2 " + C("Text2").Contrast(C(s)));
                Assert.True(C("Accent").Contrast(C(s)) >= 3, what + " Accent " + C("Accent").Contrast(C(s)));
            }
            Assert.True(C("OnAccent").Contrast(C("AccentStrong")) >= 4.4, what + " OnAccent " + C("OnAccent").Contrast(C("AccentStrong")));
        }
    }

    [Fact]
    public void The_plain_look_changes_nothing() => Assert.Empty(LookColors.Make(new Look(), true, Theme("Dark")));

    [Fact]
    public void A_theme_travels_as_one_file_and_strange_files_are_refused()
    {
        var pic = Put("a.png", "not really a picture");
        var to = Path.Combine(_dir, "mine" + LookFile.Extension);
        LookFile.Save(to, new Look { Accent = "#FF8800", Picture = "File", File = "a.png", Blur = 5 }, pic);
        var l = LookFile.Open(to, Path.Combine(_dir, "look"));
        Assert.Equal(("#FF8800", "File", 5), (l.Accent, l.Picture, l.Blur));
        Assert.Equal("not really a picture", File.ReadAllText(Path.Combine(_dir, "look", l.File!)));

        using (var z = System.IO.Compression.ZipFile.Open(Path.Combine(_dir, "bad.zip"), System.IO.Compression.ZipArchiveMode.Create))
            using (var w = new StreamWriter(z.CreateEntry("theme.json").Open())) w.Write("""{"Accent":"red; drop","Blur":9000,"Picture":"File","File":"..\\..\\x","Font":"Papyrus"}""");
        l = LookFile.Open(Path.Combine(_dir, "bad.zip"), _dir);
        Assert.Equal(("", 40, "None", null), (l.Accent, l.Blur, l.Picture, l.File));
        Assert.ThrowsAny<InvalidDataException>(() => LookFile.Open(pic, _dir));
    }

    // ---------- crashes ----------

    [Fact]
    public void Windows_crash_notes_find_their_game_and_a_reason()
    {
        var g = G(1, "Rally"); g.InstallDir = Path.Combine(_dir, "Rally"); g.ExePath = Path.Combine(_dir, "Rally", "rally.exe");
        string[] V(string module, string code) => ["rally.exe", "1.0", "65f", module, "31.0", "66a", code, "0001", "1a2b", "01db", Path.Combine(_dir, "Rally", "bin", "rally.exe"), @"C:\Windows\x.dll"];
        var gpu = CrashNotes.FromError(T0, V("nvwgf2umx.dll", "c0000005"))!;
        var again = CrashNotes.FromError(T0.AddSeconds(-3), V("nvwgf2umx.dll", "c0000005"))!;
        var stray = CrashNotes.FromError(T0, ["notepad.exe", "1", "1", "notepad.exe", "1", "1", "c0000005", "", "", "", @"C:\Windows\notepad.exe"])!;
        var l = CrashNotes.Make([gpu, again, stray, CrashNotes.FromError(T0.AddDays(-1), V("rally.exe", "0xC0000135"))!, CrashNotes.FromHang(T0.AddDays(-2), ["rally.exe", "1", "2", "3", "4", Path.Combine(_dir, "Rally", "rally.exe")])!], [g]);
        Assert.Equal(["Something went wrong with the graphics", "A part the game needs is missing", "It froze and was closed"], l.Select(n => n.Reason.Title));
        Assert.All(l, n => Assert.NotEmpty(n.Reason.Try));
        Assert.Contains("Another program", CrashNotes.Explain(CrashNotes.FromError(T0, V("DiscordHook64.dll", "c0000005"))!).Title);
        Assert.Null(CrashNotes.FromError(T0, ["x"]));
    }

    // ---------- background picture ----------

    [Fact]
    public void Any_picture_is_covered_until_text_on_it_can_be_read()
    {
        const int w = 200, h = 120;
        var dark = new Dictionary<string, Rgb> { ["Bg"] = Rgb.Parse("#0C0E0F")!.Value, ["Surface"] = Rgb.Parse("#141718")!.Value, ["Text2"] = Rgb.Parse("#A7B0AC")!.Value, ["Text3"] = Rgb.Parse("#808A86")!.Value };
        var light = new Dictionary<string, Rgb> { ["Bg"] = Rgb.Parse("#F4F6F5")!.Value, ["Surface"] = Rgb.Parse("#FFFFFF")!.Value, ["Text2"] = Rgb.Parse("#4A5650")!.Value, ["Text3"] = Rgb.Parse("#64706A")!.Value };
        foreach (var c in new[] { dark, light })
            foreach (var glass in new[] { 0, 35, 70 })
            {
                var px = new byte[w * h * 4];
                for (var i = 0; i < w * h; i++) { var v = (byte)(i % w < w / 2 ? 255 : 0); (px[i * 4], px[i * 4 + 1], px[i * 4 + 2]) = (v, v, v); }
                var look = new Look { Cover = 0, Glass = glass };
                var cover = LookPicture.CoverFor(look, LookPicture.Ends(px, w, h), k => c[k]);
                Assert.InRange(cover, 1, 97);
                LookPicture.Shade(px, c["Bg"], cover);
                var (bright, black) = LookPicture.Ends(px, w, h);
                Assert.All(new[] { bright, black }, s => Assert.True(c["Text2"].Contrast(s) >= 4.4 && c["Text2"].Contrast(s.Mix(c["Surface"], 1 - glass / 100.0)) >= 4.4));
            }
        // A picture that is dark already is left as the user wants it.
        Assert.Equal(20, LookPicture.CoverFor(new Look { Cover = 20 }, (new Rgb(20, 20, 24), new Rgb(0, 0, 0)), k => dark[k]));
    }

    [Fact]
    public void Blur_keeps_the_brightness_and_the_strongest_colour_is_found()
    {
        const int w = 64, h = 40;
        var px = new byte[w * h * 4];
        for (var i = 0; i < w * h; i++) (px[i * 4], px[i * 4 + 1], px[i * 4 + 2]) = i % w < 20 ? ((byte)30, (byte)60, (byte)220) : ((byte)90, (byte)90, (byte)90);
        var a = LookPicture.Accent(px)!.Value;
        Assert.True(a.R > 200 && a.B < 60);
        double Sum() => Enumerable.Range(0, w * h).Average(i => px[i * 4 + 2]);
        var before = Sum();
        LookPicture.Blur(px, w, h, 500); // more than the picture is wide must not go wrong
        LookPicture.Blur(px, w, h, 6);
        Assert.InRange(Sum(), before - 45, before + 45);
        Assert.Null(LookPicture.Accent(new byte[4000]));
        Assert.All(new[] { 0.0, 47, 120, 200, 300 }, x => Assert.InRange(Rgb.FromHue(x).Hue, x - 2, x + 2));
    }

    // ---------- achievements ----------

    private static byte[] Bin(params object[] kv)
    {
        var ms = new MemoryStream();
        void Z(string s) { ms.Write(Encoding.UTF8.GetBytes(s)); ms.WriteByte(0); }
        for (var i = 0; i < kv.Length; i += 2)
            switch (kv[i + 1])
            {
                case string s: ms.WriteByte(1); Z((string)kv[i]); Z(s); break;
                case int n: ms.WriteByte(2); Z((string)kv[i]); ms.Write(BitConverter.GetBytes(n)); break;
                case byte[] b: ms.WriteByte(0); Z((string)kv[i]); ms.Write(b); break;
            }
        ms.WriteByte(8);
        return ms.ToArray();
    }

    [Fact]
    public void Achievements_come_from_the_files_steam_keeps()
    {
        byte[] A(int bit, string id, string name, string hidden = "0") => Bin("name", id, "bit", bit, "display", Bin("name", Bin("english", name, "german", name + " de"), "desc", Bin("english", "Do it"), "hidden", hidden));
        var schema = Bin("730", Bin("gamename", "X", "stats", Bin("1", Bin("type", "4", "id", "1", "bits", Bin("0", A(0, "ACH_A", "First"), "1", A(1, "ACH_B", "Second"), "31", A(31, "ACH_C", "Third", "1"))), "2", Bin("type", "1", "name", "kills"))));
        var mine = Bin("cache", Bin("crc", 5, "1", Bin("data", unchecked((int)0x80000001), "AchievementTimes", Bin("0", 1_700_000_000)), "2", Bin("data", 900)));
        var steam = Path.Combine(_dir, "steam");
        Directory.CreateDirectory(Path.Combine(steam, "appcache", "stats"));
        File.WriteAllBytes(Path.Combine(steam, "appcache", "stats", "UserGameStatsSchema_730.bin"), schema);
        File.WriteAllBytes(Path.Combine(steam, "appcache", "stats", "UserGameStats_55_730.bin"), mine);
        Put("steam/userdata/55/config/localconfig.vdf");
        Put("steam/userdata/0/config/localconfig.vdf");
        Put("steam/userdata/55/config/librarycache/730.json", """[["achievements",{"version":2,"data":{"vecUnachieved":[{"strID":"ACH_B","strName":"Second","flAchieved":12.5}]}}],["other",3]]""");
        Assert.Equal(["55"], Achievements.Accounts(steam));
        var l = Achievements.Read(steam, "55", "730", "german")!;
        Assert.Equal((2, 3), (l.Done, l.All.Count));
        Assert.Equal(new Achievement("ACH_A", "First de", "Do it", false, DateTimeOffset.FromUnixTimeSeconds(1_700_000_000).UtcDateTime, true, null), l.All[0]);
        Assert.Equal(12.5, Achievements.Left(l).Single().Rarity);
        Assert.True(l.All[2] is { Hidden: true, Unlocked: true, UnlockedUtc: null });
        Assert.Null(Achievements.Read(steam, "55", "440"));
        // Cut anywhere, the file is either refused or read in part, and never worse than that.
        for (var i = 0; i < schema.Length; i++) try { BinaryVdf.Parse(schema.AsSpan(0, i)); } catch (InvalidDataException) { }
    }

    // ---------- playing ----------

    [Fact]
    public void Tonight_fits_the_time_and_leaves_out_what_is_finished()
    {
        var games = new[] { G(1, "Long"), G(2, "Short"), G(3, "Done"), G(4, "Gone") };
        games[3].Installed = false;
        foreach (var g in games) { g.TrackedPlaytime = TimeSpan.FromHours(10); g.TrackedLastPlayedUtc = T0.AddDays(-20); }
        var s = Enumerable.Range(1, 5).SelectMany(d => new PlaySession[] { new(1, T0.AddDays(-d - 20), TimeSpan.FromHours(4)), new(2, T0.AddDays(-d - 20), TimeSpan.FromMinutes(25)) }).ToList();
        var st = new Dictionary<long, StatusEntry> { [3] = new(3, PlayStatus.Finished, T0) };
        var p = Tonight.Pick(games, s, st, 30, T0, new HashSet<long>(), _ => 0);
        Assert.Equal([2L, 1L], p.Select(x => x.Game.Id));
        Assert.Contains("25 min", p[0].Why);
        Assert.Equal([1L], Tonight.Pick(games, s, st, 30, T0, new HashSet<long> { 2 }, _ => 0).Select(x => x.Game.Id));
        st[1] = new(1, PlayStatus.Playing, T0);
        Assert.Equal(1, Tonight.Pick(games, s, st, 300, T0, new HashSet<long>(), _ => 0)[0].Game.Id);
    }

    [Fact]
    public void A_month_is_summed_up_and_compared()
    {
        PlaySession S(long g, int month, int day, double h) => new(g, new DateTime(2026, month, day, 18, 0, 0, DateTimeKind.Utc), TimeSpan.FromHours(h));
        var r = MonthReview.For([S(1, 11, 3, 2), S(1, 12, 1, 3), S(2, 12, 1, 1), S(1, 12, 9, 5)], [new(1, PlayStatus.Finished, new DateTime(2026, 12, 9, 0, 0, 0, DateTimeKind.Utc)), new(2, PlayStatus.Playing, T0)], new DateOnly(2026, 12, 20), TimeZoneInfo.Utc);
        Assert.Equal((9.0, 2.0, 3, 2, 1), (r.Total.TotalHours, r.Before.TotalHours, r.Sessions, r.DaysPlayed, r.Finished));
        Assert.Equal([2L], r.New);
        Assert.Equal([1L, 2L], r.Games.Select(g => g.GameId));
        Assert.Equal((31, 4.0), (r.Days.Count, r.Days[0].Played.TotalHours));
        Assert.Contains("more than in", r.Compared());
        Assert.Null(MonthReview.For([], [], new DateOnly(2026, 1, 1), TimeZoneInfo.Utc).Compared());
    }

    [Fact]
    public void Clips_go_to_their_games_and_back()
    {
        var a = Put("v/Captures/Rally Unlimited 2026-03-01 20-15-33.mp4"); var b = Put("v/Rally Unlimited/x.mp4"); var c = Put("v/holiday.mp4"); var d = Put("v/NVIDIA/Star Farm/Star Farm 2026.03.01 - 20.15.33.02.DVR.mp4");
        var clash = Put("v/Rally Unlimited/Rally Unlimited 2026-03-01 20-15-33.mp4", "another");
        var clips = new[] { a, b, c, d }.Select(p => new Clip(p, 1, T0)).ToList();
        var t = Clips.Titles([G(1, "Rally: Unlimited"), G(2, "Star Farm")]);
        Assert.Equal(["Rally: Unlimited", "Rally: Unlimited", null, "Star Farm"], clips.Select(x => Clips.GameOf(x, t)));
        var plan = Clips.Sort(clips, t, Path.Combine(_dir, "v"));
        var one = Assert.Single(plan);
        Assert.Equal(a, one.From);
        var done = Clips.Move(plan, (_, e) => throw e);
        Assert.False(File.Exists(a));
        Assert.Equal("another", File.ReadAllText(clash));
        Clips.Move(done.Select(m => (m.To, m.From)), (_, e) => throw e);
        Assert.True(File.Exists(a));
    }

    [Fact]
    public void One_shortcut_plays_one_sound()
    {
        var s = new Sounds(new Database(Path.Combine(_dir, "s.db")));
        Assert.Equal(2, s.Add([Put("horn.mp3"), Put("duck.wav"), Put("notes.txt"), Put("horn.mp3")]));
        var l = s.All();
        s.Save(l[0] with { Keys = "Ctrl+Alt+1" });
        s.Save(l[1] with { Keys = "Ctrl+Alt+1", Volume = 20, Name = " " });
        Assert.Equal([(null, "horn", 80), ("Ctrl+Alt+1", "duck", 20)], s.All().Select(x => (x.Keys, x.Name, x.Volume)));
        s.Remove(l[0].Id);
        Assert.Single(s.All());
    }

    // ---------- moving ----------

    [Fact]
    public void A_game_moves_whole_or_not_at_all()
    {
        var g = G(1, "Own", GamePlatform.Manual); g.ExePath = Put("old/Own/bin/own.exe", new string('q', 3_000_000)); Put("old/Own/data/a/b.pak"); Directory.CreateDirectory(Path.Combine(_dir, "old/Own/empty"));
        var from = FolderMove.Folder(g)!;
        Assert.Equal(Path.Combine(_dir, "old", "Own"), from.Replace('/', Path.DirectorySeparatorChar));
        Assert.Null(FolderMove.Problem(g, [g], [_dir]));
        Assert.NotNull(FolderMove.Problem(g, [g], [from]));
        var o = G(2, "Other", GamePlatform.Manual); o.ExePath = Path.Combine(from, "other.exe");
        Assert.NotNull(FolderMove.Problem(g, [g, o], []));
        var to = Path.Combine(_dir, "new", "Own");
        FolderMove.Copy(from, to);
        Assert.Equal(3_000_000, new FileInfo(Path.Combine(to, "bin", "own.exe")).Length);
        Assert.True(Directory.Exists(Path.Combine(to, "empty")) && File.Exists(Path.Combine(from, "data", "a", "b.pak")));
        Assert.Throws<IOException>(() => FolderMove.Copy(from, to));
        using var stop = new CancellationTokenSource(); stop.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => FolderMove.Copy(from, to + "2", null, stop.Token));
        Assert.False(Directory.Exists(to + "2"));
    }

    // ---------- trying updates on a copy ----------

    [Fact]
    public void Updates_are_tried_on_a_copy_without_worlds()
    {
        Put("i/Pack/instance.cfg", "[General]\nname=My Pack\niconKey=x\n"); Put("i/Pack/mmc-pack.json", "{}");
        Put("i/Pack/minecraft/mods/a.jar"); Put("i/Pack/minecraft/config/a.toml"); Put("i/Pack/minecraft/saves/World/level.dat"); Put("i/Pack/minecraft/config/saves/keep.txt");
        var prism = new PrismInstall(PrismFlavor.Prism, "p.exe", _dir, Path.Combine(_dir, "i"), _dir);
        var pack = new PrismInstance { Id = "Pack", Name = "My Pack", Dir = Path.Combine(_dir, "i", "Pack") };
        var (id, dir) = PackTrial.Copy(prism, pack);
        Assert.Equal("Pack (update test)", id);
        Assert.True(File.Exists(Path.Combine(dir, "mods", "a.jar")) && File.Exists(Path.Combine(dir, "config", "saves", "keep.txt")) && !Directory.Exists(Path.Combine(dir, "saves")));
        var root = Path.Combine(prism.InstancesDir, id);
        Assert.Contains("name=My Pack (update test)\n", File.ReadAllText(Path.Combine(root, "instance.cfg")));
        Assert.True(File.Exists(Path.Combine(_dir, "i/Pack/minecraft/saves/World/level.dat")));

        var since = DateTime.UtcNow.AddSeconds(-5);
        Assert.Equal(TrialState.Waiting, PackTrial.Look(dir, since));
        var log = Path.Combine(dir, "logs", "latest.log"); Directory.CreateDirectory(Path.GetDirectoryName(log)!);
        File.WriteAllText(log, "[12:00:00] [main/INFO]: Loading Minecraft 1.21.1 with Fabric Loader\n"); Assert.Equal(TrialState.Loading, PackTrial.Look(dir, since));
        File.AppendAllText(log, "[12:00:20] [Render thread/INFO]: Sound engine started\n"); Assert.Equal(TrialState.Started, PackTrial.Look(dir, since));
        File.AppendAllText(log, "---- Minecraft Crash Report ----\nMod 'Sodium Extra' (sodium-extra) 0.6 requires version 0.6 of mod 'Sodium' (sodium), which is missing!\n");
        Assert.Equal(TrialState.Crashed, PackTrial.Look(dir, since));
        Assert.Contains("needs", PackTrial.Why(dir, since)!.Title);

        Assert.Equal([root], PackTrial.Leftovers(prism));
        Assert.Throws<IOException>(() => PackTrial.Remove(pack.Dir));
        PackTrial.Remove(root);
        Assert.False(Directory.Exists(root));
        Assert.True(File.Exists(Path.Combine(_dir, "i/Pack/minecraft/mods/a.jar")));
    }
}
