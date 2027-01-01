using System.IO.Compression;
using System.Text.Json;
using SleekHub.Core.Data;
using SleekHub.Core.Games;
using SleekHub.Core.Minecraft;
using SleekHub.Core.Mods;
using SleekHub.Core.Monitoring;

namespace SleekHub.Core.Tests;

/// <summary>What is new in 0.21.0.</summary>
public sealed class TwentyOneNewTests : IDisposable
{
    private readonly Sandbox _s = new();
    public void Dispose() => _s.Dispose();
    private string Root => Path.Combine(_s.Root, "b");
    private string Pack(string n = "mc") => Path.Combine(_s.Root, n);
    private ModManager Mods() => new([], new HttpClient(new FakeWeb()), Root, new NullLog());

    /// <summary>An update as it is on the disk: the old file kept, the new one in place.</summary>
    private UpdateBatch Update(string id, string pack, params (string Old, string New)[] mods)
    {
        var l = mods.Select((m, i) =>
        {
            var kept = _s.File("old " + m.Old, "b", id, $"{i:000}-{m.Old}");
            var was = Path.Combine(Pack(pack), "mods", m.Old);
            if (File.Exists(was)) File.Delete(was);
            return new BackupEntry(was, kept, _s.File("new " + m.New, pack, "mods", m.New), m.Old, "1", "2");
        }).ToList();
        var b = new UpdateBatch(id, DateTime.UtcNow, Pack(pack), l);
        _s.File(JsonSerializer.Serialize(b), "b", id, "batch.json");
        return b;
    }

    [Fact]
    public void Undoes_one_mod_and_keeps_the_rest_of_the_update()
    {
        var mm = Mods();
        Update("20270101-100000-000", "mc", ("a-1.jar", "a-2.jar"), ("b-1.jar", "b-2.jar"));
        var b = mm.LastBatch(Pack())!;
        // Turned off since, because it was suspected. Undoing brings the old one back and leaves no second copy.
        File.Move(Path.Combine(Pack(), "mods", "a-2.jar"), Path.Combine(Pack(), "mods", "a-2.jar.disabled"));
        Assert.Empty(mm.RollBack(b, [b.Files[0]]));
        Assert.Equal(["a-1.jar", "b-2.jar"], Directory.GetFiles(Path.Combine(Pack(), "mods")).Select(Path.GetFileName).Order());
        Assert.Equal(["b-1.jar"], mm.LastBatch(Pack())!.Files.Select(f => f.Title));
    }

    [Fact]
    public void An_update_that_was_updated_again_waits_for_the_newer_one()
    {
        var mm = Mods();
        var first = Update("20270101-100000-000", "mc", ("a-1.jar", "a-2.jar"));
        var second = Update("20270102-100000-000", "mc", ("a-2.jar", "a-3.jar"));
        Update("20270103-100000-000", "other", ("a-2.jar", "a-3.jar"));
        Assert.Equal(second.Id, mm.Later(first, first.Files[0])!.Id);
        Assert.Null(mm.Later(second, second.Files[0]));
        Assert.Single(mm.RollBack(first));
        Assert.Equal(["a-3.jar"], Directory.GetFiles(Path.Combine(Pack(), "mods")).Select(Path.GetFileName));
        Assert.Empty(mm.RollBack(second));
        Assert.Empty(mm.RollBack(first));
        Assert.Equal(["a-1.jar"], Directory.GetFiles(Path.Combine(Pack(), "mods")).Select(Path.GetFileName));
        Assert.Equal([Pack("other")], mm.Batches().Select(b => b.GameDir));
    }

    [Fact]
    public void An_update_that_ran_well_is_no_suspect()
    {
        var mm = Mods();
        Update("20270101-100000-000", "mc", ("a-1.jar", "a-2.jar"));
        Assert.NotNull(mm.Suspect(Pack()));
        mm.RanWell(Pack());
        Assert.Null(mm.Suspect(Pack()));
        Assert.NotNull(mm.LastBatch(Pack()));
        Update("20270102-100000-000", "mc", ("b-1.jar", "b-2.jar"));
        Assert.Equal("20270102-100000-000", mm.Suspect(Pack())!.Id);
    }

    [Fact]
    public void A_crash_names_the_updated_mod_and_not_the_ones_it_only_lists()
    {
        void Jar(string file, string id)
        {
            var p = Path.Combine(Pack(), "mods", file);
            File.Delete(p);
            using var z = ZipFile.Open(p, ZipArchiveMode.Create);
            using var w = new StreamWriter(z.CreateEntry("fabric.mod.json").Open());
            w.Write($$"""{"id":"{{id}}","name":"{{id}}"}""");
        }
        var b = Update("20270101-100000-000", "mc", ("sodium-1.jar", "sodium-2.jar"), ("rei-1.jar", "rei-2.jar"), ("map-1.jar", "map-2.jar"));
        Jar("sodium-2.jar", "sodium"); Jar("rei-2.jar", "rei"); Jar("map-2.jar", "map");
        var since = DateTime.UtcNow.AddMinutes(-1);
        Assert.Empty(UpdateBlame.Named(b, since));
        _s.File("""
            ---- Minecraft Crash Report ----
            Description: Rendering the map of a level
            java.lang.NullPointerException: no
                at net.minecraft.class_1.handler$zza000$sodium$draw(class_1.java:512)
                at com.rei.Screen.open(Screen.java:1) ~[rei-2.jar%23212!/:2]
            -- System Details --
            Fabric Mods:
                map: Map 2
                sodium: Sodium 2
            """, "mc", "crash-reports", "crash-1.txt");
        Assert.Equal(["sodium-1.jar", "rei-1.jar"], UpdateBlame.Named(b, since).Select(x => x.Title));
        Assert.True(UpdateBlame.Names("Mixin apply for mod x failed map.mixins.json:Foo from mod map", "map-2.jar", ["map"]));
        Assert.False(UpdateBlame.Names("Exception while drawing a map", "map-2.jar", ["map"]));
    }

    // ---------- tuner ----------

    private static Dictionary<string, string> Options(string text) => text.Split('\n').Select(l => l.Split(':', 2)).ToDictionary(l => l[0], l => l[1]);

    [Fact]
    public void Tries_what_costs_the_least_first_and_writes_it_as_this_version_does()
    {
        var now = Options("renderDistance:20\nsimulationDistance:12\nentityShadows:true\nrenderClouds:\"true\"\nparticles:0\ngraphicsMode:1\nenableVsync:true\nmaxFps:120\ninactivityFpsLimit:\"afk\"\nfov:0.5");
        var steps = PackTune.Steps(now, new MemoryAdvice(2048, true, 6144, "why", true));
        Assert.Equal(["As it is now", $"{PackMemory.Gb(6144)} of memory", "Fewer effects", "A shorter view", "Both together"], steps.Select(s => s.Name));
        Assert.Equal([null, 6144, 6144, 6144, 6144], steps.Select(s => s.MemoryMb));
        Assert.Equal(("\"false\"", "0", "false", "1"), (steps[2].Lines["renderClouds"], steps[2].Lines["graphicsMode"], steps[2].Lines["entityShadows"], steps[2].Lines["particles"]));
        Assert.Equal(("13", "8"), (steps[3].Lines["renderDistance"], steps[3].Lines["simulationDistance"]));
        var before = PackTune.Touched(now, steps);
        Assert.DoesNotContain("fov", before.Keys);
        var first = PackTune.Lines(before, steps[0], true);
        Assert.Equal(("false", "260", "\"minimized\"", "20"), (first["enableVsync"], first["maxFps"], first["inactivityFpsLimit"], first["renderDistance"]));
        // What is kept in the end has the user's own limit again.
        var kept = PackTune.Lines(before, steps[4], false);
        Assert.Equal(("true", "120", "13", "false"), (kept["enableVsync"], kept["maxFps"], kept["renderDistance"], kept["entityShadows"]));
        // Nothing left to lower, and an older version with other names.
        Assert.Single(PackTune.Steps(Options("renderDistance:8\nentityShadows:false\nrenderClouds:false\nparticles:2"), null));
        Assert.Equal("false", PackTune.Steps(Options("renderClouds:fast\nfancyGraphics:true"), null)[1].Lines["renderClouds"]);
    }

    [Fact]
    public void Picks_the_first_that_is_fast_enough_and_nothing_without_a_real_difference()
    {
        Assert.Null(PackTune.Best([new(0, 80, 60), new(1, 120, 100)], 60));
        Assert.Equal(1, PackTune.Best([new(0, 40, 30), new(1, 70, 55), new(2, 140, 90)], 60)!.Step);
        Assert.Equal(2, PackTune.Best([new(0, 70, 20), new(1, 71, 30), new(2, 90, 62)], 60)!.Step); // enough on average, but it stutters
        Assert.Equal(1, PackTune.Best([new(0, 30, 20), new(1, 44, 30), new(2, 45, 30)], 60)!.Step);
        Assert.Null(PackTune.Best([new(0, 30, 20), new(1, 31, 20)], 60));
        Assert.Null(PackTune.Best([], 60));
    }

    [Fact]
    public void Puts_back_only_what_it_changed_also_after_a_restart()
    {
        var o = _s.File("version:3955\r\nrenderDistance:20\r\nmaxFps:120\r\nfov:0.0\r\n", "mc", "options.txt");
        var cfg = _s.File("[General]\nname=X\nMaxMemAlloc=2048\n", "inst", "instance.cfg");
        var db = new Database(Path.Combine(_s.Root, "x.db"));
        var mem = PackMemory.Set(Path.GetDirectoryName(cfg)!, 6144);
        PackTune.Save(db, new TuneDebt(7, Pack(), Path.GetDirectoryName(cfg), new Dictionary<string, string> { ["renderDistance"] = "20", ["maxFps"] = "120" }, mem));
        // The game wrote its file again, with something the user changed in it.
        File.WriteAllText(o, "version:3955\r\nrenderDistance:13\r\nmaxFps:260\r\nfov:0.5\r\n");
        var d = PackTune.Load(db)!;
        PackTune.Settle(d);
        Assert.Equal("version:3955\r\nrenderDistance:20\r\nmaxFps:120\r\nfov:0.5\r\n", File.ReadAllText(o));
        Assert.Equal("[General]\nname=X\nMaxMemAlloc=2048\n", File.ReadAllText(cfg));
        PackTune.Save(db, null);
        Assert.Null(PackTune.Load(db));
    }

    [Fact]
    public void Knows_when_the_player_stands_in_a_world()
    {
        var since = DateTime.UtcNow.AddMinutes(-1);
        Assert.False(PackTune.InWorld(Pack(), since));
        var f = _s.File("[12:00:00] [Render thread/INFO]: Sound engine started\n", "mc", "logs", "latest.log");
        Assert.False(PackTune.InWorld(Pack(), since));
        File.AppendAllText(f, "[12:00:30] [Server thread/INFO]: Steve[local:E:1] logged in with entity id 231 at (1.0, 64.0, 2.0)\n");
        Assert.True(PackTune.InWorld(Pack(), since));
        Assert.False(PackTune.InWorld(Pack(), DateTime.UtcNow.AddMinutes(1)));
    }

    // ---------- why a game runs worse ----------

    [Fact]
    public void Puts_the_likely_reasons_first_and_leaves_out_what_came_before()
    {
        var good = new DateTime(2027, 1, 10, 0, 0, 0, DateTimeKind.Local);
        DateTime At(int day) => new DateTime(2027, 1, day, 12, 0, 0, DateTimeKind.Local).ToUniversalTime();
        var r = WorseCheck.Explain(new WorseInput
        {
            Facts = [new(At(12), PcKind.Program, "Notepad++", "Installed", false), new(At(13), PcKind.Program, "MSI Afterburner 4.6", "Installed", false), new(At(11), PcKind.Driver, "NVIDIA GeForce RTX 4070", "Changed from version 1 to 2", false),
                new(At(14), PcKind.Windows, "Security Intelligence Update for Microsoft Defender Antivirus - KB2267602", "Installed by Windows Update", false), new(At(14), PcKind.Windows, "2027-01 Cumulative Update (KB5050000)", "Installed by Windows Update", false),
                new(At(9), PcKind.Program, "OBS Studio", "Installed", false), new(At(12), PcKind.Startup, "Spotify", "Starts with Windows now", false), new(At(12), PcKind.Startup, "Teams", "No longer starts with Windows", true)],
            Updated = [new(At(12), ["Sodium", "Iris"]), new(At(8), ["Lithium"])], Added = [(At(13), "Distant Horizons")], GameUpdated = At(12), Minecraft = true,
        }, good);
        Assert.Equal(["2 mods were updated", "The graphics driver changed"], r.Take(2).Select(x => x.Title));
        Assert.Equal(["2027-01 Cumulative Update (KB5050000)", "Distant Horizons was added", "MSI Afterburner 4.6", "Spotify"], r.Skip(2).Take(4).Select(x => x.Title).Order());
        Assert.Equal("Notepad++", r[^1].Title);
        Assert.Equal([2, 2, 1, 1, 1, 1, 0], r.Select(x => x.Weight));
        Assert.Equal(WorseFix.UndoMods, r[0].Fix);
        Assert.Contains(WorseCheck.Explain(new WorseInput { GameUpdated = At(12) }, good), x => x.Fix == WorseFix.News);
        Assert.Empty(WorseCheck.Explain(new WorseInput { GameUpdated = At(3) }, good));
    }

    [Fact]
    public void Finds_where_the_pictures_per_second_went_down()
    {
        FpsTest T(int day, double fps) => new(day, new DateTime(2027, 1, day, 0, 0, 0, DateTimeKind.Utc), "X", "", fps, fps / 2, 60);
        Assert.Null(WorseCheck.Drop([T(1, 60), T(2, 61), T(3, 60)]));
        Assert.Null(WorseCheck.Drop([T(1, 60)]));
        var d = WorseCheck.Drop([T(5, 61), T(1, 120), T(3, 60), T(2, 119)])!.Value;
        Assert.Equal((2L, 3L), (d.Good.Id, d.Bad.Id));
    }
}
