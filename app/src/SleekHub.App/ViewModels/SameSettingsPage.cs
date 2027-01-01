using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SleekHub.App.Services;
using SleekHub.Core;
using SleekHub.Core.Minecraft;

namespace SleekHub.App.ViewModels;

public sealed partial class SameTarget(MatchInstall m, bool on, SameSettingsViewModel owner) : ObservableObject
{
    public MatchInstall Pack => m;
    public string Name => m.Game.Title;
    [ObservableProperty] public partial bool On { get; set; } = on;
    partial void OnOnChanged(bool value) => owner.Turned(this);
    [ObservableProperty] public partial string Text { get; set; } = "";
    public SettingPlan? Plan { get; set; }
}

/// <summary>Carries keys, options and servers from one modpack to the others.</summary>
public sealed partial class SameSettingsViewModel : PageViewModel
{
    public override string Title => "Same settings everywhere";
    public override string Section { get; }
    [ObservableProperty] public partial IReadOnlyList<MatchInstall> Packs { get; private set; } = [];
    [ObservableProperty] public partial MatchInstall? From { get; set; }
    [ObservableProperty] public partial IReadOnlyList<SameTarget> Targets { get; private set; } = [];
    [ObservableProperty] public partial string? Nothing { get; private set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanApply))] public partial bool Busy { get; private set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanApply))] public partial int Changes { get; private set; }
    [ObservableProperty] public partial string Summary { get; private set; } = "";
    public bool CanApply => !Busy && Changes > 0;
    public bool CanUndo => S.PackSettings.Last.Count > 0;
    public IReadOnlyList<Toggle> Parts { get; }
    public bool Keep { get => S.Settings.Current.SameSettings; set { S.Settings.Update(s => s.SameSettings = value); OnPropertyChanged(); } }
    private SettingPart Chosen => (SettingPart)S.Settings.Current.SameSettingsParts;

    public SameSettingsViewModel(ShellViewModel shell) : base(shell)
    {
        Section = shell.Page?.Section ?? "Tools";
        Toggle P(string name, string text, SettingPart p) => new(name, text, () => (Chosen & p) != 0, v => { S.Settings.Update(s => s.SameSettingsParts = (int)(v ? Chosen | p : Chosen & ~p)); _ = PlanAsync(); });
        Parts = [P("Keys", "Every key, also of mods that both packs have.", SettingPart.Keys), P("Mouse and movement", "Sensitivity, inverted mouse, holding or pressing to sneak and sprint.", SettingPart.Mouse), P("Sound", "The volume of everything, subtitles and the narrator.", SettingPart.Sound),
            P("Picture", "Field of view, size of the menus, distance, frame limit and the rest of the video settings.", SettingPart.Picture), P("Language, chat and skin", "The language, how the chat looks and which parts of your skin show.", SettingPart.Chat), P("Servers", "Servers that are missing are added to the list. None is removed.", SettingPart.Servers)];
    }

    public override void Enter() => _ = LoadAsync();
    private async Task LoadAsync()
    {
        var packs = await Task.Run(() => S.PackSettings.Find().Where(p => SameSettings.HasSettings(p.Target.GameDir)).ToList());
        Packs = packs;
        Nothing = packs.Count switch { 0 => "No Minecraft installation with settings was found. Minecraft writes them when it is opened for the first time.", 1 => "Only one Minecraft installation has settings so far. Open another one once, and it shows up here.", _ => null };
        From = packs.FirstOrDefault(p => p.Target.GameDir.Equals(From?.Target.GameDir ?? S.Settings.Current.SameSettingsFrom, StringComparison.OrdinalIgnoreCase)) ?? packs.FirstOrDefault();
    }
    partial void OnFromChanged(MatchInstall? value)
    {
        if (value is null) return;
        if (S.Settings.Current.SameSettingsFrom != value.Target.GameDir) S.Settings.Update(s => s.SameSettingsFrom = value.Target.GameDir);
        var not = S.Settings.Current.SameSettingsNot;
        Targets = [.. Packs.Where(p => p != value).Select(p => new SameTarget(p, !not.Contains(p.Target.GameDir, StringComparer.OrdinalIgnoreCase), this))];
        _ = PlanAsync();
    }
    internal void Turned(SameTarget t)
    {
        S.Settings.Update(s => { s.SameSettingsNot.RemoveWhere(d => d.Equals(t.Pack.Target.GameDir, StringComparison.OrdinalIgnoreCase)); if (!t.On) s.SameSettingsNot.Add(t.Pack.Target.GameDir); });
        Sum();
    }

    private int _round;
    private async Task PlanAsync()
    {
        if (From is not { } from) return;
        var (round, parts, targets) = (++_round, Chosen, Targets);
        try
        {
            var plans = await Task.Run(() => targets.Select(t => SameSettings.Plan(PackSettings.Dir(from), PackSettings.Dir(t.Pack), parts)).ToList());
            if (round != _round) return;
            foreach (var (t, p) in targets.Zip(plans))
            {
                t.Plan = p;
                t.Text = p.Count == 0 ? "Already the same" : string.Join("  ·  ", new[] { p.Lines.Count > 0 ? Format.Count(p.Lines.Count, "setting") : null, p.Servers.Count > 0 ? Format.Count(p.Servers.Count, "server") : null }.OfType<string>());
            }
        }
        catch (Exception e) when (SafeIo.IsExpected(e) || e is InvalidDataException) { S.Log.Error("Same settings", e); foreach (var t in targets) (t.Plan, t.Text) = (null, "Its settings could not be read"); }
        Sum();
    }
    private void Sum()
    {
        Changes = Targets.Count(t => t is { On: true, Plan.Count: > 0 });
        Summary = Targets.Count == 0 ? "" : Changes == 0 ? "Nothing to change" : Changes == 1 ? "One modpack will change" : $"{Changes} modpacks will change";
    }

    [RelayCommand]
    private async Task ApplyAsync()
    {
        if (!CanApply || From is not { } from) return;
        var open = await Task.Run(S.PackSettings.Open);
        var todo = Targets.Where(t => t is { On: true, Plan.Count: > 0 }).ToList();
        if (todo.FirstOrDefault(t => open.Contains(t.Pack.Target.GameDir.ToUpperInvariant())) is { } o) { S.Toasts.Show($"Close {o.Name} first", "Minecraft writes its own settings when it closes, so the change would be lost.", ToastKind.Error); return; }
        if (!await S.Dialogs.ConfirmAsync($"Use the settings of {from.Game.Title}?", "Only settings that both modpacks have are changed, in the game's own options file. The files as they were are kept.", "Change them", items: [.. todo.Select(t => $"{t.Name}: {t.Text}")])) return;
        Busy = true;
        var undo = new List<SettingUndo>();
        try { await Task.Run(() => { foreach (var t in todo) undo.Add(S.PackSettings.Apply(t.Plan!)); }); S.Toasts.Show(todo.Count == 1 ? "One modpack has the same settings now" : $"{todo.Count} modpacks have the same settings now", null, ToastKind.Success); }
        catch (Exception e) when (SafeIo.IsExpected(e) || e is InvalidDataException) { S.Log.Error("Same settings", e); S.Toasts.Error("Not everything was changed", e); }
        finally { Busy = false; }
        S.PackSettings.Last = undo;
        OnPropertyChanged(nameof(CanUndo));
        await PlanAsync();
    }
    [RelayCommand]
    private async Task UndoAsync()
    {
        if (Busy || S.PackSettings.Last is not { Count: > 0 } undo) return;
        var open = await Task.Run(S.PackSettings.Open);
        if (undo.Any(u => open.Contains(u.GameDir.ToUpperInvariant()))) { S.Toasts.Show("Close Minecraft first", "It writes its own settings when it closes, so the change would be lost.", ToastKind.Error); return; }
        try { foreach (var u in undo) SameSettings.PutBack(u); S.PackSettings.Last = []; S.Toasts.Show("The old settings are back", null, ToastKind.Success); }
        catch (Exception e) when (SafeIo.IsExpected(e)) { S.Log.Error("Same settings", e); S.Toasts.Error("The old settings were not put back", e); }
        OnPropertyChanged(nameof(CanUndo));
        await PlanAsync();
    }
}
