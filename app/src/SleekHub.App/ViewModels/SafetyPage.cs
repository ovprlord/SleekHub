using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SleekHub.App.Services;
using SleekHub.Core;
using SleekHub.Core.Minecraft;
using SleekHub.Core.Mods;
using SleekHub.Platform;

namespace SleekHub.App.ViewModels;

/// <summary>Compares the mods of every modpack with what their sites say about them today.</summary>
public sealed partial class ModSafetyViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Mod safety";
    public override string Section { get; } = shell.Page?.Section ?? "Tools";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Idle))] public partial string? Busy { get; private set; }
    public bool Idle => Busy is null;
    [ObservableProperty] public partial string? Verdict { get; private set; }
    [ObservableProperty] public partial string? Detail { get; private set; }
    [ObservableProperty] public partial string? Problem { get; private set; }
    [ObservableProperty] public partial bool Fine { get; private set; }
    [ObservableProperty] public partial IReadOnlyList<HealthItem> Items { get; private set; } = [];
    public bool Weekly { get => S.Settings.Current.CheckMods; set { S.Settings.Update(s => s.CheckMods = value); OnPropertyChanged(); } }
    private CancellationTokenSource _cts = new();

    public override void Enter() { if (Verdict is null) _ = CheckAsync(); }
    public override void Leave() => _cts.Cancel();

    [RelayCommand]
    private async Task CheckAsync()
    {
        if (Busy is not null) return;
        var ct = (_cts = new()).Token;
        (Busy, Verdict, Detail, Problem, Fine, Items) = ("Looking for modpacks…", null, null, null, false, []);
        try
        {
            var packs = await S.ModSafety.RunAsync(new Progress<string>(t => { if (Busy is not null && !ct.IsCancellationRequested) Busy = t; }), ct);
            var all = packs.SelectMany(p => p.Report.Findings.Select(f => (p.Pack, Found: f))).ToList();
            // The same file in five packs is one thing to read about.
            Items = [.. all.Where(x => x.Found.Kind != SafetyKind.Unknown).GroupBy(x => (x.Found.Kind, x.Found.Title)).OrderByDescending(g => g.Max(x => x.Found.Weight)).ThenBy(g => g.Key.Kind).Select(g => Make([.. g]))];
            Problem = packs.Select(p => p.Report.Problem).FirstOrDefault(p => p is not null);
            // "No site knows it" is only true when every site answered.
            if (Problem is null && all.Where(x => x.Found.Kind == SafetyKind.Unknown).ToList() is { Count: > 0 } u)
                Items = [.. Items, new($"{Format.Count(u.DistinctBy(x => x.Found.Mod.FileName).Count(), "file")} no site knows", "Nothing odd was found in these, but nobody vouches for them either. Mods from GitHub and ones you changed yourself are normal here.", "info", false,
                    [.. u.GroupBy(x => x.Found.Mod.FileName).Select(g => new HealthLineItem(g.First().Found.Mod.Name, $"{g.Key}  ·  {string.Join(", ", g.Select(x => x.Pack.Game.Title))}", null))], null, null)];
            var (bad, look, mods, known) = (Items.Count(i => i.Bad), Items.Count(i => i.Icon == "triangle-alert"), packs.Sum(p => p.Report.Checked), packs.Sum(p => p.Report.Known));
            Fine = bad + look == 0 && Problem is null && mods > 0;
            Verdict = packs.Count == 0 ? "No Minecraft installation with a mod loader was found on this PC." : mods == 0 ? "No mods are turned on" : bad > 0 ? bad == 1 ? "One mod should be turned off until you know more" : $"{bad} mods should be turned off until you know more" : look > 0 ? "Nothing bad, but a few mods are worth a look" : Problem is not null ? "The check did not finish" : "Nothing suspicious was found";
            Detail = mods == 0 ? null : Problem is not null ? $"{Format.Count(mods, "mod")} in {Format.Count(packs.Count, "modpack")} looked at, but not every site answered. Try again later." : $"{Format.Count(mods, "mod")} in {Format.Count(packs.Count, "modpack")} checked. {(known == 1 ? "One is" : $"{known} are")} exactly what Modrinth or CurseForge offers today.";
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is ModException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException || SafeIo.IsExpected(e)) { S.Log.Error("Mod safety", e); (Verdict, Detail) = ("The check did not finish", e.Message); }
        finally { Busy = null; }
    }

    private HealthItem Make(IReadOnlyList<(MatchInstall Pack, SafetyFinding Found)> l)
    {
        var f = l[0].Found;
        IRelayCommand? page = f.Url is { } u ? new RelayCommand(() => Shell.Actions.Try(() => GameLauncher.OpenUri(u), "The page did not open")) : null;
        return new(f.Title, f.Text, f.Weight == 2 ? "circle-x" : f.Weight == 1 ? "triangle-alert" : "info", f.Weight == 2,
            [.. f.Signs.Select(x => new HealthLineItem(Controls.Words.Say(x), null, null)), .. l.Select((x, i) => new HealthLineItem(x.Pack.Game.Title, x.Found.Mod.FileName, i == 0 ? page : null))],
            f.Weight > 0 ? "Turn it off" : null, f.Weight > 0 ? new AsyncRelayCommand(() => TurnOffAsync(l)) : null);
    }

    private async Task TurnOffAsync(IReadOnlyList<(MatchInstall Pack, SafetyFinding Found)> l)
    {
        if (Busy is not null) return;
        if (l.FirstOrDefault(x => S.Library.Running.Any(r => r.Game.Id == x.Pack.Game.Id)) is { Pack: { } open }) { S.Toasts.Show($"Close {open.Game.Title} first", "Mod files cannot be changed while the game is using them.", ToastKind.Error); return; }
        if (!await S.Dialogs.ConfirmAsync($"Turn off {l[0].Found.Mod.Name}?", "The file stays where it is, but the game no longer loads it. You can turn it on again on the Mods tab. Mods that need it will stop working too.", "Turn it off", items: [.. l.Select(x => x.Pack.Game.Title)])) return;
        try
        {
            await Task.Run(() => { foreach (var x in l) PrismService.SetModEnabled(x.Found.Mod, false); });
            S.Log.Info($"Mod safety: turned off {l[0].Found.Mod.FileName} in {l.Count} modpacks");
            S.Toasts.Show($"{l[0].Found.Mod.Name} is off", null, ToastKind.Success);
        }
        catch (Exception e) when (SafeIo.IsExpected(e)) { S.Log.Error("Mod safety", e); S.Toasts.Error("The mod was not turned off", e); }
        await CheckAsync();
    }
}
