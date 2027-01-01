using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SleekHub.App.Controls;
using SleekHub.App.Services;
using SleekHub.Core;
using SleekHub.Core.Games;
using SleekHub.Core.Minecraft;
using SleekHub.Core.Mods;
using SleekHub.Core.Monitoring;
using SleekHub.Platform;

namespace SleekHub.App.ViewModels;

public sealed record ToolCard(string Title, string Text, string Icon, string Words, IRelayCommand Open);
public sealed record ToolGroup(string Name, IReadOnlyList<ToolCard> Cards);

/// <summary>Everything that does not belong to one game or one Windows setting, on one page.</summary>
public sealed partial class ToolsViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Tools";
    public override string Section => "Tools";
    public IReadOnlyList<ToolGroup> Groups { get; } = All(shell);
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Shown))] public partial string Search { get; set; } = "";
    /// <summary>Only the tools whose name, text or keywords have every word that was typed, in English or the chosen language.</summary>
    public IReadOnlyList<ToolGroup> Shown => Search.Split(' ', StringSplitOptions.RemoveEmptyEntries) is not { Length: > 0 } w ? Groups
        : [.. Groups.Select(g => g with { Cards = [.. g.Cards.Where(c => $"{c.Title} {c.Text} {c.Words} {Words.Say(c.Title)} {Words.Say(c.Text)}" is var t && w.All(x => t.Contains(x, StringComparison.CurrentCultureIgnoreCase)))] }).Where(g => g.Cards.Count > 0)];

    public static IReadOnlyList<ToolGroup> All(ShellViewModel shell)
    {
        ToolCard Card(string title, string text, string icon, string words, Func<PageViewModel> page) => new(title, text, icon, words, new RelayCommand(() => shell.Open(page())));
        return
        [
            new("Games",
            [
                Card("Free games", "What Epic and Steam give away right now.", "gift", "epic steam giveaway deals", () => new FreeGamesViewModel(shell)),
                Card("Wishlist", "Watch prices on Steam and hear about sales.", "tag", "price sale steam want discount", () => new WishlistViewModel(shell)),
                Card("Game night", "Find the games you and your friends all own.", "users", "friends together common owned multiplayer", () => new GameNightViewModel(shell)),
                Card("What to play tonight", "Say how much time you have and get three picks.", "dices", "tonight pick random choose suggestion time bored", () => new TonightViewModel(shell)),
                Card("Why did it crash?", "What went wrong in plain words, and what to try.", "file-warning", "crash error closed froze fix log problem", () => new CrashesViewModel(shell)),
                Card("Why does a game run worse?", "What changed since it ran well, the likeliest first.", "scale", "slower fps drop lag stutter since update worse low frames", () => new WorseViewModel(shell)),
                Card("Why won't it start?", "Finds missing files and packages when a game does not open.", "circle-x", "start open launch missing dll visual c++ vcredist directx runtime blocked not opening", () => new StartCheckViewModel(shell)),
                Card("Game sessions", "Open a game, your voice chat and music with one button.", "circle-play", "session preset routine discord spotify volume start together", () => new SetupsViewModel(shell)),
                Card("Backlog planner", "See how long your unfinished games take, and pick one.", "hourglass", "backlog finish how long to beat hltb unfinished plan", () => new PlannerViewModel(shell)),
                Card("Friend challenge", "Compare your month with friends by swapping a small file.", "medal", "compare friends month playtime achievements versus compete", () => new ChallengeViewModel(shell)),
                Card("Achievements", "What you have on Steam and what is left.", "medal", "steam achievements trophies complete 100 percent", () => new AchievementsViewModel(shell)),
                Card("Soundboard", "Play sounds with a key, also through a virtual cable.", "music", "sounds soundboard discord voice chat meme audio", () => new SoundboardViewModel(shell)),
                Card("Counter-Strike", "Crosshairs, practice setups, settings and demos.", "crosshair", "cs2 csgo cs go crosshair demo practice config launch options", () => new CounterStrikeViewModel(shell)),
                Card("Clip recorder", "Save the last seconds of your game with one key.", "circle-dot", "record replay instant clip shadowplay capture microphone sound", () => new RecorderViewModel(shell)),
                Card("Overlay", "Time, clock and temperatures in a corner of your game.", "app-window", "overlay hud osd cpu gpu temperature clock ingame", () => new OverlayViewModel(shell)),
                Card("Clips", "Sort recordings by game, cut them and shrink them to fit Discord.", "clapperboard", "video trim shrink discord recording record", () => new ClipsViewModel(shell)),
                Card("Your month", "What you played this month, next to the one before.", "calendar-days", "month recap review stats monthly", () => new MonthViewModel(shell)),
                Card("Your year", "Most played games, longest session and best month.", "trophy", "review recap wrapped stats", () => new YearViewModel(shell)),
                Card("Update night", "Open your launchers at a set time so games update.", "calendar-clock", "updates schedule steam launchers", () => new UpdateNightViewModel(shell)),
                Card("Screenshots", "Every screenshot from every game in one place.", "image", "screenshots gallery pictures capture favourites", () => new PicturesViewModel(shell)),
                Card("Play limits", "Choose how long you want to play each week.", "clock", "limit goal time budget hours week", () => new PlayLimitsViewModel(shell)),
                Card("Mouse sensitivity", "Keep the same aim when you change games.", "move-horizontal", "sens dpi convert aim cm 360 valorant cs2 apex overwatch fortnite", () => new SensitivityViewModel(shell)),
                Card("Teams and tournaments", "Mix fair teams or run a small knockout cup.", "trophy", "random team bracket tournament players shuffle", () => new TeamsViewModel(shell)),
                Card("Reaction test", "How fast do you click when it turns green?", "timer", "reflex speed milliseconds click", () => new ReactionViewModel(shell)),
                Card("Game news", "Updates and patch notes for the games you own.", "scroll-text", "news patch notes updates steam feed", () => new GameNewsViewModel(shell)),
            ]),
            new("Minecraft",
            [
                Card("Server maker", "Turn a modpack into a server for your friends.", "server", "host multiplayer minecraft hosting", () => new ServersViewModel(shell)),
                Card("World map", "See a world from above without opening the game.", "map", "minecraft world overview", () => new WorldMapViewModel(shell)),
                Card("Skins", "Keep your skins together and see them before you wear them.", "shirt", "minecraft skin character", () => new SkinsViewModel(shell)),
                Card("Pack memory", "See how much memory each modpack should have.", "memory-stick", "ram allocate minecraft prism java", () => new PackMemoryViewModel(shell)),
                Card("Play together", "Host your world for friends without port forwarding.", "users", "sleek host world friends invite essential multiplayer lan", () => new PlayTogetherViewModel(shell)),
                Card("Match a friend", "Compare your pack with a friend's and get what is missing.", "puzzle", "mods same compare sync friend modpack", () => new MatchPackViewModel(shell)),
                Card("Modpack health", "Missing mods, conflicts, old mods and memory in one check.", "heart", "modpack check fix broken missing conflict abandoned memory updates", () => new PackHealthViewModel(shell)),
                Card("Mod safety", "Finds mods that were changed or taken down by their site.", "shield-check", "virus malware safe security removed infected scan modrinth curseforge", () => new ModSafetyViewModel(shell)),
                Card("Modpack tuner", "Tries settings, counts the FPS and keeps the best.", "gauge", "fps performance memory ram faster optimize video settings benchmark", () => new PackTunerViewModel(shell)),
                Card("Find mods by feeling", "Type “scarier caves” and get mods that fit your version.", "sparkles", "search mod finder wish mood describe words suggestion recommend idea scary cozy pretty what mods should i get", () => new WishViewModel(shell)),
                Card("Undo mod updates", "Put old mod versions back, all of them or just one.", "undo-2", "rollback downgrade revert crash after update mod version old", () => new UndoUpdatesViewModel(shell)),
                Card("Same settings everywhere", "Keys, options and servers from one modpack in all the others.", "copy", "sync keybinds options.txt servers fov sensitivity same modpacks", () => new SameSettingsViewModel(shell)),
                Card("Shared modpack", "Change your pack, and friends are asked if they want the same.", "link", "sync modpack friends share update github dropbox", () => new SharedPackViewModel(shell)),
                Card("World time machine", "Look at old backups of a world on a map and go back to one.", "history", "world backup restore time machine undo griefed map", () => new WorldTimeViewModel(shell)),
                Card("Minecraft calculator", "Portal coordinates, stacks, levels, fuel and beacons.", "calculator", "nether portal coordinates xp experience stack shulker furnace beacon", () => new MinecraftSumsViewModel(shell)),
                Card("Key conflicts", "Find mods that fight over the same key.", "keyboard", "keybinds controls minecraft keys clash", () => new KeyConflictsViewModel(shell)),
                Card("What mod updates change", "Read what is new before you update.", "list-checks", "changelog mods updates release notes", () => new ModNewsViewModel(shell)),
            ]),
            new("Watching",
            [
                Card("Series", "Your shows on Netflix and other services in one list.", "clapperboard", "netflix tv shows movies watch list series disney prime", () => new SeriesViewModel(shell)),
            ]),
            new("Your PC",
            [
                Card("Turn off later", "Shut down or sleep after a time, a download or your game.", "power", "shutdown sleep timer download finish night", () => new TurnOffViewModel(shell)),
                Card("Why is it slow?", "Names the program that holds your PC up.", "gauge", "lag stutter freeze busy hang", () => new SlowViewModel(shell)),
                Card("Connection test", "Is it your Wi-Fi, your provider or the game?", "wifi", "ping internet lag loss jitter network", () => new ConnectionViewModel(shell)),
                Card("Before and after", "Measure your PC, optimize, and see what it really did.", "scale", "measure compare optimize benchmark", () => new MeasureViewModel(shell)),
                Card("What changed?", "See what was installed or updated since your PC ran well.", "history", "changes timeline installed updated driver new", () => new WhatChangedViewModel(shell)),
                Card("Test your gear", "Check keyboard, mouse and controller.", "keyboard", "keys mouse polling double click controller drift stick test", () => new InputTestViewModel(shell)),
                Card("Screen check", "Is your screen running as fast as it can?", "monitor", "hz refresh rate resolution hdr display 144", () => new ScreensViewModel(shell)),
                Card("Drive health", "How your drives are doing, and when they will be full.", "hard-drive", "disk ssd smart wear space forecast", () => new DriveHealthViewModel(shell)),
                Card("Storage advisor", "Big games you have not touched for months.", "archive", "space uninstall big games unused free disk full", () => new SpaceAdviceViewModel(shell)),
                Card("App volume", "How loud each program is, and should always be.", "volume-2", "volume mixer loud quiet sound per app game discord", () => new VolumesViewModel(shell)),
                Card("Update your apps", "One list of every program that has a newer version.", "circle-arrow-up", "winget update upgrade programs software all browser", () => new AppUpdatesViewModel(shell)),
                new("Saves in the cloud", "Copy save backups to your OneDrive, Google Drive or Dropbox.", "archive", "save backup cloud sync onedrive google drive dropbox other pc", new RelayCommand(() => shell.Navigate<SettingsViewModel>("Settings", s => s.Tab = "Library"))),
                Card("Move to a new PC", "Take your library, saves and modpacks along in one file.", "share-2", "new pc transfer migrate move backup export everything reinstall", () => new NewPcViewModel(shell)),
            ]),
        ];
    }
}

// ---------- why is it slow ----------

public sealed record SlowItem(string Title, string Text, int Weight, string? Button, IRelayCommand? Go)
{
    public string Label => Weight switch { 2 => "Very likely", 1 => "Probably part of it", _ => "Good to know" };
    public string Icon => Weight switch { 2 => "triangle-alert", 1 => "info", _ => "info" };
}

public sealed partial class SlowViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Why is it slow?";
    public override string Section { get; } = shell.Page?.Section ?? "Tools";
    [ObservableProperty] public partial bool Busy { get; private set; }
    [ObservableProperty] public partial double Percent { get; private set; }
    [ObservableProperty] public partial IReadOnlyList<SlowItem> Items { get; private set; } = [];
    [ObservableProperty] public partial string? Verdict { get; private set; }
    [ObservableProperty] public partial string? Numbers { get; private set; }
    [ObservableProperty] public partial bool Fine { get; private set; }
    private CancellationTokenSource _cts = new();
    public override void Enter() { if (Verdict is null) _ = Check(); }
    public override void Leave() => _cts.Cancel();

    [RelayCommand]
    private async Task Check()
    {
        if (Busy) return;
        (Busy, Percent, Fine, Verdict, Numbers, Items) = (true, 0, false, null, null, []);
        _cts = new();
        try
        {
            var games = S.Library.Running.SelectMany(r => r.Pids).ToHashSet();
            var progress = new Progress<double>(p => Percent = p);
            var drive = Path.GetPathRoot(S.Paths.WindowsDir)!;
            var i = await Task.Run(() => PcProbe.SlowAsync(S.Monitor, games, drive, progress, _cts.Token));
            var r = SlowCheck.Explain(i);
            Items = [.. r.Select(x => new SlowItem(x.Title, x.Text, x.Weight, x.Fix switch { SlowFix.BackgroundApps => "See background apps", SlowFix.Cleanup => "Clean up", SlowFix.PowerPlan => "Change the power plan", SlowFix.Monitor => "Open the monitor", _ => null },
                x.Fix switch
                {
                    SlowFix.BackgroundApps => new RelayCommand(() => Shell.Navigate<OptimizerViewModel>("Optimizer", o => o.Tab = "Background")), SlowFix.PowerPlan => new RelayCommand(() => Shell.Navigate<OptimizerViewModel>("Optimizer", o => o.Tab = "Gaming")),
                    SlowFix.Cleanup => new RelayCommand(() => Shell.Navigate("Cleanup")), SlowFix.Monitor => new RelayCommand(() => Shell.Navigate("Monitor")), _ => null,
                }))];
            Fine = r.All(x => x.Weight == 0);
            Verdict = Fine ? "Nothing is slowing your PC down right now" : r[0].Weight == 2 ? r[0].Title : "Nothing big, but this may play a part";
            static string P(string n, double? v) => v is { } x ? $"{n} {x:0}%" : $"{n} unknown";
            Numbers = $"Measured for 6 seconds:  {P("processor", i.Cpu)}  ·  {P("memory", i.Ram)}  ·  {P("disk", i.Disk)}  ·  {P("graphics card", i.Gpu)}" + (Fine ? ".  Run this while it feels slow, since it can only see what happens during those seconds." : ".");
        }
        catch (OperationCanceledException) { }
        finally { Busy = false; }
    }
}

// ---------- connection test ----------

public sealed partial class ConnectionViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Connection test";
    public override string Section { get; } = shell.Page?.Section ?? "Tools";
    private const int Rounds = 40;
    [ObservableProperty] public partial bool Busy { get; private set; }
    [ObservableProperty] public partial double Percent { get; private set; }
    [ObservableProperty] public partial string? Verdict { get; private set; }
    [ObservableProperty] public partial string? Text { get; private set; }
    [ObservableProperty] public partial string Rating { get; private set; } = "";
    [ObservableProperty] public partial string Icon { get; private set; } = "wifi";
    [ObservableProperty] public partial string HomePing { get; private set; } = "–";
    [ObservableProperty] public partial string HomeNote { get; private set; } = "";
    [ObservableProperty] public partial string WebPing { get; private set; } = "–";
    [ObservableProperty] public partial string WebNote { get; private set; } = "";
    [ObservableProperty] public partial string Lost { get; private set; } = "–";
    [ObservableProperty] public partial IReadOnlyList<ChartSeries> Series { get; private set; } = [];
    /// <summary>At least 20 ms, so a tiny wobble does not look like a mountain. Zero fits the chart to the data.</summary>
    [ObservableProperty] public partial double Top { get; private set; } = 20;
    [ObservableProperty] public partial double SecondsPerPoint { get; private set; } = 0.5;
    public Func<double, string> Ms { get; } = v => $"{v:0} ms";
    private CancellationTokenSource _cts = new();
    public override void Enter() { if (Verdict is null) _ = Run(); }
    public override void Leave() => _cts.Cancel();

    [RelayCommand]
    private async Task Run()
    {
        if (Busy) return;
        (Busy, Percent, Verdict, Text, Rating) = (true, 0, null, null, "");
        (HomePing, WebPing, Lost, HomeNote, WebNote) = ("–", "–", "–", "", "");
        _cts = new();
        try
        {
            var (router, wifi) = await Task.Run(PcProbe.Router);
            var web = new System.Net.IPAddress([1, 1, 1, 1]);
            var other = new System.Net.IPAddress([8, 8, 8, 8]);
            List<double?> home = [], net = [];
            for (var i = 0; i < Rounds; i++)
            {
                var wait = Task.Delay(300, _cts.Token);
                var a = router is null ? Task.FromResult<double?>(null) : PcProbe.PingAsync(router, _cts.Token);
                // Two well-known servers take turns, so one of them having a bad day does not decide the result.
                var b = PcProbe.PingAsync(i % 2 == 0 ? web : other, _cts.Token);
                await Task.WhenAll(a, b, wait);
                if (router is not null) home.Add(a.Result);
                net.Add(b.Result);
                Percent = 100.0 * (i + 1) / Rounds;
                Show(home, net, wifi);
            }
            var r = ConnectionCheck.Judge(home.Count > 0 ? PingStats.From(home) : null, PerServer(net), wifi);
            (Verdict, Text, Rating) = (r.Title, r.Text, r.Rating.ToString());
            Icon = r.Rating == ConnectionCheck.Rating.Good ? "circle-check" : "triangle-alert";
        }
        catch (OperationCanceledException) { }
        finally { Busy = false; }
    }

    /// <summary>The distance between the two servers is not jitter, so each is compared with itself.</summary>
    private static PingStats PerServer(List<double?> net)
    {
        var a = PingStats.From([.. net.Where((_, i) => i % 2 == 0)]);
        var b = PingStats.From([.. net.Where((_, i) => i % 2 == 1)]);
        if (b.Sent == 0 || b.Lost == b.Sent) return a.Lost == a.Sent ? PingStats.From(net) : a;
        if (a.Lost == a.Sent) return b;
        var best = a.Average <= b.Average ? a : b;
        return best with { Sent = net.Count, Lost = net.Count(x => x is null) };
    }

    private void Show(List<double?> home, List<double?> net, bool wifi)
    {
        var w = PerServer(net);
        WebPing = w.Lost == w.Sent ? "No answer" : $"{w.Average:0} ms";
        WebNote = w.Lost == w.Sent ? "" : $"Varies by {w.Jitter:0} ms, worst {w.Worst:0} ms";
        Lost = $"{w.LostPercent:0}%";
        if (home.Count > 0 && PingStats.From(home) is var h) (HomePing, HomeNote) = h.Lost == h.Sent ? ("No answer", "Many routers ignore this test") : (h.Average < 1 ? "Under 1 ms" : $"{h.Average:0} ms", $"{(wifi ? "Over Wi-Fi" : "By cable")}, varies by {h.Jitter:0} ms");
        else HomeNote = "No router found";
        Top = home.Concat(net).Max() > 20 ? 0 : 20;
        Series = home.Any(x => x is not null) ? [new ChartSeries("Internet", [.. net]), new ChartSeries("Your router", [.. home], "Series2")] : [new ChartSeries("Internet", [.. net])];
    }
}

// ---------- before and after ----------

public sealed record MeasureRow(SpeedMeasure M, string When, string Note, string Memory, string Cpu, string Processes, string Startup, IRelayCommand Remove);
public sealed record MeasureDelta(string Name, string Before, string After, string Change, bool Better, bool Worse);

public sealed record FpsRow(string Game, string Note, string Average, string Low, IRelayCommand Remove);
public sealed partial class MeasureViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Before and after";
    public override string Section { get; } = shell.Page?.Section ?? "Tools";
    [ObservableProperty] public partial bool Busy { get; private set; }
    [ObservableProperty] public partial double Percent { get; private set; }
    [ObservableProperty] public partial IReadOnlyList<MeasureRow> Rows { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<MeasureDelta> Deltas { get; private set; } = [];
    [ObservableProperty] public partial string? CompareText { get; private set; }
    [ObservableProperty] public partial string Note { get; set; } = "";
    private CancellationTokenSource _cts = new();
    public override void Enter() { S.FpsRun.Changed += ShowFps; Load(); ShowFps(); }
    public override void Leave() { S.FpsRun.Changed -= ShowFps; _cts.Cancel(); }

    // ---------- in a game ----------
    [ObservableProperty] public partial IReadOnlyList<FpsRow> Fps { get; private set; } = [];
    [ObservableProperty] public partial string FpsNote { get; set; } = "";
    [ObservableProperty] public partial bool Counting { get; private set; }
    [ObservableProperty] public partial string FpsStatus { get; private set; } = "";
    [ObservableProperty] public partial double FpsPercent { get; private set; }
    [ObservableProperty] public partial string? FpsVerdict { get; private set; }
    [ObservableProperty] public partial string FpsCompared { get; private set; } = "";
    /// <summary>Carries on when this page is left: the user has to go to the game for it.</summary>
    [RelayCommand] private void TestFps() { _ = S.FpsRun.StartAsync(FpsNote.Trim()); FpsNote = ""; }
    [RelayCommand] private void StopFps() => S.FpsRun.Stop();
    private void ShowFps()
    {
        (FpsStatus, FpsPercent) = (S.FpsRun.Status, S.FpsRun.Percent);
        if (Counting == S.FpsRun.Armed && Counting) return;
        Counting = S.FpsRun.Armed;
        var all = S.FpsTests.All();
        Fps = [.. all.Take(20).Select(t => new FpsRow(t.Game, string.Join("  ·  ", new[] { t.Note, $"{t.AtUtc.ToLocalTime():d MMM yyyy, HH:mm}" }.Where(x => x.Length > 0)), $"{t.Average:0} FPS", $"{t.Low:0} when slowest", new RelayCommand(() => { S.FpsTests.Remove(t.Id); ShowFps(); })))];
        FpsVerdict = null;
        if (all.Count == 0 || all.Skip(1).FirstOrDefault(t => t.Game == all[0].Game) is not { } a) return;
        var b = all[0];
        var d = b.Average - a.Average;
        FpsVerdict = FpsTest.Same(a.Average, b.Average) ? FpsTest.Same(a.Low, b.Low) ? "No real difference" : b.Low > a.Low ? "As fast as before, and it stutters less" : "As fast as before, but it stutters more"
            : d > 0 ? $"{d:0} FPS more than before" : $"{-d:0} FPS less than before";
        FpsCompared = $"{b.Game}: {a.Average:0} before, {b.Average:0} now. When slowest: {a.Low:0} before, {b.Low:0} now.";
    }

    [RelayCommand]
    private async Task Measure()
    {
        if (Busy) return;
        (Busy, Percent) = (true, 0);
        _cts = new();
        try
        {
            var progress = new Progress<double>(p => Percent = p);
            var m = await Task.Run(async () =>
            {
                using var live = S.Monitor.WatchClosely();
                var (mem, cpu, n) = await PcProbe.IdleAsync(S.Monitor, progress, _cts.Token);
                var start = 0;
                try { start = S.Startup.List().Count(e => e.EnabledInWindows); } catch (Exception e) when (SafeIo.IsExpected(e)) { S.Log.Error("Measuring", e); }
                return new SpeedMeasure(0, DateTime.UtcNow, "", mem, cpu, n, start, new DriveInfo(Path.GetPathRoot(S.Paths.WindowsDir)!).AvailableFreeSpace);
            });
            S.Measurements.Add(m with { Note = Note.Trim() is { Length: > 0 } t ? t : Rows.Count == 0 ? "Before" : "After" });
            Note = "";
            Load();
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (SafeIo.IsExpected(e)) { S.Toasts.Error("Measuring did not work", e); }
        finally { Busy = false; }
    }

    private void Load()
    {
        var all = S.Measurements.All();
        Rows = [.. all.Select(m => new MeasureRow(m, $"{m.AtUtc.ToLocalTime():d MMM yyyy, HH:mm}", m.Note, Format.Bytes(m.MemoryBytes), $"{m.CpuPercent:0.0}%", m.Processes.ToString(), m.StartupApps.ToString(), new RelayCommand(() => { S.Measurements.Remove(m.Id); Load(); })))];
        if (all.Count < 2) { Deltas = []; CompareText = null; return; }
        var (a, b) = (all[^1], all[0]);
        CompareText = $"From \"{a.Note}\" ({a.AtUtc.ToLocalTime():d MMM, HH:mm}) to \"{b.Note}\" ({b.AtUtc.ToLocalTime():d MMM, HH:mm})";
        // Small differences come and go by themselves, so they are not sold as a success.
        MeasureDelta D(string n, double x, double y, Func<double, string> f, double noise, bool moreIsBetter = false)
        {
            var d = y - x;
            var same = Math.Abs(d) < noise;
            return new(n, f(x), f(y), same ? "About the same" : $"{f(Math.Abs(d))} {(d < 0 ? "less" : "more")}", !same && d < 0 != moreIsBetter, !same && d < 0 == moreIsBetter);
        }
        Deltas =
        [
            D("Memory in use", a.MemoryBytes, b.MemoryBytes, Format.Bytes, 300e6), D("Processor while idle", a.CpuPercent, b.CpuPercent, v => $"{v:0.0}%", 1.0), D("Programs running", a.Processes, b.Processes, v => $"{v:0}", 5),
            D("Start with Windows", a.StartupApps, b.StartupApps, v => $"{v:0}", 0.5), D("Free space", a.FreeBytes, b.FreeBytes, Format.Bytes, 500e6, true),
        ];
    }
    [RelayCommand] private void Optimize() => Shell.Open(new QuickOptimizeViewModel(Shell));
}

// ---------- wishlist ----------

public sealed partial class WishItem(WishGame g, WishlistViewModel owner) : ObservableObject
{
    public WishGame Game => g;
    public string Title => g.Title;
    public string? Picture => g.Picture;
    public string Price => g.Price switch { null => "Price not checked yet", { Final: null } => "No price right now", { Final: 0 } => "Free", { Text: { } t } => t, _ => "" };
    public string? Old => g.Price is { Discount: > 0 } p ? p.OldText : null;
    public string? Discount => g.Price is { Discount: > 0 } p ? $"-{p.Discount}%" : null;
    public bool Hit => g.Hit;
    public string Goal => g.TargetCents is { } c ? $"Tell me at {c / 100m:0.00} or less" : "Tell me about any sale";
    [ObservableProperty] public partial bool Editing { get; set; }
    [ObservableProperty] public partial string Target { get; set; } = g.TargetCents is { } t ? $"{t / 100m:0.00}" : "";
    [RelayCommand] private void Edit() => Editing = !Editing;
    [RelayCommand] private void SaveTarget() => owner.SetTarget(this, Target);
    [RelayCommand] private void Open() => owner.Shell.Actions.Try(() => GameLauncher.OpenUri(g.Url), "The page did not open");
    [RelayCommand] private void Remove() => owner.Remove(this);
}
public sealed partial class StoreHitItem(StoreHit h, bool have, WishlistViewModel owner) : ObservableObject
{
    public StoreHit Hit => h;
    public string Title => h.Title;
    public string? Picture => h.Picture;
    public string Price => h.Price is { } p ? p.Discount > 0 ? $"{p.Text}, {p.Discount}% off" : p.Text ?? "" : "No price";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Verb))] public partial bool Have { get; set; } = have;
    public string Verb => Have ? "Added" : "Add";
    [RelayCommand] private void Add() { if (Have) return; Have = true; owner.Add(h); }
}

public sealed partial class WishlistViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Wishlist";
    public override string Section { get; } = shell.Page?.Section ?? "Tools";
    [ObservableProperty] public partial string Query { get; set; } = "";
    [ObservableProperty] public partial IReadOnlyList<StoreHitItem> Hits { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<WishItem> Items { get; private set; } = [];
    [ObservableProperty] public partial bool Busy { get; private set; }
    [ObservableProperty] public partial string? Problem { get; private set; }
    [ObservableProperty] public partial string? NoHits { get; private set; }
    [ObservableProperty] public partial bool Empty { get; private set; }
    [ObservableProperty] public partial string? Checked { get; private set; }
    public bool Remind { get => S.Settings.Current.NotifyWishlist; set { S.Settings.Update(x => x.NotifyWishlist = value); OnPropertyChanged(); } }
    private CancellationTokenSource _cts = new();
    public override void Enter() { _cts = new(); Load(); if (Items.Any(i => i.Game.CheckedUtc is null || DateTime.UtcNow - i.Game.CheckedUtc > TimeSpan.FromHours(2))) _ = Refresh(); }
    public override void Leave() => _cts.Cancel();

    private void Load()
    {
        Items = [.. S.Wishlist.All().OrderByDescending(g => g.Hit).ThenByDescending(g => g.OnSale).ThenBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase).Select(g => new WishItem(g, this))];
        Empty = Items.Count == 0;
        Checked = Items.Select(i => i.Game.CheckedUtc).OfType<DateTime>().ToList() is { Count: > 0 } l ? $"Prices from {Format.Ago(l.Min())}, for the Steam shop in {Region}" : null;
    }
    private static string Region { get { try { return new System.Globalization.RegionInfo(AppServices.Country).EnglishName; } catch (ArgumentException) { return AppServices.Country; } } }

    [RelayCommand]
    private async Task Search()
    {
        var q = Query.Trim();
        (Problem, NoHits) = (null, null);
        if (q.Length < 2) { Hits = []; return; }
        Busy = true;
        try
        {
            var have = Items.Select(i => i.Game.AppId).ToHashSet();
            Hits = [.. (await Wishlist.SearchAsync(S.Http, q, AppServices.Country, _cts.Token)).Take(8).Select(h => new StoreHitItem(h, have.Contains(h.AppId), this))];
            if (Hits.Count == 0) NoHits = $"Steam found nothing for \"{q}\".";
        }
        catch (OperationCanceledException) { }
        catch (ModException e) { Problem = e.Message; }
        finally { Busy = false; }
    }
    [RelayCommand] private void ClearSearch() => (Query, Hits, NoHits) = ("", [], null);
    public void Add(StoreHit h) { S.Wishlist.Add(h); Load(); }
    public void Remove(WishItem i)
    {
        S.Wishlist.Remove(i.Game.AppId);
        Load();
        S.Toasts.Show($"{i.Title} removed", null, ToastKind.Info, "Undo", () => { S.Wishlist.Add(new StoreHit(i.Game.AppId, i.Game.Title, i.Game.Picture, i.Game.Price)); if (i.Game.TargetCents is { } t) S.Wishlist.SetTarget(i.Game.AppId, t); Load(); });
    }
    public void SetTarget(WishItem i, string text)
    {
        var cents = Wishlist.ParseMoney(text);
        if (cents is null && text.Trim().Length > 0) { S.Toasts.Show("That is not a price", "Type a number, such as 14.99, or leave it empty to hear about any sale.", ToastKind.Error); return; }
        S.Wishlist.SetTarget(i.Game.AppId, cents);
        Load();
    }

    [RelayCommand]
    private async Task Refresh()
    {
        if (Busy || Items.Count == 0) return;
        (Busy, Problem) = (true, null);
        try { await UpdatePricesAsync(S, _cts.Token); Load(); }
        catch (OperationCanceledException) { }
        catch (ModException e) { Problem = e.Message; }
        finally { Busy = false; }
    }
    public static async Task UpdatePricesAsync(AppServices s, CancellationToken ct)
    {
        var prices = await Wishlist.PricesAsync(s.Http, [.. s.Wishlist.All().Select(g => g.AppId)], AppServices.Country, ct);
        foreach (var (id, p) in prices) s.Wishlist.SetPrice(id, p, DateTime.UtcNow);
    }
}

// ---------- pack memory ----------

public sealed partial class PackMemoryItem(PrismInstance x, MemoryAdvice a, string? icon, PackMemoryViewModel owner) : ObservableObject
{
    public PrismInstance Instance => x;
    public MemoryAdvice Advice => a;
    public string Name => x.Name;
    public string? Icon => icon;
    public string Text => a.Text;
    public string Now => a.CurrentMb is { } m ? PackMemory.Gb(m) + (a.Own ? "" : " (Prism's default)") : "Prism's default";
    public bool Change => a.ShouldChange;
    public string Verb => $"Set to {PackMemory.Gb(a.SuggestedMb)}";
    [ObservableProperty] public partial MemoryBefore? Before { get; set; }
    [RelayCommand] private Task Apply() => owner.ApplyAsync(this);
    [RelayCommand] private Task Undo() => owner.UndoAsync(this);
}
public sealed partial class PackMemoryViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Pack memory";
    public override string Section { get; } = shell.Page?.Section ?? "Tools";
    [ObservableProperty] public partial IReadOnlyList<PackMemoryItem> Items { get; private set; } = [];
    [ObservableProperty] public partial bool Busy { get; private set; } = true;
    [ObservableProperty] public partial string? Nothing { get; private set; }
    [ObservableProperty] public partial string Summary { get; private set; } = "";
    /// <summary>Kept until SleekHub closes, also when the page is left and opened again.</summary>
    private static readonly Dictionary<string, MemoryBefore> _before = new(StringComparer.OrdinalIgnoreCase);
    public override void Enter() => _ = LoadAsync();

    private async Task LoadAsync()
    {
        Busy = true;
        var ram = (long)(S.Monitor.Info?.RamTotal ?? 0);
        if (ram == 0) ram = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        var list = await Task.Run(() => S.Prism.FindInstalls().SelectMany(p => PrismService.ReadInstances(p).Select(x =>
        {
            var mods = SafeIo.Files(Path.Combine(x.GameDir, "mods"), "*.jar").Length;
            var (mb, own) = PackMemory.Read(p, x);
            return (x, PackMemory.Advise(mods, mb, own, ram));
        })).ToList());
        Items = [.. list.OrderByDescending(i => i.Item2.ShouldChange).ThenByDescending(i => i.x.LastLaunchUtc ?? DateTime.MinValue).Select(i => new PackMemoryItem(i.x, i.Item2, S.Library.Games.FirstOrDefault(g => g.Platform == GamePlatform.Prism && g.InstallDir is { } d && Path.GetFullPath(d).StartsWith(Path.GetFullPath(i.x.Dir), StringComparison.OrdinalIgnoreCase))?.Icon ?? i.x.IconPath, this) { Before = _before.GetValueOrDefault(i.x.Dir) })];
        Nothing = Items.Count == 0 ? "No Prism Launcher instances were found. The official launcher keeps this setting under Installations › Edit › More options." : null;
        Summary = $"This PC has {Format.Bytes(ram)}. These are rules of thumb: heavy shaders and big texture packs can want a little more.";
        Busy = false;
    }

    /// <summary>Prism keeps every setting in memory and would write its own copy back over ours.</summary>
    private bool PrismOpen() => PrismOpen(S);
    public static bool PrismOpen(AppServices s)
    {
        if (System.Diagnostics.Process.GetProcessesByName("prismlauncher").Concat(System.Diagnostics.Process.GetProcessesByName("MultiMC")).ToList() is not { Count: > 0 } l) return false;
        foreach (var p in l) p.Dispose();
        s.Toasts.Show("Close Prism Launcher first", "It would write its own copy of this setting back.", ToastKind.Error);
        return true;
    }
    public async Task ApplyAsync(PackMemoryItem i)
    {
        if (PrismOpen()) return;
        if (!await S.Dialogs.ConfirmAsync($"Give {i.Name} {PackMemory.Gb(i.Advice.SuggestedMb)}?", $"It uses {i.Now} now.", "Change it", note: "This changes the memory setting in Prism's own file for this instance. Put back restores the old value as long as SleekHub stays open. You can always change it in Prism under Edit › Settings › Java.")) return;
        Shell.Actions.Try(() => { _before.TryAdd(i.Instance.Dir, PackMemory.Set(i.Instance.Dir, i.Advice.SuggestedMb)); S.Log.Info($"Memory of {i.Name} set to {i.Advice.SuggestedMb} MB (was {i.Now})"); }, "The setting was not changed");
        await LoadAsync();
    }
    public async Task UndoAsync(PackMemoryItem i)
    {
        if (i.Before is not { } b || PrismOpen()) return;
        Shell.Actions.Try(() => { PackMemory.Restore(i.Instance.Dir, b); _before.Remove(i.Instance.Dir); }, "The setting was not put back");
        await LoadAsync();
    }
}
