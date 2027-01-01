using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SleekHub.App.Services;
using SleekHub.Core;
using SleekHub.Core.Minecraft;

namespace SleekHub.App.ViewModels;

/// <param name="State">Waiting, Now, Done or Skipped.</param>
public sealed record TuneRow(string Name, string Text, string State, string Average, string Low, double Share, bool Best, IRelayCommand? Use);
public sealed record TuneWorld(string? Folder, string Name);

/// <summary>Tries settings of a modpack and shows what each of them brought.</summary>
public sealed partial class PackTunerViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Modpack tuner";
    public override string Section { get; } = shell.Page?.Section ?? "Tools";
    private PackTuner T => S.Tuner;
    private bool _here;
    [ObservableProperty] public partial IReadOnlyList<MatchInstall> Packs { get; private set; } = [];
    [ObservableProperty] public partial MatchInstall? Pack { get; set; }
    [ObservableProperty] public partial IReadOnlyList<TuneWorld> Worlds { get; private set; } = [];
    [ObservableProperty] public partial TuneWorld? World { get; set; }
    [ObservableProperty] public partial IReadOnlyList<int> Goals { get; private set; } = [60];
    [ObservableProperty] public partial int Goal { get; set; } = 60;
    [ObservableProperty] public partial string? Nothing { get; private set; }
    [ObservableProperty] public partial string? WorldHint { get; private set; }
    [ObservableProperty] public partial string? Plan { get; private set; }
    [ObservableProperty] public partial bool CanStart { get; private set; }
    [ObservableProperty] public partial bool Running { get; private set; }
    [ObservableProperty] public partial string Status { get; private set; } = "";
    [ObservableProperty] public partial double Percent { get; private set; }
    [ObservableProperty] public partial bool Counting { get; private set; }
    [ObservableProperty] public partial string? Problem { get; private set; }
    [ObservableProperty] public partial string? Verdict { get; private set; }
    [ObservableProperty] public partial string? Detail { get; private set; }
    [ObservableProperty] public partial string? Owed { get; private set; }
    [ObservableProperty] public partial IReadOnlyList<TuneRow> Rows { get; private set; } = [];
    private IReadOnlyList<TuneStep> _steps = [];

    public override void Enter() { _here = true; T.Changed += Queue; Show(); if (Packs.Count == 0) _ = LoadAsync(); }
    public override void Leave() { _here = false; T.Changed -= Queue; }
    private void Queue() => OnUi(() => { if (_here) Show(); });

    private async Task LoadAsync()
    {
        var (packs, hz) = await Task.Run(() =>
        {
            var hz = 0;
            try { hz = Platform.Screens.Read().FirstOrDefault(s => s.Main)?.Hz ?? 0; } catch (Exception e) when (SafeIo.IsExpected(e)) { }
            return (S.PackSettings.Find().Where(p => SameSettings.HasSettings(p.Target.GameDir)).ToList(), hz);
        });
        // Windows counts what reaches the screen, so more than its own rate can never be seen.
        Goals = [.. new[] { 30, 60, 90, 120, 144, 165, 240 }.Where(g => hz < 30 ? g <= 60 : g <= hz + 1)];
        Goal = Goals.Contains(60) ? 60 : Goals[^1];
        Packs = packs;
        Nothing = packs.Count == 0 ? "No Minecraft installation with settings was found. Minecraft writes them when it is opened for the first time." : null;
        Pack = packs.FirstOrDefault(p => p.Game.Id == T.Pack?.Game.Id) ?? packs.FirstOrDefault();
    }

    partial void OnPackChanged(MatchInstall? value) => _ = PlanAsync();
    private async Task PlanAsync()
    {
        if (Pack is not { } p) return;
        (CanStart, Plan) = (false, null);
        try
        {
            var ram = (long)(S.Monitor.Info?.RamTotal ?? 0);
            if (ram == 0) ram = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            var (steps, worlds, joins) = await Task.Run(() =>
            {
                MemoryAdvice? m = null;
                var prism = S.Minecraft.FindPrism(p.Game);
                if (prism is var (i, x)) { var (mb, own) = PackMemory.Read(i, x); m = PackMemory.Advise(SafeIo.Files(Path.Combine(x.GameDir, "mods"), "*.jar").Length, mb, own, ram); }
                var w = PrismService.ReadGameDir(p.Target.GameDir, default).Worlds.OrderByDescending(w => w.LastPlayedUtc ?? DateTime.MinValue).Select(w => new TuneWorld(w.FolderName, w.Name)).ToList();
                return (PackTune.Steps(SameSettings.Read(p.Target.GameDir), m), w, prism is var (a, b) && PrismService.SupportsJoinWorld(a, b));
            });
            if (Pack != p) return;
            _steps = steps;
            Worlds = joins ? [new(null, "I open it myself"), .. worlds] : [];
            World = joins ? Worlds.Count > 1 ? Worlds[1] : Worlds[0] : null;
            WorldHint = joins ? null : "You open the world yourself each time. Opening it automatically needs Prism Launcher and Minecraft 1.20 or newer.";
            CanStart = steps.Count > 1;
            Plan = steps.Count > 1 ? $"Up to {steps.Count} tries of about three minutes each: {string.Join(", ", steps.Select(s => Controls.Words.Say(s.Name)))}." : "Everything SleekHub would lower is low already, so there is nothing to try here.";
        }
        catch (Exception e) when (SafeIo.IsExpected(e) || e is InvalidDataException) { S.Log.Error("Modpack tuner", e); Plan = "The settings of this modpack could not be read."; }
    }

    private void Show()
    {
        (Running, Status, Percent, Problem) = (T.Running, T.Status, T.Percent, T.Problem);
        Counting = T is { Running: true, Percent: > 0 };
        Owed = T.Running || !T.Owes ? null : "Your old settings come back as soon as Minecraft and Prism Launcher are closed.";
        var best = T.Finished ? PackTune.Best(T.Results, T.Goal) : null;
        var top = T.Results.Count == 0 ? 1 : T.Results.Max(r => r.Average);
        Rows = T.Results.Count == 0 && !T.Running ? [] : [.. T.Steps.Select((s, i) =>
        {
            var r = T.Results.FirstOrDefault(x => x.Step == i);
            return new TuneRow(s.Name, s.Text, r is not null ? "Done" : T.Running && i == T.Step ? "Now" : T.Running ? "Waiting" : "Skipped", r is null ? "" : $"{r.Average:0} FPS", r is null ? "" : $"{r.Low:0} when slowest", r is null ? 0 : 100 * r.Average / top, best is not null && r == best,
                T.Finished && r is not null && i > 0 ? new AsyncRelayCommand(() => UseAsync(s)) : null);
        })];
        (Verdict, Detail) = (null, null);
        if (!T.Finished || T.Running || T.Results.Count == 0) return;
        var first = T.Results[0];
        if (best is null) (Verdict, Detail) = PackTune.Reaches(first, T.Goal) ? ("It is fast enough as it is", $"{first.Average:0} FPS with your own settings. There is no reason to make the picture worse.") : ("None of these made a real difference", $"{first.Average:0} FPS before, {T.Results.Max(r => r.Average):0} at best. The processor, a shader or a single heavy mod is the more likely limit.");
        else (Verdict, Detail) = ($"{Controls.Words.Say(T.Steps[best.Step].Name)}: {best.Average:0} FPS instead of {first.Average:0}", PackTune.Reaches(best, T.Goal) ? "It is the first that was fast enough, so it costs the least of the picture. Your old settings stay until you press Use these." : "None of them reached your goal, and this one came closest. Your old settings stay until you press Use these.");
    }

    [RelayCommand]
    private async Task StartAsync()
    {
        if (Pack is not { } p || !CanStart || T.Running) return;
        if (S.Library.Running.Any(r => r.Game.Id == p.Game.Id)) { S.Toasts.Show($"Close {p.Game.Title} first", "Minecraft writes its own settings when it closes, so the change would be lost.", ToastKind.Error); return; }
        var joins = World?.Folder is not null;
        if (!await S.Dialogs.ConfirmAsync($"Tune {p.Game.Title}?", "SleekHub changes some settings, opens Minecraft, counts for a minute and asks you to close it. Then comes the next try. It never closes the game itself.", "Start", items: [.. _steps.Select(s => $"{Controls.Words.Say(s.Name)}: {Controls.Words.Say(s.Text)}")],
            note: (joins ? "The world is really opened and time passes in it, so take one where nothing can happen to you. " : "Use a world where nothing can happen to you. ") + "Your settings come back at the end, also if you stop.")) return;
        _ = T.RunAsync(p, World?.Folder, Goal, _steps, spec => Shell.Actions.PlayAsync(p.Game, spec));
    }
    [RelayCommand] private void Stop() => T.Stop();

    private async Task UseAsync(TuneStep step)
    {
        if (T.Pack is not { } p || T.Running) return;
        if (T.Owes || S.Library.Running.Any(r => r.Game.Id == p.Game.Id)) { S.Toasts.Show("Close Minecraft and Prism Launcher first", "They would write their own copy of these settings back.", ToastKind.Error); return; }
        var inst = step.MemoryMb is null ? null : (await Task.Run(() => S.Minecraft.FindPrism(p.Game)))?.Instance.Dir;
        if (inst is not null && PackMemoryViewModel.PrismOpen(S)) return;
        var before = T.Before;
        MemoryBefore? memory = null;
        try
        {
            await Task.Run(() =>
            {
                SameSettings.SetLines(p.Target.GameDir, PackTune.Lines(before, step, false));
                if (inst is not null) memory = PackMemory.Set(inst, step.MemoryMb!.Value);
            });
            S.Log.Info($"Modpack tuner: {step.Name} is used in {p.Game.Title}");
            S.Toasts.Show($"{p.Game.Title} uses these settings now", null, ToastKind.Success, "Put back", () =>
            {
                if (S.Library.Running.Any(r => r.Game.Id == p.Game.Id)) { S.Toasts.Show("Close Minecraft first", "It writes its own settings when it closes, so the change would be lost.", ToastKind.Error); return; }
                if (inst is not null && PackMemoryViewModel.PrismOpen(S)) return;
                Shell.Actions.Try(() => PackTune.Settle(new TuneDebt(p.Game.Id, p.Target.GameDir, inst, before, memory)), "The setting was not put back");
            });
        }
        catch (Exception e) when (SafeIo.IsExpected(e)) { S.Log.Error("Modpack tuner", e); S.Toasts.Error("The setting was not changed", e); }
    }
}
