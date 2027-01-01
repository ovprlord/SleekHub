using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using SleekHub.App.Controls;
using SleekHub.App.Services;
using SleekHub.Core;
using SleekHub.Core.Games;
using SleekHub.Core.Minecraft;
using SleekHub.Core.Mods;
using SleekHub.Platform;

namespace SleekHub.App.ViewModels;

// ---------- what to play tonight ----------

public sealed record TonightItem(string Title, string? Cover, string? Icon, string Why, string Played, IRelayCommand Play, IRelayCommand Open, IRelayCommand Skip);
public sealed partial class TonightViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "What to play tonight";
    public override string Section { get; } = shell.Page?.Section ?? "Tools";
    private readonly HashSet<long> _skip = [];
    private readonly Dictionary<long, double> _chance = [];
    private IReadOnlyList<TonightPick> _shown = [];
    [ObservableProperty] public partial int Minutes { get; set; } = 60;
    [ObservableProperty] public partial IReadOnlyList<TonightItem> Picks { get; private set; } = [];
    [ObservableProperty] public partial bool Nothing { get; private set; }
    partial void OnMinutesChanged(int value) => Show();
    public override void Enter() => Show();

    private void Show()
    {
        var sessions = S.Games.SessionsSince(DateTime.UtcNow.AddYears(-2));
        _shown = Tonight.Pick(S.Library.Games, sessions, S.Backlog.All(), Minutes, DateTime.UtcNow, _skip, id => _chance.TryGetValue(id, out var c) ? c : _chance[id] = Random.Shared.NextDouble());
        Picks = [.. _shown.Select(p => p.Game is var g ? new TonightItem(g.Title, g.EffectiveCover, g.Icon, p.Why, g.Playtime > TimeSpan.Zero ? Format.Playtime(g.Playtime) : "Not played yet",
            new AsyncRelayCommand(() => Shell.Actions.PlayAsync(g)), new RelayCommand(() => Shell.Open(new GameDetailViewModel(Shell, g))), new RelayCommand(() => { _skip.Add(g.Id); Show(); })) : null!)];
        Nothing = Picks.Count == 0;
    }
    [RelayCommand] private void Others() { foreach (var p in _shown) _skip.Add(p.Game.Id); Show(); }
    [RelayCommand] private void Again() { _skip.Clear(); _chance.Clear(); Show(); }
}

// ---------- one month ----------

public sealed record MonthChoice(string Name, DateOnly Month);
public sealed partial class MonthViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Your month";
    public override string Section { get; } = shell.Page?.Section ?? "Tools";
    private List<PlaySession> _all = [];
    [ObservableProperty] public partial IReadOnlyList<MonthChoice> Months { get; private set; } = [];
    [ObservableProperty] public partial MonthChoice? Month { get; set; }
    [ObservableProperty] public partial bool HasData { get; private set; }
    [ObservableProperty] public partial bool IsEmpty { get; private set; }
    [ObservableProperty] public partial string Total { get; private set; } = "";
    [ObservableProperty] public partial string Compared { get; private set; } = "";
    [ObservableProperty] public partial string Longest { get; private set; } = "";
    [ObservableProperty] public partial string LongestNote { get; private set; } = "";
    [ObservableProperty] public partial string Days { get; private set; } = "";
    [ObservableProperty] public partial string DaysNote { get; private set; } = "";
    [ObservableProperty] public partial string Finished { get; private set; } = "";
    [ObservableProperty] public partial string? NewGames { get; private set; }
    [ObservableProperty] public partial IReadOnlyList<YearGame> Top { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<Bar> Bars { get; private set; } = [];
    public bool Tell { get => S.Settings.Current.NotifyMonth; set { S.Settings.Update(s => s.NotifyMonth = value); OnPropertyChanged(); } }

    public static string NameOf(DateOnly m) => m.ToString("Y", CultureInfo.CurrentCulture) is { Length: > 1 } s ? char.ToUpper(s[0], CultureInfo.CurrentCulture) + s[1..] : m.ToString("yyyy-MM");
    public override void Enter()
    {
        _all = S.Games.SessionsSince(new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var now = DateOnly.FromDateTime(DateTime.Now);
        var l = _all.Where(s => s.Length > TimeSpan.Zero).Select(s => DateOnly.FromDateTime(s.StartUtc.ToLocalTime())).Append(now).Select(d => new DateOnly(d.Year, d.Month, 1)).Distinct().OrderDescending().ToList();
        var old = Month?.Month;
        Months = [.. l.Select(m => new MonthChoice(NameOf(m), m))];
        // In the first week the finished month is the interesting one.
        Month = Months.FirstOrDefault(m => m.Month == old) ?? (now.Day <= 7 && Months.Count > 1 && Months[1].Month == Months[0].Month.AddMonths(-1) ? Months[1] : Months[0]);
        Show();
    }
    partial void OnMonthChanged(MonthChoice? value) => Show();
    private void Show()
    {
        if (Month is null) return;
        var r = MonthReview.For(_all, S.Backlog.All().Values, Month.Month, TimeZoneInfo.Local);
        HasData = r.Games.Count > 0;
        IsEmpty = !HasData;
        if (!HasData) return;
        var games = S.Library.Games.ToDictionary(g => g.Id);
        string Name(long id) => games.GetValueOrDefault(id)?.Title ?? "A removed game";
        Total = Format.Playtime(r.Total);
        Compared = r.Compared() ?? "All games together";
        Longest = Format.Playtime(r.Longest!.Length);
        LongestNote = $"{Name(r.Longest.GameId)}, {r.Longest.StartUtc.ToLocalTime():d MMMM}";
        Days = r.DaysPlayed.ToString();
        DaysNote = Format.Count(r.Sessions, "session");
        Finished = r.Finished.ToString();
        NewGames = r.New.Count == 0 ? null : string.Join(", ", r.New.Take(8).Select(Name));
        Top = [.. r.Games.Take(5).Select((g, i) => new YearGame(i + 1, Name(g.GameId), games.GetValueOrDefault(g.GameId)?.EffectiveCover, games.GetValueOrDefault(g.GameId)?.Icon, Format.Playtime(g.Played)))];
        Bars = [.. r.Days.Select(d => new Bar($"{d.Day:d MMM}", d.Played.TotalMinutes, d.Played > TimeSpan.Zero ? Format.Playtime(d.Played) : "Nothing played"))];
    }
    [RelayCommand]
    private async Task SavePicture()
    {
        if (Month is null) return;
        var d = new SaveFileDialog { Title = "Save as a picture", Filter = "Picture|*.png", FileName = $"My {Month.Name} in games.png" };
        if (d.ShowDialog() != true) return;
        try
        {
            var covers = await Task.WhenAll(Top.Select(t => (t.Cover ?? t.Icon) is { } c ? ImageLoader.LoadAsync(c, 400) : Task.FromResult<ImageSource?>(null)));
            YearPicture.Save(d.FileName, Month.Name, $"{Total} played", Top, [("Longest session", Longest, LongestNote), ("Days played", Days, DaysNote), ("Finished games", Finished, "")],
                [.. Bars.Select((b, i) => b with { Label = i == 0 || (i + 1) % 5 == 0 ? $"{i + 1}" : "" })], covers);
            S.Toasts.Show("Picture saved", null, ToastKind.Success, "Open", () => Shell.Actions.Try(() => Platform.Shell.OpenPicture(d.FileName), "The picture did not open"));
        }
        catch (Exception e) when (SafeIo.IsExpected(e)) { S.Toasts.Error("The picture was not saved", e); }
    }
}

// ---------- why a game crashed ----------

public sealed record CrashItem(string Title, string? Cover, string? Icon, string When, string Reason, string Meaning, IReadOnlyList<string> Try, string? Details, DateTime AtUtc, string? ButtonText, IRelayCommand? Open);
public sealed partial class CrashesViewModel(ShellViewModel shell, Game? only = null) : PageViewModel(shell)
{
    public override string Title => "Why did it crash?";
    public override string Section { get; } = shell.Page?.Section ?? "Tools";
    public string Subtitle => only is null ? "Crashes of your games in the last 30 days, from what Windows and Minecraft wrote down." : $"{only.Title}, the last 30 days";
    [ObservableProperty] public partial IReadOnlyList<CrashItem> Items { get; private set; } = [];
    [ObservableProperty] public partial bool Busy { get; private set; }
    [ObservableProperty] public partial bool Nothing { get; private set; }
    [ObservableProperty] public partial string? Problem { get; private set; }
    public override void Enter() => _ = Load();

    [RelayCommand]
    private async Task Load()
    {
        if (Busy) return;
        (Busy, Nothing, Problem) = (true, false, null);
        var games = only is null ? S.Library.Games.Where(g => !g.Hidden).ToList() : [only];
        var (l, problem) = await Task.Run(() => Find(Shell, games));
        (Items, Problem, Nothing, Busy) = (l, problem, l.Count == 0 && problem is null, false);
    }

    public static (IReadOnlyList<CrashItem> Items, string? Problem) Find(ShellViewModel shell, IReadOnlyList<Game> games)
    {
        var s = shell.S;
        var l = new List<CrashItem>();
        string? problem = null;
        var back = TimeSpan.FromDays(30);
        IRelayCommand Ui(Action a) => new RelayCommand(a);
        static string When(DateTime utc) => $"{utc.ToLocalTime():dddd d MMMM, HH:mm}";
        try
        {
            foreach (var n in CrashNotes.Make(WindowsCrashes.Since(back), games))
                l.Add(new(n.Game!.Title, n.Game.EffectiveCover, n.Game.Icon, When(n.Event.AtUtc), n.Reason.Title, n.Reason.Meaning, n.Reason.Try,
                    string.Join("  ·  ", new[] { n.Event.App, n.Event.Module, n.Event.Code }.Where(x => !string.IsNullOrEmpty(x)).Distinct()), n.Event.AtUtc, "Open game page", Ui(() => shell.Open(new GameDetailViewModel(shell, n.Game)))));
        }
        catch (IOException e) { problem = e.Message; }
        foreach (var g in games.Where(g => g.Platform is GamePlatform.Prism or GamePlatform.Minecraft))
            try
            {
                if (s.Minecraft.Resolve(g) is not { } t) continue;
                foreach (var f in GameLogs.List(t.GameDir).Where(f => f.IsCrash && DateTime.UtcNow - f.ModifiedUtc < back).OrderByDescending(f => f.ModifiedUtc).Take(5))
                {
                    var found = GameLogs.Read(f.Path).Findings;
                    // The report's own headline is technical. A finding that knows what it means is better.
                    var best = found.FirstOrDefault(x => !x.Title.StartsWith("Crash:", StringComparison.Ordinal)) ?? found.FirstOrDefault();
                    l.Add(new(g.Title, g.EffectiveCover, g.Icon, When(f.ModifiedUtc), best?.Title ?? "Minecraft crashed without a reason SleekHub knows", best?.Advice ?? "The report names no usual cause.",
                        best is null || best.Title.StartsWith("Crash:", StringComparison.Ordinal) ? ["Use Find the bad mod on the pack's Mods tab. It finds the mod by turning halves off."] : [], best?.Evidence is { Length: > 0 } ev ? ev.Length > 160 ? ev[..160] + "…" : ev : f.Name, f.ModifiedUtc, "Show the log",
                        Ui(() => shell.Open(new GameDetailViewModel(shell, g) { Tab = "Logs" }))));
                }
            }
            catch (Exception e) when (SafeIo.IsExpected(e)) { s.Log.Error("Reading crash reports", e); }
        return ([.. l.OrderByDescending(x => x.AtUtc).Take(60)], problem);
    }
}

// ---------- achievements ----------

public sealed record AchievedGame(string Title, string? Cover, string? Icon, int Done, int All, IRelayCommand Open)
{
    public double Percent => 100.0 * Done / Math.Max(1, All);
    public string Text => Done == All ? $"All {All}" : $"{Done} of {All}, {All - Done} left";
    public bool Full => Done == All;
}
public sealed partial class AchievementsViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Achievements";
    public override string Section { get; } = shell.Page?.Section ?? "Tools";
    [ObservableProperty] public partial IReadOnlyList<AchievedGame> Items { get; private set; } = [];
    [ObservableProperty] public partial string Summary { get; private set; } = "From Steam's own files on this PC";
    [ObservableProperty] public partial bool Busy { get; private set; }
    [ObservableProperty] public partial string? Nothing { get; private set; }
    public override void Enter() => _ = Load();

    public static AchievementList? For(AppServices s, Game g) => g.Platform == GamePlatform.Steam && s.Steam.FindSteam() is { } steam && Core.Games.Achievements.Accounts(steam) is [var me, ..]
        ? Core.Games.Achievements.Read(steam, me, g.PlatformId, Core.Games.Achievements.SteamLanguage(Words.Code)) : null;

    private async Task Load()
    {
        if (Busy) return;
        (Busy, Nothing) = (true, null);
        var games = S.Library.Games.Where(g => g is { Platform: GamePlatform.Steam, Hidden: false }).ToList();
        var l = await Task.Run(() => games.AsParallel().WithDegreeOfParallelism(2).Select(g => (Game: g, List: For(S, g))).Where(x => x.List is not null).ToList());
        // Nearly done first, untouched ones after that, finished ones last.
        Items = [.. l.OrderBy(x => x.List!.Done == x.List.All.Count).ThenByDescending(x => (double)x.List!.Done / x.List.All.Count).ThenBy(x => x.Game.Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(x => new AchievedGame(x.Game.Title, x.Game.EffectiveCover, x.Game.Icon, x.List!.Done, x.List.All.Count, new RelayCommand(() => Shell.Open(new GameAchievementsViewModel(Shell, x.Game)))))];
        if (l.Count > 0) Summary = $"{l.Sum(x => x.List!.Done)} reached in {Format.Count(l.Count, "game")}, {l.Count(x => x.List!.Done == x.List.All.Count)} of them complete";
        else Nothing = games.Count == 0 ? "There are no Steam games in your library." : "Steam has not saved any achievements on this PC yet. It does so for a game once you play it or open its page in Steam.";
        Busy = false;
    }
}
public sealed record AchievementItem(string Name, string Text, string Note, bool Done);
public sealed partial class GameAchievementsViewModel(ShellViewModel shell, Game g) : PageViewModel(shell)
{
    public override string Title => g.Title;
    public override string Section { get; } = shell.Page?.Section ?? "Tools";
    [ObservableProperty] public partial string Summary { get; private set; } = "";
    [ObservableProperty] public partial double Percent { get; private set; }
    [ObservableProperty] public partial string Tab { get; set; } = "Left";
    [ObservableProperty] public partial IReadOnlyList<AchievementItem> Items { get; private set; } = [];
    [ObservableProperty] public partial string? Nothing { get; private set; }
    private AchievementList? _l;
    partial void OnTabChanged(string value) => Show();
    public override void Enter() => _ = Load();
    private async Task Load()
    {
        _l = await Task.Run(() => AchievementsViewModel.For(S, g));
        if (_l is null) { Nothing = "Steam has not saved this game's achievements on this PC. Play it once, or open its page in Steam, and look again."; return; }
        (Summary, Percent) = ($"{_l.Done} of {_l.All.Count} achievements", 100.0 * _l.Done / _l.All.Count);
        Show();
    }
    private void Show()
    {
        if (_l is null) return;
        static string Rare(Achievement a) => a.Rarity is { } r ? $"{r:0.#}% of players have it" : "";
        Items = Tab == "Left"
            ? [.. Core.Games.Achievements.Left(_l).Select(a => new AchievementItem(a.Name, a.Hidden && a.Text.Length == 0 ? "Steam keeps this one secret until you have it." : a.Text, Rare(a), false))]
            : [.. _l.All.Where(a => a.Unlocked).OrderByDescending(a => a.UnlockedUtc).Select(a => new AchievementItem(a.Name, a.Text, string.Join("  ·  ", new[] { a.UnlockedUtc is { } d ? $"{d.ToLocalTime():d MMMM yyyy}" : "", Rare(a) }.Where(x => x.Length > 0)), true))];
        Nothing = Items.Count > 0 ? null : Tab == "Left" ? "You have them all." : "None yet.";
    }
    [RelayCommand] private void OpenSteam() => Shell.Actions.Try(() => GameLauncher.OpenUri($"steam://url/SteamIDAchievementsPage/{g.PlatformId}"), "Steam did not open");
}

// ---------- soundboard ----------

public sealed partial class SoundItem : ObservableObject
{
    private readonly SoundboardViewModel _owner;
    private Sound _s;
    public SoundItem(Sound s, SoundboardViewModel owner) { (_s, _owner) = (s, owner); Playing = owner.S.Soundboard.IsPlaying(s.Id); }
    public long Id => _s.Id;
    [ObservableProperty] public partial bool Playing { get; set; }
    private void Save(Sound s) { if (s == _s) return; _s = s; _owner.Save(s); }
    public string Name { get => _s.Name; set { if (!string.IsNullOrWhiteSpace(value)) Save(_s with { Name = value.Trim() }); OnPropertyChanged(); } }
    public string? Keys { get => _s.Keys; set { Save(_s with { Keys = value }); OnPropertyChanged(); } }
    public double Volume { get => _s.Volume; set => Save(_s with { Volume = (int)value }); }
    [RelayCommand] private Task Play() => _owner.S.Soundboard.ToggleAsync(_s);
    [RelayCommand] private void Remove() => _owner.Remove(this, _s);
}
public sealed partial class SoundboardViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Soundboard";
    public override string Section { get; } = shell.Page?.Section ?? "Tools";
    internal new AppServices S => base.S;
    private static readonly SoundDevice Usual = new("", "The usual speakers");
    [ObservableProperty] public partial IReadOnlyList<SoundItem> Items { get; private set; } = [];
    [ObservableProperty] public partial bool Empty { get; private set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Elsewhere))] public partial IReadOnlyList<SoundDevice> Devices { get; private set; } = [Usual];
    private bool _filling;
    public string Device { get => S.Settings.Current.SoundDevice; set { if (_filling || value is null) return; S.Settings.Update(s => s.SoundDevice = value); OnPropertyChanged(); OnPropertyChanged(nameof(Elsewhere)); } }
    public bool Elsewhere => Device.Length > 0;
    public bool AlsoHere { get => S.Settings.Current.SoundAlsoHere; set { S.Settings.Update(s => s.SoundAlsoHere = value); OnPropertyChanged(); } }
    public string? StopKeys { get => S.Settings.Current.SoundStopKeys; set { S.Settings.Update(s => s.SoundStopKeys = value); OnPropertyChanged(); } }

    public override void Enter() { S.Soundboard.Changed += Lights; Load(); _ = FillDevicesAsync(); }
    public override void Leave() => S.Soundboard.Changed -= Lights;
    private void Lights() => OnUi(() => { foreach (var i in Items) i.Playing = S.Soundboard.IsPlaying(i.Id); });
    private void Load() { Items = [.. S.Sounds.All().Select(s => new SoundItem(s, this))]; Empty = Items.Count == 0; }
    private async Task FillDevicesAsync()
    {
        var l = await Soundboard.DevicesAsync();
        _filling = true; // the box drops its choice while its list changes
        Devices = [Usual, .. l, .. Device.Length > 0 && l.All(d => d.Id != Device) ? new[] { new SoundDevice(Device, "The chosen output, not connected now") } : []];
        _filling = false;
        OnPropertyChanged(nameof(Device));
    }
    internal void Save(Sound s) => S.Sounds.Save(s);
    internal void Remove(SoundItem i, Sound s)
    {
        S.Soundboard.Stop(s.Id);
        S.Sounds.Remove(s.Id);
        Load();
        S.Toasts.Show($"{s.Name} removed", "The file itself is still there.");
    }
    [RelayCommand]
    private void Add()
    {
        var d = new OpenFileDialog { Title = "Choose sounds", Filter = "Sounds|" + string.Join(";", Sounds.Kinds.Select(k => "*" + k)), Multiselect = true };
        if (d.ShowDialog() == true) Add(d.FileNames);
    }
    public void Add(IEnumerable<string> files) { if (S.Sounds.Add(files) == 0) S.Toasts.Show("Nothing was added", "Those sounds are on the board already, or they are not sound files."); Load(); }
    [RelayCommand] private void Stop() => S.Soundboard.Stop();
}

// ---------- trying mod updates on a copy ----------

public sealed partial class TryUpdatesDialog(ShellViewModel shell, Game game, MinecraftTarget target, PrismInstall prism, PrismInstance pack, IReadOnlyList<ModUpdate> updates) : DialogBase
{
    private AppServices S => shell.S;
    public override string Title => $"Update {game.Title} safely";
    public override double Width => 580;
    public override bool CanDismiss => Busy is null || _mayStop;
    private bool _mayStop;
    private readonly CancellationTokenSource _stop = new();
    private (string Id, string Dir, string Root)? _copy;
    private DateTime _since;
    /// <summary>Ready, Working, Watching, Works, Broken, Done</summary>
    [ObservableProperty] public partial string Step { get; private set; } = "Ready";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Idle))] public partial string? Busy { get; private set; }
    [ObservableProperty] public partial string Head { get; private set; } = "";
    [ObservableProperty] public partial string Text { get; private set; } = "";
    [ObservableProperty] public partial string? Problem { get; private set; }
    public bool Idle => Busy is null;
    public bool Updated { get; private set; }
    private bool _without;
    public IReadOnlyList<string> List { get; } = [.. updates.Select(u => $"{u.Title}: {u.Current.VersionName} to {u.New.VersionName}")];
    public string Count => Format.Count(updates.Count, "update");
    private MinecraftTarget CopyTarget => target with { GameDir = _copy!.Value.Dir };

    [RelayCommand]
    private async Task Start()
    {
        (Step, Problem, Busy, _mayStop) = ("Working", null, "Copying the modpack…", true);
        try
        {
            var (id, dir) = await Task.Run(() => PackTrial.Copy(prism, pack, new Progress<string>(p => { if (Busy is not null) Busy = p; }), _stop.Token));
            _copy = (id, dir, Path.Combine(prism.InstancesDir, id));
            var r = await S.Mods.UpdateAsync(PackTrial.Map(updates, target.GameDir, dir), CopyTarget, new Progress<string>(p => { if (Busy is not null) Busy = p; }), _stop.Token);
            _stop.Token.ThrowIfCancellationRequested();
            if (r.Updated == 0) throw new IOException("None of the updates could be downloaded. " + string.Join(" ", r.Failures));
            Problem = r.Failures.Count > 0 ? "Left out: " + string.Join(" ", r.Failures) : null;
            Busy = "Starting the copy…";
            await Task.Delay(2500, _stop.Token); // Prism has to notice the new folder first
            Run();
        }
        catch (OperationCanceledException) { await CleanAsync(); }
        catch (Exception e) when (e is ModException or LaunchException || SafeIo.IsExpected(e)) { S.Log.Error("Trying updates", e); Busy = null; await CleanAsync(); (Step, Problem) = ("Ready", e.Message + " Your modpack was not changed."); }
        finally { Busy = null; }
    }
    private void Run()
    {
        _since = DateTime.UtcNow;
        GameLauncher.Launch(PrismService.Launch(prism, _copy!.Value.Id));
        (Step, Head, Text) = ("Watching", "Minecraft is starting with the updates", "Wait for the title screen. The copy has no worlds, so nothing of yours can break. SleekHub reads its log and says here how it went.");
        _ = WatchAsync(_since);
    }
    private async Task WatchAsync(DateTime since)
    {
        try
        {
            while (Step == "Watching" && _since == since)
            {
                await Task.Delay(2000, _stop.Token);
                var look = await Task.Run(() => PackTrial.Look(_copy!.Value.Dir, since));
                if (Step != "Watching" || _since != since) return;
                if (look == TrialState.Started) { Works(); return; }
                if (look == TrialState.Crashed) { await BrokenAsync(); return; }
                if (DateTime.UtcNow - since > TimeSpan.FromMinutes(12)) { (Head, Text) = ("SleekHub cannot tell whether it started", "Look at the game yourself and say below how it went."); return; }
            }
        }
        catch (OperationCanceledException) { }
    }
    [RelayCommand] private void Works() => (Step, Head, Text) = ("Works", "It starts with the updates", "Look around in the test game if you like. Then close it and update your own modpack. The old mod files are kept, so you can still go back later.");
    [RelayCommand]
    private async Task BrokenAsync()
    {
        var why = await Task.Run(() => PackTrial.Why(_copy!.Value.Dir, _since));
        (Step, Head, Text) = ("Broken", "The updates break this modpack", (why is null ? "The log does not say which mod it was." : $"{why.Title}. {why.Advice}") + " Your own modpack was not changed.");
    }
    [RelayCommand] private void Again() => shell.Actions.Try(Run, "The copy did not start");

    [RelayCommand]
    private async Task Apply()
    {
        if (S.Library.Running.Any(r => r.Game.Id == game.Id)) { Problem = "Close your own modpack first. Its mods cannot be changed while it runs."; return; }
        (Busy, Problem, _mayStop) = ("Updating your modpack…", null, false);
        try
        {
            // This is a window already, so the backup shows its progress here and not in one of its own.
            if (!_without && await Task.Run(() => S.WorldGuard.Due([target.GameDir])) is { Count: > 0 } due)
            {
                var bad = await S.WorldGuard.BackUpAsync(due, new Progress<(WorldDue World, int Number, string Text)>(p => { if (Busy is not null) Busy = due.Count > 1 ? $"Backing up your worlds, {p.Number} of {due.Count}" : p.Text; }), CancellationToken.None);
                if (bad.Count > 0) { _without = true; Problem = $"Nothing was updated, because a world could not be backed up. {string.Join(" ", bad)} Press the button again to update without a backup."; return; }
                Busy = "Updating your modpack…";
            }
            var r = await S.Mods.UpdateAsync(updates, target, new Progress<string>(p => { if (Busy is not null) Busy = p; }), CancellationToken.None);
            Updated = r.Updated > 0;
            Problem = r.Failures.Count > 0 ? string.Join(" ", r.Failures) : null;
            (Step, Head, Text) = ("Done", $"{Format.Count(r.Updated, "mod")} updated", "If something turns up later, Go back on the Mods tab puts the old versions in again.");
            Busy = "Removing the copy…";
            await CleanAsync();
        }
        catch (Exception e) when (e is ModException || SafeIo.IsExpected(e)) { Problem = e.Message; }
        finally { Busy = null; }
    }
    [RelayCommand] private void Close() { _stop.Cancel(); Finish(Updated); }

    /// <summary>Takes the copy away. While the test game is still open that cannot work, so it is tried again when SleekHub looks for leftovers.</summary>
    private async Task CleanAsync()
    {
        if (_copy is not { } c) return;
        try { await Task.Run(() => PackTrial.Remove(c.Root)); _copy = null; }
        catch (Exception e) when (SafeIo.IsExpected(e)) { S.Log.Info("The test copy is still in use: " + e.Message); }
    }
    public static async Task<bool> ShowAsync(ShellViewModel shell, Game game, MinecraftTarget target, PrismInstall prism, PrismInstance pack, IReadOnlyList<ModUpdate> updates)
    {
        var d = new TryUpdatesDialog(shell, game, target, prism, pack, updates);
        await shell.S.Dialogs.ShowAsync(d);
        d._stop.Cancel();
        if (d.Busy is null) await d.CleanAsync();
        if (d._copy is not null) _ = LaterAsync(shell.S, d._copy.Value.Root);
        return d.Updated;
    }
    private static async Task LaterAsync(AppServices s, string root)
    {
        s.Toasts.Show("The test copy is removed once you close it", "Until then you can see it in Prism as (update test).");
        for (var i = 0; i < 240; i++)
        {
            await Task.Delay(15_000);
            if (!Directory.Exists(root)) return;
            if (await Task.Run(() => InUse(root))) continue;
            try { await Task.Run(() => PackTrial.Remove(root)); return; } catch (Exception e) when (SafeIo.IsExpected(e)) { }
        }
    }
    /// <summary>Whether the game still holds its log open. Checked before anything is deleted, so a running game never loses files under its feet.</summary>
    public static bool InUse(string root)
    {
        foreach (var log in new[] { Path.Combine(root, ".minecraft", "logs", "latest.log"), Path.Combine(root, "minecraft", "logs", "latest.log") })
            try { if (File.Exists(log)) using (File.Open(log, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } } catch (Exception e) when (SafeIo.IsExpected(e)) { return true; }
        return false;
    }
}

// ---------- moving a game that belongs to no launcher ----------

public sealed partial class MovePlace(string name, string text, string? folder, MoveFolderDialog owner) : ObservableObject
{
    public bool On { get => owner.Place == this; set { if (value) owner.Place = this; } }
    public string Name => name;
    public string Text => text;
    public string? Folder => folder;
    public bool Fits => folder is not null;
}
public sealed partial class MoveFolderDialog : DialogBase
{
    private readonly ShellViewModel _shell;
    private readonly Game _g;
    private readonly CancellationTokenSource _stop = new();
    private AppServices S => _shell.S;
    public override string Title => $"Move {_g.Title}";
    public override double Width => 560;
    public override bool CanDismiss => !Working;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Choosing), nameof(Testing))] public partial bool Working { get; private set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Choosing), nameof(Testing))] public partial bool Moved { get; private set; }
    public bool Choosing => !Working && !Moved && Blocked is null;
    public bool Testing => !Working && Moved;
    [ObservableProperty] public partial double Percent { get; private set; }
    [ObservableProperty] public partial string? Problem { get; private set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasPlace))] public partial MovePlace? Place { get; set; }
    public bool HasPlace => Place is not null;
    public string? Blocked { get; }
    public string Now { get; private set; }
    public IReadOnlyList<MovePlace> Places { get; } = [];
    public string Old { get; private set; } = "";

    public MoveFolderDialog(ShellViewModel shell, Game g)
    {
        (_shell, _g) = (shell, g);
        var here = FolderMove.Folder(g);
        Now = here is null ? "" : $"It is in {here}.";
        if (S.Settings.Current.Moving.TryGetValue(g.Id, out var old) && here is not null && Directory.Exists(old)) { (Old, Moved) = (old, true); return; }
        var env = new[] { Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.CommonApplicationData }.Select(Environment.GetFolderPath).Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));
        Blocked = FolderMove.Problem(g, S.Library.Games, env);
        if (Blocked is not null) return;
        var root = Path.GetPathRoot(Path.GetFullPath(here!))!;
        var l = new List<MovePlace>();
        foreach (var r in S.Paths.FixedDriveRoots.Where(r => !r.Equals(root, StringComparison.OrdinalIgnoreCase)))
            try
            {
                var d = new DriveInfo(r);
                var to = Path.Combine(r, "Games", Path.GetFileName(here!));
                l.Add(new($"{r.TrimEnd('\\')}{(string.IsNullOrEmpty(d.VolumeLabel) ? "" : $"  {d.VolumeLabel}")}", Directory.Exists(to) ? $"{to} is there already" : $"{Format.Bytes(d.AvailableFreeSpace)} free, goes into {to}", Directory.Exists(to) ? null : to, this));
            }
            catch (Exception e) when (SafeIo.IsExpected(e)) { }
        Places = l;
        Place = l.FirstOrDefault(p => p.Fits);
        if (l.Count == 0) Blocked = "This PC has no other drive to move it to.";
    }
    private void Point(string from, string to)
    {
        string? Swap(string? p) => p is not null && (p.TrimEnd('\\').Equals(from, StringComparison.OrdinalIgnoreCase) || SafeIo.IsInside(p, from)) ? Path.Combine(to, Path.GetRelativePath(from, p)).TrimEnd('.', '\\') : p;
        _g.Launch = _g.Launch with { Target = Swap(_g.Launch.Target)!, WorkingDirectory = Swap(_g.Launch.WorkingDirectory) };
        (_g.ExePath, _g.InstallDir) = (Swap(_g.ExePath), Swap(_g.InstallDir));
        S.Games.SaveEdits(_g);
        S.Library.Reload();
    }
    [RelayCommand]
    private async Task Move()
    {
        if (Place?.Folder is not { } to || FolderMove.Folder(_g) is not { } from) return;
        if (S.Library.Running.Any(r => r.Game.Id == _g.Id)) { Problem = "Close the game first."; return; }
        (Working, Problem, Percent) = (true, null, 0);
        try
        {
            var shown = -1;
            await Task.Run(() => FolderMove.Copy(from, to, new Progress<double>(p => { if ((int)(p * 100) is var n && n != shown) Percent = shown = n; }), _stop.Token));
            S.Settings.Update(s => s.Moving[_g.Id] = from);
            Point(from, to);
            (Old, Moved, Now) = (from, true, $"It is in {to}.");
            OnPropertyChanged(nameof(Old)); OnPropertyChanged(nameof(Now));
        }
        catch (OperationCanceledException) { Finish(false); }
        catch (Exception e) when (SafeIo.IsExpected(e)) { S.Log.Error("Moving a game", e); Problem = e.Message + " The game is still where it was."; }
        finally { Working = false; }
    }
    [RelayCommand] private void Stop() => _stop.Cancel();
    [RelayCommand] private Task Play() => _shell.Actions.PlayAsync(_g);
    /// <summary>Only the old folder goes, only after the user has seen the game run, and only to the Recycle Bin.</summary>
    [RelayCommand]
    private async Task Works()
    {
        if (!await Bin(Old)) return;
        S.Settings.Update(s => s.Moving.Remove(_g.Id));
        S.Toasts.Show($"{_g.Title} is moved", "The old folder is in the Recycle Bin. Empty it to get the space.", ToastKind.Success);
        Finish(true);
    }
    [RelayCommand]
    private async Task Back()
    {
        if (S.Library.Running.Any(r => r.Game.Id == _g.Id)) { Problem = "Close the game first."; return; }
        var copy = FolderMove.Folder(_g)!;
        Point(copy, Old);
        S.Settings.Update(s => s.Moving.Remove(_g.Id));
        await Bin(copy);
        S.Toasts.Show($"{_g.Title} is back where it was", "The copy is in the Recycle Bin.");
        Finish(true);
    }
    private async Task<bool> Bin(string dir)
    {
        try { await Task.Run(() => Platform.Shell.MoveToRecycleBin(dir)); return true; }
        catch (Exception e) when (SafeIo.IsExpected(e) || e is OperationCanceledException) { S.Log.Error("Moving a game", e); Problem = $"{dir} could not be put in the Recycle Bin. Close the game and try again."; return false; }
    }
}
