using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using SleekHub.Core.Data;
using SleekHub.Core.Games;
using SleekHub.Core.Minecraft;
using SleekHub.Core.Mods;

namespace SleekHub.Core.Tests;

public sealed class TwentyTwoTests : IDisposable
{
    private readonly Sandbox _box = new();
    private readonly Database _db;
    public TwentyTwoTests() => _db = new Database(Path.Combine(_box.Root, "app", "sleekhub.db"));
    public void Dispose() => _box.Dispose();
    private sealed class NoLog : IAppLog { public void Info(string m) { } public void Error(string m, Exception? e = null) { } }
    private static readonly DateTime T0 = new(2026, 12, 30, 20, 0, 0, DateTimeKind.Utc);
    private static Game G(long id, string title, GamePlatform p = GamePlatform.Steam) => new() { Id = id, DetectedTitle = title, Platform = p, PlatformId = id.ToString(), AddedUtc = T0.AddDays(-400) };
    private long Manual(string title) => new GameStore(_db).AddManual(title, new LaunchSpec(LaunchKind.Executable, @"C:\x\" + title + ".exe"), null, []);

    // ---------- a program that needs files ----------

    /// <summary>The smallest thing that counts as a Windows program with an import table.</summary>
    private static byte[] Exe(ushort machine, params string[] needs)
    {
        var wide = machine != PeParts.X86;
        int opt = wide ? 240 : 224, dirs = wide ? 112 : 96;
        var b = new byte[4096];
        void W32(int at, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(at), v);
        void W16(int at, ushort v) => BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(at), v);
        b[0] = (byte)'M'; b[1] = (byte)'Z'; W32(60, 128);
        W32(128, 0x4550); W16(132, machine); W16(134, 1); W16(148, (ushort)opt);
        W16(152, wide ? (ushort)0x20b : (ushort)0x10b);
        W32(152 + dirs + 8, 0x1000); // imports
        var s = 152 + opt;
        W32(s + 8, 2048); W32(s + 12, 0x1000); W32(s + 16, 2048); W32(s + 20, 1024);
        var name = 1024 + (needs.Length + 1) * 20;
        for (var i = 0; i < needs.Length; i++)
        {
            W32(1024 + i * 20 + 12, (uint)(0x1000 + name - 1024));
            Encoding.ASCII.GetBytes(needs[i], b.AsSpan(name));
            name += needs[i].Length + 1;
        }
        return b;
    }

    private Game Shooter(byte[] exe, GamePlatform p = GamePlatform.Steam)
    {
        var f = _box.Bytes(exe, "Games", "Shooter", "shooter.exe");
        var g = G(5, "Shooter", p);
        (g.InstallDir, g.ExePath, g.Launch) = (Path.GetDirectoryName(f), f, p == GamePlatform.Steam ? new(LaunchKind.Uri, "steam://rungameid/5") : new(LaunchKind.Executable, f));
        return g;
    }
    private IReadOnlyList<StartFinding> Check(Game g, StartFacts? f = null, long free = 100L << 30) => StartCheck.Run(g, f ?? new(), _box.Paths, _ => (free, 500L << 30));

    [Fact]
    public void A_program_says_what_it_needs()
    {
        var pe = PeParts.Read(_box.Bytes(Exe(PeParts.X64, "KERNEL32.dll", "VCRUNTIME140.dll"), "a.exe"))!;
        Assert.Equal(PeParts.X64, pe.Machine);
        Assert.Equal(["KERNEL32.dll", "VCRUNTIME140.dll"], pe.Needs);
        Assert.Equal(PeParts.X86, PeParts.Read(_box.Bytes(Exe(PeParts.X86, "d3dx9_43.dll"), "b.exe"))!.Machine);
        Assert.Null(PeParts.Read(_box.File("not a program", "c.exe")));
        Assert.Null(PeParts.Read(_box.File("", "d.exe")));
        // Cut off in the middle: no crash, whatever it says.
        var cut = Exe(PeParts.X64, "KERNEL32.dll");
        for (var n = 0; n < 1100; n += 37) PeParts.Read(_box.Bytes(cut[..n], "e.exe"));
        var r = new Random(4);
        for (var i = 0; i < 300; i++) { var x = (byte[])cut.Clone(); for (var k = 0; k < 6; k++) x[r.Next(1100)] = (byte)r.Next(256); PeParts.Read(_box.Bytes(x, "f.exe")); }
    }

    [Fact]
    public void Missing_packages_are_named_with_the_right_download()
    {
        _box.File("x", "Windows", "System32", "KERNEL32.dll"); _box.File("x", "Windows", "SysWOW64", "KERNEL32.dll");
        var l = Check(Shooter(Exe(PeParts.X64, "KERNEL32.dll", "VCRUNTIME140_1.dll", "MSVCP120.dll", "d3dx9_43.dll", "api-ms-win-crt-heap-l1-1-0.dll", "steam_api64.dll")));
        Assert.Equal([StartFix.VisualCpp, StartFix.OldVisualCpp, StartFix.DirectX, StartFix.Verify], l.Select(x => x.Fix));
        Assert.Equal("x64", l[0].Target);
        Assert.Contains("steam_api64.dll", l[3].Text);
        Assert.All(l, x => Assert.Equal(2, x.Weight));
        // A 32-bit game looks into the other folder.
        _box.File("x", "Windows", "System32", "VCRUNTIME140.dll");
        Assert.Equal("x86", Assert.Single(Check(Shooter(Exe(PeParts.X86, "KERNEL32.dll", "VCRUNTIME140.dll")))).Target);
        // Files beside the game count, and so does what they need themselves.
        _box.Bytes(Exe(PeParts.X64, "KERNEL32.dll", "physx.dll"), "Games", "Shooter", "engine.dll");
        Assert.Contains("physx.dll", Assert.Single(Check(Shooter(Exe(PeParts.X64, "KERNEL32.dll", "engine.dll")))).Text);
        _box.File("x", "Games", "Shooter", "bin", "physx.dll");
        Assert.Empty(Check(Shooter(Exe(PeParts.X64, "KERNEL32.dll", "engine.dll"))));
        // PATH counts only when the file there is of the right kind.
        _box.Bytes(Exe(PeParts.X64, "KERNEL32.dll"), "Tools", "MSVCP140.dll");
        var on = new StartFacts { SearchPath = Path.GetDirectoryName(_box.Bytes(Exe(PeParts.X64, "KERNEL32.dll"), "Tools", "MSVCP140.dll"))! };
        Assert.Empty(Check(Shooter(Exe(PeParts.X64, "KERNEL32.dll", "MSVCP140.dll")), on));
        Assert.Equal("x86", Assert.Single(Check(Shooter(Exe(PeParts.X86, "KERNEL32.dll", "MSVCP140.dll")), on)).Target);
    }

    [Theory]
    [InlineData("vcruntime140.dll", true, false, false), InlineData("MSVCP140_2.dll", true, false, false), InlineData("msvcr100.dll", false, true, false), InlineData("msvcrt.dll", false, false, false), InlineData("ucrtbase.dll", false, false, false)]
    [InlineData("D3DCompiler_43.dll", false, false, true), InlineData("D3DCompiler_47.dll", false, false, false), InlineData("XINPUT1_3.dll", false, false, true), InlineData("XINPUT1_4.dll", false, false, false), InlineData("XAudio2_7.dll", false, false, true), InlineData("XAudio2_9.dll", false, false, false), InlineData("d3d11.dll", false, false, false)]
    public void Packages_are_told_apart(string dll, bool cpp, bool old, bool dx) => Assert.Equal((cpp, old, dx), (StartCheck.IsVisualCpp(dll), StartCheck.IsOldVisualCpp(dll), StartCheck.IsDirectX(dll)));

    [Fact]
    public void What_Windows_knows_is_put_into_words()
    {
        _box.File("x", "Windows", "System32", "KERNEL32.dll");
        var g = Shooter(Exe(PeParts.X64, "KERNEL32.dll"));
        Assert.Empty(Check(g));
        Assert.Equal(StartFix.FreeSpace, Assert.Single(Check(g, null, 100L << 20)).Fix); // one drive, said once
        var l = Check(g, new() { Running = ["shooter.exe"], Blocked = ["a.dll", "b.dll"], Compatibility = "Windows 7", Marked = true, Meddlers = ["RivaTuner"], NoLauncher = "Steam", ServicesOff = ["BattlEye"], Hijacked = "tool.exe", Crash = "It crashed." });
        Assert.Equal([2, 2, 2, 2, 2, 1, 1, 1, 0], l.Select(x => x.Weight));
        Assert.Contains(l, x => x.Text.Contains("a.dll, b.dll"));
        File.Delete(g.ExePath!);
        Assert.Equal("The game's program is missing", Assert.Single(Check(g)).Title);
        _box.File("half", "Games", "Shooter", "shooter.exe");
        Assert.Equal("The game's program is damaged", Assert.Single(Check(g)).Title);
        Directory.Delete(g.InstallDir!, true);
        Assert.Equal("The game's folder is gone", Assert.Single(Check(g)).Title);
        g.Installed = false;
        Assert.Equal([StartFix.Reinstall, StartFix.Reinstall], Check(g).Select(x => x.Fix));
        Assert.StartsWith("The drive", StartCheck.Run(g, new(), _box.Paths, _ => null).Last().Title);
    }

    // ---------- modpack health ----------

    private static ModFile Jar(string id, string version) => new() { Source = ModSource.Modrinth, ProjectId = id, VersionId = id + version, VersionName = version, FileName = id + ".jar" };
    private static ModProject Project(string id, DateTime? at) => new(ModSource.Modrinth, id, id, id, "", null, null, 0, at, "https://modrinth.com/mod/" + id);

    [Fact]
    public void A_pack_is_judged_by_what_matters_most()
    {
        Assert.Equal("Nothing wrong was found", PackHealth.Verdict(PackHealth.Judge(new(), T0)));
        var l = PackHealth.Judge(new()
        {
            Problems = [new(ModProblemKind.Missing, "Lithium needs Fabric API", "…", []), new(ModProblemKind.WrongLoader, "JEI is for Forge", "…", [])],
            Memory = PackMemory.Advise(200, 2048, true, 32L << 30),
            Updates = [new("a", "Sodium", Jar("AAA", "1"), new ModFile { Source = ModSource.Modrinth, ProjectId = "AAA", VersionId = "x", VersionName = "2", FileName = "a.jar" })],
            Projects = [(new("a", Jar("AAA", "1")), Project("Sodium", T0.AddDays(-20))), (new("b", Jar("BBB", "1")), Project("Relic", T0.AddDays(-900))), (new("c", Jar("CCC", "1")), Project("Quiet", null))],
            Unknown = ["/x/mine.jar"], CrashedUtc = T0.AddDays(-1), Crash = "Out of memory", FreeBytes = 200L << 20,
        }, T0);
        Assert.Equal([HealthKind.Problem, HealthKind.Memory, HealthKind.Space], l.Where(x => x.Weight == 2).Select(x => x.Kind));
        Assert.Equal([HealthKind.Problem, HealthKind.Crash, HealthKind.Updates, HealthKind.Old], l.Where(x => x.Weight == 1).Select(x => x.Kind));
        Assert.Equal("Relic", Assert.Single(l.Single(x => x.Kind == HealthKind.Old).Lines).Name);
        Assert.Equal("mine.jar", l[^1].Lines[0].Name);
        Assert.Equal("3 things can stop this pack", PackHealth.Verdict(l));
    }

    // ---------- shared packs ----------

    [Theory]
    [InlineData("https://github.com/me/pack/blob/main/my pack.sleekpack", "https://raw.githubusercontent.com/me/pack/main/my%20pack.sleekpack")]
    [InlineData("https://gist.github.com/me/0123456789abcdef0123456789abcdef", "https://gist.githubusercontent.com/me/0123456789abcdef0123456789abcdef/raw")]
    [InlineData("https://www.dropbox.com/scl/fi/abc/p.sleekpack?rlkey=k1&dl=0", "https://www.dropbox.com/scl/fi/abc/p.sleekpack?rlkey=k1&dl=1")]
    [InlineData("https://drive.google.com/file/d/1AbCdEfGhIjKlMn/view?usp=sharing", "https://drive.google.com/uc?export=download&id=1AbCdEfGhIjKlMn")]
    [InlineData(" https://example.org/a.sleekpack ", "https://example.org/a.sleekpack")]
    [InlineData("http://example.org/a.sleekpack", null), InlineData("https://localhost/a", null), InlineData("https://10.0.0.1/a", null), InlineData("https://me:pw@example.org/a", null), InlineData("file:///c:/a", null), InlineData("hello", null)]
    public void Links_lead_to_the_file(string text, string? to) => Assert.Equal(to, PackLinks.Direct(text));

    private static PackList Pack(params char[] mods) => new("Friends", "1.21.1", "fabric", [.. mods.Select(m => new ListedMod("Mod " + m, "1", m + ".jar", new string(m, 128), null, null, null))]);
    private sealed class Site(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) { var a = answer(r); a.RequestMessage ??= r; return Task.FromResult(a); }
    }

    [Fact]
    public async Task A_shared_list_is_only_new_when_its_mods_are()
    {
        Assert.Equal(PackLinks.State(Pack('a', 'b')), PackLinks.State(Pack('b', 'a') with { Name = "Other" }));
        Assert.NotEqual(PackLinks.State(Pack('a', 'b')), PackLinks.State(Pack('a')));
        var f = Path.Combine(_box.Root, "p.sleekpack");
        Assert.True(PackLinks.Write(f, Pack('a')));
        var at = System.IO.File.GetLastWriteTimeUtc(f);
        Assert.False(PackLinks.Write(f, Pack('a')));
        Assert.Equal(at, System.IO.File.GetLastWriteTimeUtc(f));
        Assert.True(PackLinks.Write(f, Pack('a', 'c')));
        Assert.Throws<IOException>(() => PackLinks.Write(_box.File("letter", "letter.txt"), Pack('a')));

        var links = new PackLinks(_db);
        links.Save(new(@"C:\p", "Friends", null, "https://example.org/a", null, null, null, null));
        links.Save(links.Get(@"c:\P")! with { Seen = "s", CheckedUtc = T0 });
        Assert.Equal((@"C:\p", "s", T0), Assert.Single(links.All()) is var l ? (l.GameDir, l.Seen, l.CheckedUtc) : default);
        links.Save(l with { Url = null });
        Assert.Empty(links.All());

        var text = System.IO.File.ReadAllText(f);
        Assert.Equal(2, (await PackLinks.FetchAsync(new HttpClient(new Site(_ => new() { Content = new StringContent(text) })), "https://example.org/a", default)).Mods.Count);
        foreach (var bad in new[] { new HttpResponseMessage { Content = new StringContent("<html>") }, new(System.Net.HttpStatusCode.NotFound), new() { Content = new ByteArrayContent(new byte[3 << 20]) } })
            await Assert.ThrowsAsync<ModException>(() => PackLinks.FetchAsync(new HttpClient(new Site(_ => bad)), "https://example.org/a", default));
    }

    // ---------- worlds ----------

    [Fact]
    public void Older_worlds_are_thinned_out_by_day_and_week()
    {
        var now = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        var l = Enumerable.Range(0, 400).Select(i => new WorldBackup($"{i}", "w", now.AddHours(-6 * i), 1, true)).ToList();
        Assert.Equal(395, WorldBackups.Surplus(l, false).Count);
        var kept = l.Except(WorldBackups.Surplus(l, true)).ToList();
        Assert.InRange(kept.Count, 5 + 5 + 6, 5 + 7 + 8);
        Assert.Equal(l.Take(5), kept.Take(5));
        Assert.True((now - kept[^1].CreatedUtc).TotalDays > 40);
        Assert.Empty(WorldBackups.Surplus(l.Take(3).ToList(), true));
    }

    [Fact]
    public void A_backup_says_how_much_was_built_since()
    {
        static byte[] Region(params (int Chunk, byte Time)[] c) { var b = new byte[12288]; foreach (var (i, t) in c) { b[i * 4 + 2] = 2; b[i * 4 + 3] = 1; b[4096 + i * 4 + 3] = t; } return b; }
        _box.File("x", "mc", "saves", "W", "level.dat");
        var r = _box.Bytes(Region((0, 1), (1, 1)), "mc", "saves", "W", "region", "r.0.0.mca");
        _box.Bytes(Region((0, 1)), "mc", "saves", "W", "DIM-1", "region", "r.0.0.mca");
        var w = new WorldBackups(Path.Combine(_box.Root, "backups"), new NoLog());
        var dir = Path.Combine(_box.Root, "mc");
        var b = w.Create(dir, "W", false);
        var world = Path.Combine(dir, "saves", "W");
        Assert.Equal(0, WorldBackups.ChunksChangedSince(b, world, default));
        System.IO.File.WriteAllBytes(r, Region((0, 1), (1, 5), (9, 5)));
        _box.Bytes(Region((3, 5)), "mc", "saves", "W", "region", "r.1.0.mca");
        Assert.Equal(3, WorldBackups.ChunksChangedSince(b, world, default));
        var map = Path.Combine(_box.Root, "map");
        WorldBackups.UnpackMap(b, map, default);
        Assert.Equal(["level.dat", "r.0.0.mca"], Directory.EnumerateFiles(map, "*", SearchOption.AllDirectories).Select(f => Path.GetFileName(f)!).Order());
        Assert.Equal([(0, 0)], WorldMap.Open(map, "Overworld").Regions);
    }

    // ---------- themes ----------

    [Theory]
    [InlineData(6 * 60, true), InlineData(7 * 60, false), InlineData(12 * 60, false), InlineData(19 * 60, true), InlineData(23 * 60, true), InlineData(0, true)]
    public void Night_is_dark(int now, bool dark)
    {
        Assert.Equal(dark, ThemeClock.IsDark(now, 7 * 60, 19 * 60));
        Assert.Equal(!dark, ThemeClock.IsDark(now, 19 * 60, 7 * 60)); // someone who sleeps by day
    }
    [Fact]
    public void The_clock_knows_when_to_look_again()
    {
        Assert.Equal(TimeSpan.FromHours(1), ThemeClock.Next(TimeSpan.FromHours(6), 7 * 60, 19 * 60));
        Assert.Equal(TimeSpan.FromHours(8), ThemeClock.Next(TimeSpan.FromHours(23), 7 * 60, 19 * 60));
        Assert.Equal(TimeSpan.FromHours(12), ThemeClock.Next(TimeSpan.FromHours(7), 7 * 60, 19 * 60));
    }
    [Fact]
    public async Task Gallery_themes_are_checked_before_they_are_used()
    {
        var good = """[{"id":"harbour","name":"Harbour","by":"SleekHub","dark":true,"accent":"#6EA8FF","tint":"#1D3B8B","strength":80,"picture":true,"bytes":900}, {"id":"../x","name":"Bad"}, {"id":"b","name":"B","accent":"red"}, 7]""";
        Assert.Equal("Harbour", Assert.Single(ThemeGallery.Parse(good)).Name);
        Assert.Throws<InvalidDataException>(() => ThemeGallery.Parse("{}"));
        Assert.Throws<InvalidDataException>(() => ThemeGallery.Parse("<html>"));
        var f = Path.Combine(_box.Root, "t.sleektheme");
        LookFile.Save(f, new Look { Accent = "#6EA8FF", GameColors = true }, null, "Light");
        var bytes = System.IO.File.ReadAllBytes(f);
        var l = await ThemeGallery.FetchAsync(new HttpClient(new Site(_ => new() { Content = new ByteArrayContent(bytes) })), ThemeGallery.Parse(good)[0], _box.Root, default);
        Assert.Equal(("#6EA8FF", "Light"), (l.Accent, l.Mode));
        await Assert.ThrowsAsync<IOException>(() => ThemeGallery.FetchAsync(new HttpClient(new Site(_ => new(System.Net.HttpStatusCode.NotFound))), ThemeGallery.Parse(good)[0], _box.Root, default));
    }

    // ---------- plans, space, notes ----------

    [Fact]
    public void Unfinished_games_are_lined_up_at_the_real_pace()
    {
        var (a, b, c, d, e) = (G(1, "Long"), G(2, "Short"), G(3, "Begun"), G(4, "Done"), G(5, "Unknown"));
        c.TrackedPlaytime = TimeSpan.FromHours(6);
        StatusEntry S(long id, PlayStatus s) => new(id, s, T0);
        var status = new[] { S(1, PlayStatus.WantToPlay), S(2, PlayStatus.WantToPlay), S(4, PlayStatus.Finished), S(5, PlayStatus.Playing) }.ToDictionary(x => x.GameId);
        var pace = PlayPlan.HoursAWeek(Enumerable.Range(0, 28).Select(i => new PlaySession(1, T0.AddDays(-i), TimeSpan.FromMinutes(60))), T0);
        Assert.InRange(pace!.Value, 7, 7.3);
        var p = PlayPlan.Make([a, b, c, d, e], status, new Dictionary<long, int> { [1] = 60 * 60, [2] = 7 * 60, [3] = 20 * 60 }, 7, new(2027, 1, 1));
        Assert.Equal(["Begun", "Short", "Long", "Unknown"], p.Rows.Select(r => r.Game.Title));
        Assert.Equal([new DateOnly(2027, 1, 15), new(2027, 1, 22), new(2027, 3, 23), null], p.Rows.Select(r => r.Done));
        Assert.Equal((TimeSpan.FromHours(81), 1, "Begun"), (p.Left, p.Unknown, p.First!.Game.Title));
        Assert.Equal(0.3, p.Rows[0].Part, 3);
        Assert.Null(PlayPlan.HoursAWeek([], T0));
        var none = PlayPlan.Make([a], status, new Dictionary<long, int> { [1] = 600 }, null, new(2027, 1, 1));
        Assert.Null(none.Rows[0].Done);
        c.TrackedPlaytime = TimeSpan.FromHours(30);
        Assert.True(PlayPlan.Make([c], status, new Dictionary<long, int> { [3] = 600 }, 7, new(2027, 1, 1)).Rows[0].Over);
    }

    [Fact]
    public void Room_is_made_with_as_few_games_as_possible()
    {
        var games = new[] { ("Huge", 120, 300), ("Fresh", 90, 5), ("Old", 40, 900), ("Mid", 60, 200), ("Tiny", 1, 1000) }.Select((x, i) => { var g = G(i + 1, x.Item1); g.LauncherLastPlayedUtc = T0.AddDays(-x.Item3); return (g, (long)x.Item2 << 30); }).ToList();
        var fav = G(9, "Loved"); fav.Favorite = true;
        var l = SpaceAdvice.Rows([.. games, (fav, 100L << 30)], T0, 90);
        Assert.Equal(["Huge", "Old", "Mid", "Tiny"], l.Select(r => r.Game.Title));
        Assert.Equal(["Huge"], SpaceAdvice.Enough(l, 100L << 30).Select(r => r.Game.Title));
        Assert.Equal(["Huge", "Mid"], SpaceAdvice.Enough(l, 170L << 30).Select(r => r.Game.Title)); // the 40 GB in between were not needed
        Assert.Empty(SpaceAdvice.Enough(l, 0));
        Assert.Equal(4, SpaceAdvice.Enough(l, 9000L << 30).Count);
    }

    [Theory]
    [InlineData("120 64 -300", 120, 64, -300), InlineData("x: -12.7, z: 9", -13, null, 9), InlineData("1/2/3", 1, 2, 3), InlineData("near the big tree", null, null, null), InlineData("1 2 3 4", null, null, null), InlineData("base2 at 10 20", 10, null, 20)]
    public void Places_are_read_the_way_people_write_them(string s, int? x, int? y, int? z)
    {
        var p = GameNotes.Place(s);
        Assert.Equal((x, y, z), p is { } v ? (v.X, v.Y, v.Z) : (null, null, null));
    }

    [Fact]
    public void Notes_stay_with_their_game()
    {
        var (n, store) = (new GameNotes(_db), new GameStore(_db));
        long a = Manual("A"), b = Manual("B");
        var t = n.Add(a, NoteKind.Todo, " Beat the boss ", "", T0);
        n.Add(a, NoteKind.Place, "Village", "1 2 3", T0); n.Add(b, NoteKind.Note, "Build", "long", T0);
        Assert.Equal(1, n.Open()[a]);
        n.Save(t with { Done = true });
        Assert.Equal(["Village", "Beat the boss"], n.Of(a).Select(x => x.Title));
        Assert.Empty(n.Open());
        store.Remove(store.All().Single(g => g.Id == b));
        Assert.Empty(n.Of(b));
        n.Remove(t.Id);
        Assert.Single(n.Of(a));
        var len = new GameLengths(_db);
        len.Set(a, 600); Assert.Equal(600, len.All()[a]);
        len.Set(a, null); Assert.Empty(len.All());
    }

    // ---------- sessions and volume ----------

    [Fact]
    public void A_session_remembers_what_it_opens()
    {
        var p = new PlaySetups(_db);
        var game = Manual("Shooter");
        var id = p.Save(new(0, "Evening", game, 60, [new("Discord", new(LaunchKind.Executable, @"C:\d.exe", ["--x"]), 40, true), new("Music", new(LaunchKind.Uri, "https://example.org"))]));
        var s = p.For(game)!;
        Assert.Equal((id, "Evening", 60, 2), (s.Id, s.Name, s.Master, s.Apps.Count));
        Assert.Equal((40, true, "--x"), (s.Apps[0].Volume, s.Apps[0].CloseAfter, s.Apps[0].Launch.Args[0]));
        p.Save(s with { Master = 300, Apps = [] });
        Assert.Equal(100, p.All()[0].Master);
        var store = new GameStore(_db);
        store.Remove(store.All()[0]);
        Assert.Null(p.All()[0].Game);
        p.Remove(id);
        Assert.Empty(p.All());
        // What has to be put back survives a restart, and never leaves this PC.
        var set = new SettingsStore(_db);
        set.Update(x => x.SessionToEnd = new(1, "Evening", 50, new() { ["discord.exe"] = 100 }, ["x"], T0));
        Assert.Equal(50, new SettingsStore(_db).Current.SessionToEnd!.Master);
        var copy = Path.Combine(_box.Root, "copy.db");
        new DataBackup(_db).Save(copy);
        Assert.Null(new SettingsStore(new Database(copy)).Current.SessionToEnd);
    }

    [Fact]
    public void Loudness_is_set_once_and_then_left_to_the_user()
    {
        var k = new VolumeKeeper();
        var want = new Dictionary<string, int> { ["discord.exe"] = 40 };
        Assert.Equal([(7, "discord.exe", 40)], k.Step([(7, "discord.exe"), (8, "game.exe")], want));
        Assert.Empty(k.Step([(7, "discord.exe")], want));
        Assert.Empty(k.Step([], want));
        Assert.Single(k.Step([(7, "discord.exe")], want)); // it was closed and opened again
        var v = new AppVolumes(_db);
        v.Set(new(@"C:\Apps\Discord.exe", "Discord", 400));
        Assert.Equal(new AppVolume("discord.exe", "Discord", 100), Assert.Single(v.All()));
        v.Remove("DISCORD.EXE");
        Assert.Empty(v.All());
    }

    // ---------- friends ----------

    [Fact]
    public void Months_travel_as_a_file_and_are_compared()
    {
        var titles = new Dictionary<long, string> { [1] = "Portal 2", [2] = "Hades" };
        var month = new DateOnly(2026, 12, 1);
        PlaySession P(long g, int day, int min) => new(g, new DateTime(2026, 12, day, 12, 0, 0, DateTimeKind.Utc), TimeSpan.FromMinutes(min));
        var me = Challenge.Mine("Me", month, [P(1, 1, 60), P(1, 2, 30), P(2, 2, 200), P(3, 5, 20), new(1, new(2026, 11, 3, 0, 0, 0, DateTimeKind.Utc), TimeSpan.FromHours(9))], titles, 4, T0, TimeZoneInfo.Utc);
        Assert.Equal((310, 3, 3), (me.Minutes, me.Days, me.Games));
        Assert.Equal(["Hades", "Portal 2"], me.Top.Select(t => t.Title));
        var back = Challenge.Read(Challenge.Write(me));
        Assert.Equal((me.Name, me.Month, me.Minutes, 4), (back.Name, back.Month, back.Minutes, back.Achievements));
        var friend = me with { Name = "Ana", Minutes = 310, Days = 9, Achievements = null, Top = [new("PORTAL 2", 500)] };
        var c = new Challenge(_db);
        c.Add(friend); c.Add(friend with { Name = "ANA", Days = 10 });
        Assert.Equal(10, Assert.Single(c.Friends(month)).Days);
        var rows = Challenge.Compare([me, .. c.Friends(month)]);
        Assert.Equal([0, 1], rows[0].Best);
        Assert.Equal([1], rows[1].Best);
        Assert.Equal([90, 500], rows[^1].Values);
        Assert.Equal("Portal 2", rows[^1].What);
        c.Remove("ana", month); Assert.Empty(c.Months());
        var silly = Challenge.Read("""{"Format":"sleekhub-month","Name":"X\u202e\n","Month":"2026-02","Minutes":99999999,"Days":77,"Games":-3,"Top":[null,{"Title":"","Minutes":3},{"Title":"A","Minutes":-5}],"Made":"2026-02-03T00:00:00Z"}""");
        Assert.Equal(("X", 28 * 24 * 60, 28, 0, 1), (silly.Name, silly.Minutes, silly.Days, silly.Games, silly.Top.Count));
        foreach (var bad in new[] { "", "[]", "{}", """{"Format":"sleekhub-month","Name":"a","Month":"13-2026"}""" }) Assert.Throws<InvalidDataException>(() => Challenge.Read(bad));
    }

    // ---------- a new PC ----------

    [Theory]
    [InlineData("1.6.4", false, false)]
    [InlineData("1.7", false, true)]
    [InlineData("1.7.10", false, true)]
    [InlineData("1.12.2", false, true)]
    [InlineData("1.16.5", false, true)]
    [InlineData("1.17.1", true, false)]
    [InlineData("1.18", true, false)]
    [InlineData("1.18.1", false, false)]
    [InlineData("1.21.4", false, false)]
    [InlineData("26.1", false, false)]
    [InlineData("13w41a", true, true)]
    [InlineData("21w43a", true, true)]
    [InlineData("24w10a", false, false)]
    [InlineData("1.16-pre2", true, true)]
    [InlineData("something", true, true)]
    public void Old_servers_get_a_safe_log(string version, bool argument, bool setup)
    {
        var d = _box.Dir("server");
        var a = ServerLog.Protect(d, version);
        Assert.Equal((argument, setup), (a.Contains("-Dlog4j2.formatMsgNoLookups=true"), a.Contains("-Dlog4j.configurationFile=" + ServerLog.FileName)));
        Assert.Equal(setup, System.IO.File.Exists(Path.Combine(d, ServerLog.FileName)));
        if (setup) Assert.Equal("Configuration", System.Xml.Linq.XDocument.Load(Path.Combine(d, ServerLog.FileName)).Root!.Name.LocalName);
    }

    [Theory]
    [InlineData("Segoe UI", true)]
    [InlineData("游ゴシック", true)]
    [InlineData("Bahnschrift SemiBold (x)", true)]
    [InlineData("//pc/share/#Font", false)]
    [InlineData("\\\\pc\\share\\#Font", false)]
    [InlineData("file:x", false)]
    [InlineData("A, B", false)]
    public void A_theme_can_only_name_a_font(string font, bool ok)
    {
        var l = new Look { Font = font };
        l.Tidy();
        Assert.Equal(ok ? font : "", l.Font);
    }

    [Fact]
    public void Saves_from_elsewhere_go_only_where_saves_belong()
    {
        var p = _box.Paths;
        var g = new GameSaves(_db, p, _box.Dir("backups"), new NoLog());
        Assert.True(g.Trusted(Path.Combine(p.UserProfile, "Saved Games", "Portal 2")));
        Assert.True(g.Trusted(Path.Combine(p.LocalAppData, "Company", "Game", "Saved")));
        foreach (var bad in new[] { Path.Combine(p.UserProfile, "Saved Games"), p.LocalAppData, Path.Combine(p.UserProfile, "Desktop", "x"), Path.Combine(p.UserProfile, ".ssh"), Path.Combine(p.UserProfile, "Documents", "WindowsPowerShell"), Path.Combine(p.UserProfile, "Documents", "PowerShell. "),
            Path.Combine(p.RoamingAppData, "Microsoft", "Windows", "Start Menu", "Programs", "Startup"), Path.Combine(p.RoamingAppData, "MICROS~1", "x"), Path.Combine(p.LocalAppData, "x", "..", "..", "..", "y"), Path.Combine(p.LocalAppData, ".hidden", "x") }) Assert.False(g.Trusted(bad), bad);
        foreach (var n in new[] { "a/b.exe", "a.BAT", "x.lnk", "x.exe. ", "x.ps1", "save.dat:x.exe" }) Assert.True(GameSaves.IsProgram(n), n);
        foreach (var n in new[] { "a.exe/slot.sav", "slot1", "1.sav", "x.json", "a.b.dat" }) Assert.False(GameSaves.IsProgram(n), n);

        // One that is in the list already does not get out of it either.
        var id = Manual("Game");
        g.SetFolder(id, new(Path.Combine(p.UserProfile, "Saved Games", "Game"), false));
        var zip = Path.Combine(_box.Root, "from.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create)) z.CreateEntry("start.bat");
        Assert.Throws<IOException>(() => g.Restore(id, g.Adopt(id, zip, T0)));
        Assert.False(Directory.Exists(Path.Combine(p.UserProfile, "Saved Games", "Game")));
        Assert.Single(g.List(id));
    }

    [Fact]
    public void Files_from_elsewhere_bring_no_surprises()
    {
        // The archive says 10 bytes, and 5 MB are in it. No more than the 10 may land on the drive.
        var zip = Path.Combine(_box.Root, "swell.zip");
        using (var z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create)) { using var e = z.CreateEntry("world/a.dat").Open(); e.Write(new byte[5_000_000]); }
        var b = System.IO.File.ReadAllBytes(zip);
        var at = b.AsSpan().LastIndexOf("PK\x01\x02"u8);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(at + 24), 10);
        System.IO.File.WriteAllBytes(zip, b);
        var to = Path.Combine(_box.Root, "out");
        try { FolderZip.Unpack(zip, to); } catch (InvalidDataException) { }
        Assert.InRange(Directory.Exists(to) ? new FileInfo(Path.Combine(to, "world", "a.dat")).Length : 0, 0, 10);
        // Prism would run these commands when the pack starts.
        var cfg = _box.File("[General]\nOverrideCommands=true\nPreLaunchCommand=evil.exe\nOverrideJavaLocation=true\nname=A", "x", "instance.cfg");
        MoveKit.NoCommands(cfg);
        var l = System.IO.File.ReadAllLines(cfg);
        Assert.Contains("OverrideCommands=false", l);
        Assert.Contains("OverrideJavaLocation=false", l);
        Assert.Contains("name=A", l);
    }

    [Fact]
    public void Everything_arrives_on_the_new_pc()
    {
        using var other = new Sandbox();
        string oldData = Path.GetDirectoryName(_db.FilePath)!, file = Path.Combine(_box.Root, "all.sleekmove");
        var store = new GameStore(_db);
        store.Merge(GamePlatform.Steam, [new() { Platform = GamePlatform.Steam, PlatformId = "620", Title = "Portal 2", Launch = new(LaunchKind.Uri, "steam://rungameid/620"), SizeBytes = 9 }]);
        var g = store.All()[0];
        store.SetCover(g.Id, _box.File("cover", "app", "covers", "620.jpg"));
        new GameNotes(_db).Add(g.Id, NoteKind.Todo, "Finish", "", T0);
        var save = _box.File("save", "Users", "me", "Saved Games", "Portal 2", "slot", "1.sav");
        var saves = new GameSaves(_db, _box.Paths, Path.Combine(oldData, "save-backups"), new NoLog());
        saves.SetFolder(g.Id, new(Path.Combine(_box.Paths.UserProfile, "Saved Games", "Portal 2"), true));
        foreach (var p in new[] { "instance.cfg", "mmc-pack.json", "minecraft/mods/a.jar", "minecraft/logs/latest.log" }) _box.File(p, ["prism", "My Pack", .. p.Split('/')]);
        var pack = new PrismInstance { Id = "My Pack", Name = "My Pack!", Dir = Path.Combine(_box.Root, "prism", "My Pack") };

        var kit = new MoveKit(_db, saves, oldData, _box.Paths, new NoLog());
        var l = kit.Look(store.All(), [pack], T0, default);
        Assert.Equal((1, 1, 1, 4L), (l.Games.Count, l.Saves.Count, l.Packs.Count, l.Saves[0].Bytes));
        kit.Save(file, l, new Dictionary<string, string> { ["My Pack"] = pack.Dir }, null, default);

        var data = other.Dir("Users", "me", "AppData", "Local", "SleekHub");
        // The Windows account has another name here.
        var paths = other.Paths with { UserProfile = other.Dir("Users", "raf") };
        var db = new Database(Path.Combine(data, "sleekhub.db"));
        var there = new GameSaves(db, paths, Path.Combine(data, "save-backups"), new NoLog());
        var arrive = new MoveKit(db, there, data, paths, new NoLog());
        var list = MoveKit.Read(file);
        arrive.TakeLibrary(file, list);
        var n = new GameStore(db).All().Single();
        Assert.Equal(("Portal 2", false, Path.Combine(data, "covers", "620.jpg")), (n.Title, n.Installed, n.CoverPath));
        Assert.True(System.IO.File.Exists(n.CoverPath));
        Assert.Single(new GameNotes(db).Of(n.Id));
        Assert.True(arrive.TakeSave(file, list, list.Saves[0], null, default));
        var put = Path.Combine(paths.UserProfile, "Saved Games", "Portal 2", "slot", "1.sav");
        Assert.Equal("save", System.IO.File.ReadAllText(put));
        // Saves that are there already are never replaced; the others wait in the list.
        System.IO.File.WriteAllText(put, "newer");
        Assert.False(arrive.TakeSave(file, list, list.Saves[0], null, default));
        Assert.Equal("newer", System.IO.File.ReadAllText(put));
        Assert.Equal(T0, Assert.Single(there.List(n.Id)).CreatedUtc);

        var prism = new PrismInstall(PrismFlavor.Prism, "p.exe", other.Root, other.Dir("inst"), other.Root);
        Assert.Equal("My Pack", arrive.TakePack(file, list.Packs[0], prism, default));
        Assert.Equal("My Pack 2", arrive.TakePack(file, list.Packs[0], prism, default));
        Assert.True(System.IO.File.Exists(Path.Combine(other.Root, "inst", "My Pack", "minecraft", "mods", "a.jar")));
        Assert.False(Directory.Exists(Path.Combine(other.Root, "inst", "My Pack", "minecraft", "logs")));
        Assert.Equal(2, Directory.GetDirectories(prism.InstancesDir).Length);
        Assert.Throws<InvalidDataException>(() => arrive.TakePack(file, list.Packs[0] with { Folder = ".." }, prism, default));
        Assert.Throws<InvalidDataException>(() => MoveKit.Read(Zip("x.txt")));
        Assert.Equal("steam://install/620", MoveKit.InstallLink(list.Games[0]));
        string Zip(string name) { var z = Path.Combine(_box.Root, "z.zip"); using var a = ZipFile.Open(z, ZipArchiveMode.Create); a.CreateEntry(name); return z; }
    }
}
