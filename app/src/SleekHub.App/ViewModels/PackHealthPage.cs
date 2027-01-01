using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SleekHub.App.Services;
using SleekHub.Core;
using SleekHub.Core.Games;
using SleekHub.Core.Minecraft;
using SleekHub.Core.Mods;
using SleekHub.Platform;

namespace SleekHub.App.ViewModels;

public sealed record HealthLineItem(string Name, string? Note, IRelayCommand? Open);
public sealed record HealthItem(string Title, string Text, string Icon, bool Bad, IReadOnlyList<HealthLineItem> Rows, string? Button, IRelayCommand? Go);

/// <summary>Looks at a modpack from every side at once and puts a button next to what can be fixed.</summary>
public sealed partial class PackHealthViewModel(ShellViewModel shell, Game? first = null) : PageViewModel(shell)
{
    public override string Title => "Modpack health";
    public override string Section { get; } = shell.Page?.Section ?? "Tools";
    [ObservableProperty] public partial IReadOnlyList<MatchInstall> Packs { get; private set; } = [];
    [ObservableProperty] public partial MatchInstall? Pack { get; set; }
    [ObservableProperty] public partial string? Nothing { get; private set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Working))] public partial string? Busy { get; private set; }
    public bool Working => Busy is not null;
    [ObservableProperty] public partial IReadOnlyList<HealthItem> Items { get; private set; } = [];
    [ObservableProperty] public partial string? Verdict { get; private set; }
    [ObservableProperty] public partial string? Detail { get; private set; }
    [ObservableProperty] public partial bool Healthy { get; private set; }
    private CancellationTokenSource _cts = new();
    private IReadOnlyList<ModProblem> _problems = [];
    private bool _fixing;

    public override void Enter() { if (Packs.Count == 0) _ = LoadAsync(); else _ = CheckAsync(); }
    public override void Leave() { if (!_fixing) _cts.Cancel(); }

    /// <summary>Installations with a mod loader, the last played first.</summary>
    public static IReadOnlyList<MatchInstall> Find(AppServices s) =>
        [.. s.Library.Games.Where(g => g is { Hidden: false, Installed: true, Platform: GamePlatform.Prism or GamePlatform.Minecraft }).OrderByDescending(g => g.LastPlayedUtc ?? DateTime.MinValue)
            .Select(g => (Game: g, Target: s.Minecraft.Resolve(g))).Where(x => x.Target is { LoaderId: not null, MinecraftVersion: not null }).DistinctBy(x => x.Target!.GameDir, StringComparer.OrdinalIgnoreCase).Select(x => new MatchInstall(x.Game, x.Target!))];

    private async Task LoadAsync()
    {
        Packs = await Task.Run(() => Find(S));
        Nothing = Packs.Count == 0 ? "No Minecraft installation with a mod loader was found on this PC." : null;
        Pack = Packs.FirstOrDefault(p => p.Game.Id == first?.Id) ?? Packs.FirstOrDefault();
    }
    partial void OnPackChanged(MatchInstall? value) { if (value is not null) _ = CheckAsync(); }

    [RelayCommand]
    private async Task CheckAsync()
    {
        if (Pack is not { } p || _fixing) return;
        _cts.Cancel();
        var ct = (_cts = new()).Token;
        (Items, Verdict, Detail, Healthy, Busy) = ([], null, null, false, "Reading the mods…");
        try
        {
            var ram = (long)(S.Monitor.Info?.RamTotal ?? 0);
            if (ram == 0) ram = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            var (mods, facts) = await Task.Run(() =>
            {
                var m = PrismService.ReadGameDir(p.Target.GameDir, ct).Mods;
                var keys = GameKeys.Read(p.Target.GameDir) is { } k ? GameKeys.Clashes(GameKeys.Named(k, m, ct)) : [];
                var crash = CrashesViewModel.Find(Shell, [p.Game]).Items.FirstOrDefault();
                MemoryAdvice? memory = null;
                if (S.Minecraft.FindPrism(p.Game) is var (i, x)) { var (mb, own) = PackMemory.Read(i, x); memory = PackMemory.Advise(m.Count(y => y.Enabled), mb, own, ram); }
                long? free = null;
                try { free = new DriveInfo(Path.GetPathRoot(p.Target.GameDir)!).AvailableFreeSpace; } catch (Exception e) when (SafeIo.IsExpected(e)) { }
                return (m, new PackFacts { Problems = ModCheck.Run(m, p.Target.Loader, ct), Keys = keys, Memory = memory, Crash = crash?.Reason, CrashedUtc = crash?.AtUtc, FreeBytes = free });
            }, ct);
            _problems = facts.Problems;
            Busy = "Asking Modrinth and CurseForge about each mod…";
            var on = mods.Where(m => m.Enabled).Select(m => m.FilePath).ToList();
            var trouble = new List<string>();
            try
            {
                var inv = await S.Mods.IdentifyAsync(on, ct);
                trouble.AddRange(inv.Problems);
                var (updates, more) = await S.Mods.FindUpdatesAsync(inv.Known, p.Target, S.Settings.Current.AllowBetaMods, ct);
                trouble.AddRange(more);
                var projects = new List<(KnownFile, ModProject)>();
                foreach (var g in inv.Known.GroupBy(k => k.Current.Source))
                {
                    var of = (await S.Mods.Get(g.Key).ProjectsAsync([.. g.Select(k => k.Current.ProjectId).Distinct()], ct)).DistinctBy(x => x.Id).ToDictionary(x => x.Id);
                    projects.AddRange(g.Where(k => of.ContainsKey(k.Current.ProjectId)).Select(k => (k, of[k.Current.ProjectId])));
                }
                // A mod made and put there by SleekHub itself is no stranger.
                facts = facts with { Updates = updates, Projects = projects, Unknown = inv.Problems.Count > 0 ? [] : [.. inv.Unknown.Where(f => !Path.GetFileName(f).StartsWith("sleek-host", StringComparison.OrdinalIgnoreCase))] };
            }
            catch (ModException e) { trouble.Add(e.Message); }
            if (ct.IsCancellationRequested) return;
            var l = PackHealth.Judge(facts, DateTime.UtcNow);
            Items = [.. l.Select(f => Make(p, f))];
            (Verdict, Healthy) = (PackHealth.Verdict(l), !l.Any(x => x.Weight > 0));
            Detail = $"{Format.Count(on.Count, "mod")} checked." + (trouble.Count > 0 ? " Updates and old mods are missing here: " + trouble[0] : "");
        }
        catch (OperationCanceledException) { return; }
        catch (Exception e) when (SafeIo.IsExpected(e) || e is InvalidDataException) { S.Log.Error("Modpack health", e); (Verdict, Detail) = ("The check did not finish", e.Message); }
        finally { if (!ct.IsCancellationRequested) Busy = null; }
    }

    private HealthItem Make(MatchInstall p, HealthFinding f)
    {
        var mods = new RelayCommand(() => { var vm = new GameDetailViewModel(Shell, p.Game) { Tab = "Mods" }; Shell.Open(vm); });
        (string?, IRelayCommand?) b = f.Kind switch
        {
            HealthKind.Problem => f.Problem!.Kind switch
            {
                ModProblemKind.Missing => ("Add what is missing", new AsyncRelayCommand(() => AddMissingAsync(p))),
                ModProblemKind.TurnedOff => ("Turn it on", new AsyncRelayCommand(() => SetAsync(p, f.Problem.Files, true))),
                ModProblemKind.WrongLoader => ("Turn it off", new AsyncRelayCommand(() => SetAsync(p, f.Problem.Files, false))),
                _ => ("Show the mods", mods),
            },
            HealthKind.Memory => ("Fix the memory", new AsyncRelayCommand(() => MemoryAsync(p))),
            HealthKind.Updates => ("See the updates", new RelayCommand(() => Shell.Open(new ModUpdatesViewModel(Shell)))),
            HealthKind.Keys => ("Sort out the keys", new RelayCommand(() => Shell.Open(new KeyConflictsViewModel(Shell)))),
            HealthKind.Crash => ("What to try", new RelayCommand(() => Shell.Open(new CrashesViewModel(Shell, p.Game)))),
            HealthKind.Space => ("Free up space", new RelayCommand(() => Shell.Navigate("Cleanup"))),
            HealthKind.Unknown => ("Check them for safety", new RelayCommand(() => Shell.Open(new ModSafetyViewModel(Shell)))),
            _ => default,
        };
        return new(f.Title, f.Text, f.Weight == 2 ? "circle-x" : f.Weight == 1 ? "triangle-alert" : "info", f.Weight == 2,
            [.. f.Lines.Select(l => new HealthLineItem(l.Name, l.Note, l.Url is { } u ? new RelayCommand(() => Shell.Actions.Try(() => GameLauncher.OpenUri(u), "The page did not open")) : null))], b.Item1, b.Item2);
    }

    private async Task FixAsync(MatchInstall p, string failed, Func<Task> work)
    {
        if (_fixing) return;
        if (S.Library.Running.Any(r => r.Game.Id == p.Game.Id)) { S.Toasts.Show($"Close {p.Game.Title} first", "Mod files cannot be changed while the game is using them.", ToastKind.Error); return; }
        _fixing = true;
        try { await work(); }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is ModException or InvalidDataException || SafeIo.IsExpected(e)) { S.Log.Error(failed, e); S.Toasts.Error(failed, e); }
        finally { (_fixing, Busy) = (false, null); }
        await CheckAsync();
    }
    private Task AddMissingAsync(MatchInstall p) => FixAsync(p, "The missing mods were not added", async () =>
    {
        Busy = "Finding out what is needed…";
        var mods = await Task.Run(() => PrismService.ReadGameDir(p.Target.GameDir, default).Mods);
        var inv = await S.Mods.IdentifyAsync([.. mods.Select(m => m.FilePath)], default);
        var ids = _problems.Where(x => x.Kind == ModProblemKind.Missing).Select(x => x.Id).OfType<string>().ToList();
        var plan = await S.Mods.PlanMissingAsync(p.Target, inv.Known, [.. mods.Select(m => m.Name)], S.Settings.Current.AllowBetaMods, default, ids);
        Busy = null;
        if (plan.Steps.Count == 0) { S.Toasts.Show("Nothing could be added by itself", plan.Problems.Count > 0 ? string.Join(" ", plan.Problems) : "What is missing was not found by name. Search for it under Get mods.", ToastKind.Error); return; }
        if (!await S.Dialogs.ShowAsync(new InstallPlanDialog(plan, p.Target.Name, "Needed by a mod you have")) || !await Shell.Actions.WorldsFirstAsync(p.Target.GameDir)) return;
        var files = await S.Mods.InstallAsync(plan, p.Target, new Progress<string>(t => { if (_fixing) Busy = t; }), default);
        S.Toasts.Show($"{Format.Count(files.Count, "mod")} added", null, ToastKind.Success);
    });
    private Task SetAsync(MatchInstall p, IReadOnlyList<string> files, bool on) => FixAsync(p, on ? "The mod was not turned on" : "The mod was not turned off", async () =>
    {
        var l = (await Task.Run(() => PrismService.ReadGameDir(p.Target.GameDir, default).Mods)).Where(m => files.Contains(m.FilePath, StringComparer.OrdinalIgnoreCase) && m.Enabled != on).ToList();
        foreach (var m in l) PrismService.SetModEnabled(m, on);
        S.Toasts.Show(on ? "Turned on" : "Turned off", string.Join(", ", l.Select(m => m.Name)), ToastKind.Success);
    });
    private Task MemoryAsync(MatchInstall p) => FixAsync(p, "The setting was not changed", async () =>
    {
        if (S.Minecraft.FindPrism(p.Game) is not var (i, x) || PackMemoryViewModel.PrismOpen(S)) return;
        var ram = (long)(S.Monitor.Info?.RamTotal ?? 0);
        if (ram == 0) ram = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        var (mb, own) = PackMemory.Read(i, x);
        var a = PackMemory.Advise(SafeIo.Files(Path.Combine(x.GameDir, "mods"), "*.jar").Length, mb, own, ram);
        if (!await S.Dialogs.ConfirmAsync($"Give {x.Name} {PackMemory.Gb(a.SuggestedMb)}?", a.Text, "Change it", note: "This changes the memory setting in Prism's own file for this instance.")) return;
        var before = PackMemory.Set(x.Dir, a.SuggestedMb);
        S.Log.Info($"Memory of {x.Name} set to {a.SuggestedMb} MB (was {mb})");
        S.Toasts.Show($"{x.Name} has {PackMemory.Gb(a.SuggestedMb)} now", null, ToastKind.Success, "Put back", () => { if (!PackMemoryViewModel.PrismOpen(S)) { Shell.Actions.Try(() => PackMemory.Restore(x.Dir, before), "The setting was not put back"); _ = CheckAsync(); } });
    });
}
