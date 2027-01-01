using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using SleekHub.Core.Apps;
using SleekHub.Core.Data;
using SleekHub.Core.Games;
using SleekHub.Core.Minecraft;
using SleekHub.Core.Mods;
using SleekHub.Core.Text;

namespace SleekHub.Core.Tests;

/// <summary>What is new in 0.20.0.</summary>
public sealed class TwentyTests : IDisposable
{
    private readonly Sandbox _s = new();
    public void Dispose() => _s.Dispose();

    // ---------- mod safety ----------

    private string Jar(string file, string id, params (string Name, string Text)[] more)
    {
        var p = _s.File("", "mc", "mods", file);
        File.Delete(p);
        using var z = ZipFile.Open(p, ZipArchiveMode.Create);
        foreach (var (n, t) in more.Prepend(("fabric.mod.json", $$"""{"id":"{{id}}","name":"{{id}}"}"""))) { using var w = new StreamWriter(z.CreateEntry(n).Open()); w.Write(t); }
        return p;
    }
    private static string Sha(string f) => Convert.ToHexStringLower(SHA512.HashData(File.ReadAllBytes(f)));
    private static void Index(string file, string project, string hash) =>
        PrismIndex.Write(Path.GetDirectoryName(file)!, project, project, new ModFile { Source = ModSource.Modrinth, ProjectId = project, VersionId = "v1", VersionName = "1", FileName = Path.GetFileName(file), Sha512 = hash }, Path.GetFileName(file));
    private (FakeWeb, ModSafety) Safety()
    {
        var web = new FakeWeb();
        var http = new HttpClient(web);
        var mm = new ModManager([new ModrinthSource(http), new CurseForgeSource(http, () => null)], http, Path.Combine(_s.Root, "b"), new NullLog());
        return (web, new ModSafety(new Database(Path.Combine(_s.Root, "x.db")), mm));
    }
    private IReadOnlyList<MinecraftMod> Mods() => PrismService.ReadGameDir(Path.Combine(_s.Root, "mc")).Mods;

    [Fact]
    public async Task Tells_changed_removed_and_harmless_mods_apart()
    {
        var (web, safety) = Safety();
        var good = Jar("good.jar", "good");
        Index(Jar("gone.jar", "gone"), "GONE", Sha(Path.Combine(_s.Root, "mc", "mods", "gone.jar")));
        Index(Jar("pulled.jar", "pulled"), "PULL", Sha(Path.Combine(_s.Root, "mc", "mods", "pulled.jar")));
        Index(Jar("infected.jar", "infected"), "INF", new string('a', 128));
        Jar("sodium.jar", "sodium");
        Jar("mine.jar", "my-own-mod");
        Jar("sleek-host-1.3.0.jar", "sleekhost");
        string Version(string f, string project) => $$$"""{"{{{Sha(f)}}}":{"id":"v1","project_id":"{{{project}}}","files":[{"filename":"x.jar","url":"https://cdn.modrinth.com/x.jar","hashes":{"sha512":"{{{Sha(f)}}}"}}]}}""";
        web.Json("version_files", Version(good, "GOOD"))
           .Json("v2/projects?ids", """[{"id":"PULL","slug":"pulled","title":"Pulled"},{"id":"INF","slug":"infected","title":"Infected"},{"id":"SOD","slug":"sodium","title":"Sodium","downloads":90000000}]""");

        var r = await safety.CheckAsync(Mods(), default);
        Assert.Equal((7, 1, null), (r.Checked, r.Known, r.Problem));
        Assert.Equal([(SafetyKind.Changed, "infected", 2), (SafetyKind.Removed, "gone", 2), (SafetyKind.Pulled, "pulled", 1), (SafetyKind.Imitates, "sodium", 0), (SafetyKind.Unknown, "my-own-mod", 0)], r.Findings.Select(f => (f.Kind, f.Mod.Name, f.Weight)));
        Assert.Contains("/mod/pulled", r.Findings.Single(f => f.Kind == SafetyKind.Pulled).Url);

        // What was known once is remembered, also without Prism's notes.
        web.Json("version_files", "{}").Json("v2/projects?ids", "[]");
        r = await safety.CheckAsync(Mods(), default);
        Assert.Contains(r.Findings, f => f is { Kind: SafetyKind.Removed, Mod.Name: "good" });
    }

    [Fact]
    public async Task Nothing_is_called_removed_when_the_site_cannot_be_asked()
    {
        var (_, safety) = Safety();
        Index(Jar("gone.jar", "gone"), "GONE", Sha(Path.Combine(_s.Root, "mc", "mods", "gone.jar")));
        Index(Jar("infected.jar", "infected"), "INF", new string('a', 128));
        var r = await safety.CheckAsync(Mods(), default);
        Assert.NotNull(r.Problem);
        Assert.Equal([(SafetyKind.Changed, "infected"), (SafetyKind.Unknown, "gone")], r.Findings.Select(f => (f.Kind, f.Mod.Name)));
    }

    [Fact]
    public void Warning_signs_need_more_than_one_hint()
    {
        Assert.Equal(0, ModSafety.Signs(Jar("chat.jar", "chat", ("a/B.class", "xx https://discord.com/api/webhooks/ yy"))).Weight);
        Assert.Equal(1, ModSafety.Signs(Jar("launcher.jar", "l", ("a/B.class", "launcher_accounts.json"))).Weight);
        Assert.Equal(1, ModSafety.Signs(Jar("exe.jar", "l", ("a/helper.exe", "MZ"))).Weight);
        var (w, lines) = ModSafety.Signs(Jar("thief.jar", "t", ("a/B.class", "launcher_accounts.json"), ("a/C.class", "https://discord.com/api/webhooks/1")));
        Assert.Equal((2, 2), (w, lines.Count));
        Assert.Equal(2, ModSafety.Signs(Jar("stay.jar", "t", ("a/B.class", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run"))).Weight);
        // A mod packed into another one is looked at as well.
        var inner = File.ReadAllBytes(Jar("thief.jar", "t", ("a/B.class", "launcher_accounts.json https://discord.com/api/webhooks/1")));
        var outer = Jar("outer.jar", "o");
        using (var z = ZipFile.Open(outer, ZipArchiveMode.Update)) using (var s = z.CreateEntry("META-INF/jars/t.jar").Open()) s.Write(inner);
        Assert.Equal(2, ModSafety.Signs(outer).Weight);
        Assert.Equal(0, ModSafety.Signs(_s.File("no zip", "broken.jar")).Weight);
    }

    // ---------- where games keep saves ----------

    private const string Manifest = """
        "10,000 Games: \"One\"":
          files:
            <base>/save.dat:
              tags:
                - save
              when:
                - os: windows
        Celeste:
          files:
            "<base>/Saves":
              tags:
                - save
            "<home>/.local/share/Celeste":
              tags:
                - save
              when:
                - os: linux
          steam:
            id: 504230
        Hades:
          cloud:
            steam: true
          files:
            "<winDocuments>/Saved Games/Hades":
              tags:
                - config
                - save
              when:
                - os: windows
            "<winDocuments>/Only settings":
              tags:
                - config
          gog:
            id: 77
          id:
            gogExtra:
              - 78
            steamExtra:
              - 1206340
          installDir:
            Hades: {}
          steam:
            id: 1145360
        It's 'quoted':
          registry:
            HKEY_CURRENT_USER/Software/X:
              tags:
                - save
        Users:
          files:
            "<winLocalAppData>/Studio/*/Slots/<storeUserId>":
              tags:
                - save
            "<root>/userdata/<storeUserId>/<storeGameId>/remote":
              tags:
                - save
        """;
    private SaveAtlas Atlas(string? body = null)
    {
        var web = new FakeWeb();
        if (body is not null) web.File("ludusavi-manifest/master/data/manifest.yaml", Encoding.UTF8.GetBytes(body));
        return new SaveAtlas(new HttpClient(web), _s.Paths, Path.Combine(_s.Root, "data", "saves.tsv"), new NullLog());
    }
    private static Game G(string title, GamePlatform p = GamePlatform.Manual, string id = "", string? dir = null) => new() { DetectedTitle = title, Platform = p, PlatformId = id, InstallDir = dir, Launch = new LaunchSpec(LaunchKind.Uri, "x:") };

    [Fact]
    public void The_list_is_cut_down_to_what_windows_needs()
    {
        var w = new StringWriter();
        Assert.Equal(5, SaveAtlas.Shrink(new StringReader(Manifest), w));
        var l = w.ToString().Split('\n');
        Assert.Equal("10,000 Games: \"One\"\t\t\t<base>/save.dat\t0", l[0]);
        Assert.Equal("Celeste\ts504230\t\t<base>/Saves\t0", l[1]);
        Assert.Equal("Hades\tg77,g78,s1206340,s1145360\tHades\t<winDocuments>/Saved Games/Hades\t0", l[2]);
        Assert.Equal("It's 'quoted'\t\t\t\t1", l[3]);
    }

    [Fact]
    public async Task Finds_the_folders_that_are_really_there()
    {
        var many = Manifest + "\n" + string.Concat(Enumerable.Range(0, 1000).Select(i => $"Game {i}:\n  files:\n    <home>/g{i}:\n      tags:\n        - save\n"));
        var a = Atlas(many);
        Assert.Null(a.Find(G("Hades"), null));
        await a.EnsureAsync(default);
        var hades = _s.Dir("Users", "me", "Documents", "Saved Games", "Hades");
        Assert.Equal([hades], a.Find(G("Anything", GamePlatform.Steam, "1206340"), null)!.Folders);
        Assert.Equal([hades], a.Find(G("HADES!"), null)!.Folders);
        Assert.Equal([hades], a.Find(G("Other name", dir: _s.Dir("Games", "Hades")), null)!.Folders);
        Assert.Null(a.Find(G("Not in the list"), null));
        Assert.Equal((0, true), a.Find(G("It's quoted"), null) is { } q ? (q.Folders.Count, q.Registry) : default);

        // A file stands for its folder, but never for the whole game.
        var game = _s.Dir("Games", "Ten");
        _s.File("x", "Games", "Ten", "save.dat");
        Assert.Empty(a.Find(G("10,000 Games: One", dir: game), null)!.Folders);

        var slots = _s.Dir("Users", "me", "AppData", "Local", "Studio", "Full", "Slots");
        _s.Dir("Users", "me", "AppData", "Local", "Studio", "Full", "Slots", "765");
        var remote = _s.Dir("Steam", "userdata", "1", "9", "remote");
        Assert.Equal([slots, remote], a.Find(G("Users", GamePlatform.Steam, "9"), Path.Combine(_s.Root, "Steam"))!.Folders);
    }

    [Fact]
    public async Task A_strange_or_missing_list_leaves_everything_as_it_is()
    {
        var a = Atlas("hello: world");
        await a.EnsureAsync(default);
        Assert.False(a.There);
        a = Atlas();
        await a.EnsureAsync(default);
        Assert.False(a.There);
        Assert.Empty(Directory.GetFiles(Path.Combine(_s.Root, "data"), "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Known_folders_come_first_and_saves_from_another_pc_hold_no_programs()
    {
        var a = Atlas(Manifest + "\n" + string.Concat(Enumerable.Range(0, 1000).Select(i => $"Game {i}:\n  files:\n    <home>/g{i}:\n      tags:\n        - save\n")));
        await a.EnsureAsync(default);
        var db = new Database(Path.Combine(_s.Root, "s.db"));
        var saves = new GameSaves(db, _s.Paths, Path.Combine(_s.Root, "backups"), new NullLog(), a);
        var slots = _s.Dir("Users", "me", "AppData", "Local", "Studio", "Full", "Slots");
        var byName = _s.Dir("Users", "me", "Documents", "Users");
        var g = G("Users");
        Assert.Equal([slots, byName], saves.Suggest(g));
        g.Id = 1;
        Database.Exec(db.Open(), "INSERT INTO games(id, platform, platform_id, title, launch, added_utc) VALUES(1,'Manual','x','Users','{}','2026-01-01')");
        saves.SetFolder(1, new SaveFolder(slots, false));
        _s.File("old", "Users", "me", "AppData", "Local", "Studio", "Full", "Slots", "a.sav");
        string Zip(string n, string entry) { var p = _s.File("", n); File.Delete(p); using var z = ZipFile.Open(p, ZipArchiveMode.Create); using var w = new StreamWriter(z.CreateEntry(entry).Open()); w.Write("new"); return p; }
        Assert.Throws<IOException>(() => saves.Restore(1, saves.Adopt(1, Zip("bad.zip", "a.exe"), new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), true)));
        saves.Restore(1, saves.Adopt(1, Zip("good.zip", "a.sav"), new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc), true));
        Assert.Equal("new", File.ReadAllText(Path.Combine(slots, "a.sav")));
    }

    // ---------- copies that go online ----------

    [Fact]
    public void Copies_are_kept_apart_by_pc_and_found_on_the_other_one()
    {
        var cloud = _s.Dir("OneDrive");
        var (one, two) = (new SaveCloud(() => cloud, "DESK/TOP", new NullLog()), new SaveCloud(() => cloud, "LAPTOP", new NullLog()));
        var g = G("Ori: Will?");
        for (var i = 0; i < SaveCloud.Keep + 2; i++) one.Copy(g, new SaveBackup(_s.File("zip" + i, "b", i + ".zip"), new DateTime(2026, 12, 1, 10, i, 0, DateTimeKind.Utc), 4, true));
        one.Copy(g, new SaveBackup(_s.File("mine", "b", "m.zip"), new DateTime(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc), 4, false));
        Assert.Empty(one.NotHere(g, [.. one.List(g).Select(x => new SaveBackup("", x.CreatedUtc, 1, true))]));
        one.Copy(g, new SaveBackup(_s.File("big", "b", "big.zip"), DateTime.UtcNow, SaveCloud.TooLarge + 1, true));
        var l = two.NotHere(g, []);
        Assert.Equal((SaveCloud.Keep + 1, "DESK TOP", true, false), (l.Count, l[0].Pc, l[0].Automatic, l[^1].Automatic));
        Assert.Equal("zip6", File.ReadAllText(l[0].Path));
        Assert.EndsWith(Path.Combine("SleekHub saves", "Ori Will"), Path.GetDirectoryName(l[0].Path));
        Assert.Empty(new SaveCloud(() => null, "A", new NullLog()).List(g));
        Assert.Throws<IOException>(() => new SaveCloud(() => Path.Combine(_s.Root, "unplugged"), "A", new NullLog()).Copy(g, new SaveBackup(l[0].Path, DateTime.UtcNow, 1, true)));
        Assert.False(Directory.Exists(Path.Combine(_s.Root, "unplugged")));
        var backups = _s.Dir("SleekHub", "save-backups");
        Assert.NotNull(SaveCloud.Problem(backups, backups));
        Assert.NotNull(SaveCloud.Problem(_s.Dir("SleekHub"), backups));
        Assert.Null(SaveCloud.Problem(cloud, backups));
    }

    [Fact]
    public void Folders_of_online_drives_are_found()
    {
        var one = _s.Dir("OneDrive");
        var google = _s.Dir("G", "Meine Ablage");
        var box = _s.Dir("Box");
        _s.File($$"""{"personal":{"path":{{System.Text.Json.JsonSerializer.Serialize(box)}}},"x":1}""", "Users", "me", "AppData", "Local", "Dropbox", "info.json");
        Assert.Equal([("OneDrive", one), ("Google Drive", google), ("Dropbox", box)], SaveCloud.Find(_s.Paths, [one, one + "/", null], [Path.Combine(_s.Root, "G")]).Select(x => (x.Name, x.Path)));
    }

    // ---------- updating programs ----------

    [Fact]
    public void Reads_wingets_table()
    {
        const string t = "   - \r   \\ \r\r\n" +
            "Name                                   Id                              Version      Available\r\n" +
            "---------------------------------------------------------------------------------------------\r\n" +
            "Mozilla Firefox (x64 de)               Mozilla.Firefox                 133.0        134.0.1\r\n" +
            "7-Zip 23.01 (x64)                      7zip.7zip                       23.01        24.09\r\n" +
            "Some very long program name that goes… SomeCompany.AVeryLongProgramNa… 1.0          2.0\r\n" +
            "Two with the same beginning            Twins.Program…                  1.0          2.0\r\n" +
            "NVIDIA GeForce Experience              Nvidia.GeForceExperience        3.1          3.2\r\n" +
            "Malwarebytes version 5                 Malwarebytes.Malwarebytes       5.1          5.2\r\n" +
            "7 upgrades available.\r\n" +
            "1 package(s) have pins that prevent upgrade. Use the 'winget pin' command to view and edit pins. Using --include-pinned\r\n";
        var l = AppUpdates.Parse(t, ["SomeCompany.AVeryLongProgramName", "Twins.ProgramA", "Twins.ProgramB"]);
        Assert.Equal([("7-Zip 23.01 (x64)", "7zip.7zip", "23.01", "24.09"), ("Mozilla Firefox (x64 de)", "Mozilla.Firefox", "133.0", "134.0.1"), ("Some very long program name that goes", "SomeCompany.AVeryLongProgramName", "1.0", "2.0")], l.Where(u => u.LeftOut is null).Select(u => (u.Name, u.Id, u.Now, u.New)));
        Assert.Equal(["Malwarebytes.Malwarebytes", "Nvidia.GeForceExperience"], l.Where(u => u.LeftOut is not null).Select(u => u.Id));
        Assert.Empty(AppUpdates.Parse("Es wurde kein installiertes Paket gefunden, das den Eingabekriterien entspricht.", []));
    }

    [Fact]
    public void Reads_wide_signs_in_the_table()
    {
        const string t = "名称          ID                   版本   可用\n----------------------------------------\n腾讯视频 播放 Tencent.TencentVideo 11.1   11.2\n";
        Assert.Equal(("腾讯视频 播放", "Tencent.TencentVideo", "11.1", "11.2"), AppUpdates.Parse(t, []) is [var u] ? (u.Name, u.Id, u.Now, u.New) : default);
    }

    [Fact]
    public void Ids_cannot_become_switches_and_hardware_is_left_alone()
    {
        foreach (var bad in new[] { "--all", "a", "a b.c", "a.b --force", "", "a.b\"" }) Assert.Throws<ArgumentException>(() => AppUpdates.UpdateArgs(bad));
        Assert.Contains("Notepad++.Notepad++", AppUpdates.UpdateArgs("Notepad++.Notepad++"));
        Assert.Equal(["A.B"], AppUpdates.Ids("""{"Sources":[{"Packages":[{"PackageIdentifier":"A.B"},{"PackageIdentifier":"--x"}]},1]}"""));
        Assert.Empty(AppUpdates.Ids("nope"));
        foreach (var (id, name) in new[] { ("Intel.IntelDriverAndSupportAssistant", "Intel"), ("X.Y", "Some Audio Driver 3"), ("AMD.RyzenMaster", "x"), ("X.Z", "Good Antivirus"), ("Microsoft.Edge", "Edge"), ("UhmRaf.SleekHub", "SleekHub") }) Assert.NotNull(AppUpdates.WhyNot(id, name));
        foreach (var id in new[] { "Discord.Discord", "Valve.Steam", "Microsoft.VisualStudioCode", "Git.Git", "Microsoft.DotNet.DesktopRuntime.8" }) Assert.Null(AppUpdates.WhyNot(id, id));
        Assert.Null(AppUpdates.Failure(0));
        Assert.Contains("open", AppUpdates.Failure(unchecked((int)0x8A150101)));
        Assert.Contains("3EC", AppUpdates.Failure(1004));
    }

    // ---------- the same settings ----------

    [Fact]
    public void Carries_only_settings_that_the_other_pack_knows()
    {
        var a = _s.Dir("a"); var b = _s.Dir("b");
        _s.File("version:4189\nfov:0.5\nguiScale:3\nrenderDistance:24\nkey_key.forward:key.keyboard.up\nkey_key.jei.show:key.keyboard.r\nkey_key.modx:menu:key.keyboard.k\nsoundCategory_master:0.3\nlang:de_de\nmodOnly:1\nresourcePacks:[\"x\"]\ngraphicsMode:1\n", "a", "options.txt");
        _s.File("version:3465\r\nfov:0.0\r\nguiScale:0\r\nkey_key.forward:key.keyboard.w\r\nkey_key.modx:menu:key.keyboard.m\r\nsoundCategory_master:1.0\r\nlang:en_us\r\nresourcePacks:[]\r\ngraphicsMode:\"fancy\"\r\nother:9\r\n", "b", "options.txt");
        _s.Bytes(new NbtWriter().CompoundList("servers", 3).String("name", "One").String("ip", "one.example").Byte("acceptTextures", 1).End().String("name", "Two").String("ip", "TWO.example").End().String("name", "Bad").String("ip", "--dir").End().Done(), "a", "servers.dat");
        _s.Bytes(new NbtWriter().CompoundList("servers", 1).String("name", "My two").String("ip", "two.example").End().Done(), "b", "servers.dat");
        var same = new SameSettings(Path.Combine(_s.Root, "backups"));
        MinecraftTargetDir A = new(a, "Fabric"), B = new(b, "Fabric");

        Assert.Equal(["key_key.forward", "key_key.modx:menu"], SameSettings.Plan(A, B, SettingPart.Keys).Lines.Keys.Order());
        var p = SameSettings.Plan(A, B, SettingPart.All);
        Assert.Equal(["fov", "guiScale", "key_key.forward", "key_key.modx:menu", "lang", "soundCategory_master"], p.Lines.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("one.example", Assert.Single(p.Servers)["ip"]);

        var before = File.ReadAllText(Path.Combine(b, "options.txt"));
        var undo = same.Apply(p);
        Assert.Equal("version:3465\r\nfov:0.5\r\nguiScale:3\r\nkey_key.forward:key.keyboard.up\r\nkey_key.modx:menu:key.keyboard.k\r\nsoundCategory_master:0.3\r\nlang:de_de\r\nresourcePacks:[]\r\ngraphicsMode:\"fancy\"\r\nother:9\r\n", File.ReadAllText(Path.Combine(b, "options.txt")));
        Assert.Equal(["My two", "One"], PrismService.ReadGameDir(b).Servers.Select(x => x.Name));
        Assert.Equal(0, SameSettings.Plan(A, B, SettingPart.All).Count);
        SameSettings.PutBack(undo);
        Assert.Equal(before, File.ReadAllText(Path.Combine(b, "options.txt")));
        Assert.Single(PrismService.ReadGameDir(b).Servers);
        Assert.Equal(0, SameSettings.Plan(A, A, SettingPart.All).Count);
    }

    [Fact]
    public void After_playing_only_what_changed_goes_on()
    {
        _s.File("fov:0.5\nguiScale:3\n", "a", "options.txt");
        _s.File("fov:0.0\nguiScale:0\n", "b", "options.txt");
        var before = SameSettings.Look(Path.Combine(_s.Root, "a"));
        MinecraftTargetDir A = new(Path.Combine(_s.Root, "a"), "Fabric"), B = new(Path.Combine(_s.Root, "b"), "Fabric");
        Assert.Equal(0, SameSettings.Plan(A, B, SettingPart.All, before).Count);
        _s.File("fov:0.5\nguiScale:2\n", "a", "options.txt");
        _s.Bytes(new NbtWriter().CompoundList("servers", 1).String("name", "One").String("ip", "one.example").End().Done(), "a", "servers.dat");
        var p = SameSettings.Plan(A, B, SettingPart.All, before);
        Assert.Equal(("guiScale", "2"), Assert.Single(p.Lines) is var l ? (l.Key, l.Value) : default);
        Assert.Single(p.Servers);
        Assert.Null(SameSettings.Look(Path.Combine(_s.Root, "never")));
    }

    [Fact]
    public void Old_number_keys_and_forge_modifiers_do_not_mix()
    {
        _s.File("key_key.jump:57\nkey_key.sneak:42\n", "old", "options.txt");
        _s.File("key_key.jump:key.keyboard.space:CONTROL\nkey_key.sneak:key.keyboard.c:NONE\n", "forge", "options.txt");
        _s.File("key_key.jump:key.keyboard.x\nkey_key.sneak:key.keyboard.y\n", "fabric", "options.txt");
        string D(string n) => Path.Combine(_s.Root, n);
        Assert.Empty(SameSettings.Plan(new(D("old"), "Forge"), new(D("forge"), "Forge"), SettingPart.All).Lines);
        Assert.Equal([("key_key.sneak", "key.keyboard.c")], SameSettings.Plan(new(D("forge"), "Forge"), new(D("fabric"), "Fabric"), SettingPart.All).Lines.Select(x => (x.Key, x.Value)));
        Assert.Equal(2, SameSettings.Plan(new(D("fabric"), "Fabric"), new(D("forge"), "NeoForge"), SettingPart.All).Lines.Count);
        Assert.Empty(SameSettings.Plan(new(D("fabric"), "Fabric"), new(_s.Dir("never played"), "Fabric"), SettingPart.All).Lines);
    }

    [Fact]
    public void Nbt_comes_out_as_it_went_in()
    {
        var b = new NbtWriter().String("s", "ä§").Int("i", -5).Byte("b", 255).Long("l", long.MinValue).CompoundList("c", 1).Int("x", 1).End().CompoundList("none", 0).Compound("d").End().Done();
        var again = Nbt.Write(Nbt.Parse(b));
        Assert.Equal(Nbt.Write(Nbt.Parse(again)), again);
        Assert.Equal(b.Length, again.Length);
    }
}
