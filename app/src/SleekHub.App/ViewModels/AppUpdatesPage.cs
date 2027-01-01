using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SleekHub.App.Services;
using SleekHub.Core;
using SleekHub.Core.Apps;
using SleekHub.Platform;

namespace SleekHub.App.ViewModels;

public sealed partial class AppUpdateItem(AppUpdate u, AppUpdatesViewModel owner) : ObservableObject
{
    public AppUpdate Update => u;
    public string Name => u.Name;
    public string Versions => $"{u.Now}  →  {u.New}";
    [ObservableProperty] public partial bool Chosen { get; set; }
    partial void OnChosenChanged(bool value) => owner.Count();
    /// <summary>What happened to it, or what is happening.</summary>
    [ObservableProperty] public partial string? Status { get; set; }
    [ObservableProperty] public partial bool Working { get; set; }
    [ObservableProperty] public partial bool Done { get; set; }
    [RelayCommand] private void Skip() => owner.Skip(this);
}
/// <param name="Again">Puts it back into the list, for one the user hid.</param>
public sealed record AppLeftItem(string Name, string Why, IRelayCommand? Again);

/// <summary>Programs with a newer version, from Windows' own package manager. Nothing is updated before the user chose it and said yes.</summary>
public sealed partial class AppUpdatesViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Update your apps";
    public override string Section { get; } = shell.Page?.Section ?? "Tools";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Idle), nameof(CanUpdate), nameof(CanStop))] public partial string? Busy { get; private set; }
    public bool Idle => Busy is null;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanStop))] public partial bool Updating { get; private set; }
    [ObservableProperty] public partial IReadOnlyList<AppUpdateItem> Items { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<AppLeftItem> Left { get; private set; } = [];
    [ObservableProperty] public partial string? Verdict { get; private set; }
    [ObservableProperty] public partial string? Detail { get; private set; }
    [ObservableProperty] public partial string? Problem { get; private set; }
    [ObservableProperty] public partial bool Missing { get; private set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanUpdate), nameof(ButtonText))] public partial int Chosen { get; private set; }
    public bool CanUpdate => Idle && Chosen > 0;
    public bool CanStop => Updating && !_stop;
    public string ButtonText => Chosen > 0 ? $"Update {Format.Count(Chosen, "app")}" : "Update";
    private IReadOnlyList<AppUpdate> _found = [];
    private CancellationTokenSource _cts = new();
    private bool _stop;

    public override void Enter() { if (Verdict is null && Problem is null) _ = CheckAsync(); }
    public override void Leave() { if (!Updating) _cts.Cancel(); }
    internal void Count() => Chosen = Items.Count(i => i is { Chosen: true, Done: false });

    [RelayCommand]
    private async Task CheckAsync()
    {
        if (Busy is not null) return;
        (Verdict, Detail, Problem, Items, Left, Missing) = (null, null, null, [], [], false);
        Count();
        if (WinGet.Find(S.Paths) is not { } exe) { (Missing, Problem) = (true, "This page uses WinGet, which is part of the App Installer from Microsoft. It is missing on this PC."); return; }
        Busy = "Asking WinGet which apps have a newer version. This can take half a minute.";
        var ct = (_cts = new()).Token;
        try { _found = await Task.Run(() => WinGet.ListAsync(exe, ct), ct); Fill(); }
        catch (OperationCanceledException) { }
        catch (Exception e) when (SafeIo.IsExpected(e)) { S.Log.Error("App updates", e); Problem = e.Message; }
        finally { Busy = null; }
    }

    private void Fill()
    {
        var hidden = S.Settings.Current.AppsLeftAlone;
        Items = [.. _found.Where(u => u.LeftOut is null && !hidden.Contains(u.Id)).Select(u => new AppUpdateItem(u, this))];
        Left = [.. _found.Where(u => u.LeftOut is null && hidden.Contains(u.Id)).Select(u => new AppLeftItem(u.Name, "You do not want updates for it here.", new RelayCommand(() => { S.Settings.Update(s => s.AppsLeftAlone.Remove(u.Id)); Fill(); }, () => Idle))),
            .. _found.Where(u => u.LeftOut is not null).Select(u => new AppLeftItem(u.Name, u.LeftOut!, null))];
        Headline();
        Count();
    }
    private void Headline()
    {
        var open = Items.Count(i => !i.Done);
        Verdict = open == 0 ? "Your apps are up to date" : open == 1 ? "One app has a newer version" : $"{open} apps have a newer version";
        Detail = open == 0 ? "WinGet knows about most common programs, but not every one." : "Choose the ones you want. Each comes from its own maker.";
    }
    internal void Skip(AppUpdateItem i) { if (!Idle) return; S.Settings.Update(s => s.AppsLeftAlone.Add(i.Update.Id)); Fill(); }
    [RelayCommand] private void ChooseAll() { var on = Items.Any(i => i is { Chosen: false, Done: false }); foreach (var i in Items.Where(i => !i.Done)) i.Chosen = on; }
    [RelayCommand] private void Stop() { _stop = true; OnPropertyChanged(nameof(CanStop)); }
    [RelayCommand] private void GetInstaller() => Shell.Actions.Try(() => GameLauncher.OpenUri("ms-windows-store://pdp/?ProductId=9NBLGGH4NNS1"), "The Microsoft Store did not open");

    [RelayCommand]
    private async Task UpdateAsync()
    {
        if (!CanUpdate || WinGet.Find(S.Paths) is not { } exe) return;
        if (S.Library.Running.Count > 0) { S.Toasts.Show("Close your game first", "Installing programs would slow it down.", ToastKind.Error); return; }
        var todo = Items.Where(i => i is { Chosen: true, Done: false }).ToList();
        if (!await S.Dialogs.ConfirmAsync($"Update {Format.Count(todo.Count, "app")}?", "WinGet downloads each new version, checks that it is the right file and runs its installer. Windows may ask for permission, and an app that is open may close. Save your work first.", "Update", items: [.. todo.Select(i => $"{i.Name}  {i.Versions}")], note: "SleekHub cannot go back to the old version afterwards.")) return;
        (Updating, _stop) = (true, false);
        int good = 0, failed = 0;
        var restart = false;
        try
        {
            foreach (var i in todo)
            {
                if (_stop) break;
                (Busy, i.Working, i.Status) = ($"Updating {i.Name}, {good + failed + 1} of {todo.Count}", true, null);
                try
                {
                    var code = await Task.Run(() => WinGet.UpdateAsync(exe, i.Update.Id));
                    var why = AppUpdates.Failure(code);
                    S.Log.Info($"WinGet: {i.Update.Id} {i.Update.Now} to {i.Update.New}: {(why is null ? "done" : $"{why} ({unchecked((uint)code):X})")}");
                    restart |= AppUpdates.NeedsRestart(code);
                    (i.Done, i.Status) = (why is null, why ?? (AppUpdates.NeedsRestart(code) ? "Done after you restart your PC" : "Updated"));
                    if (why is null) good++; else failed++;
                }
                catch (Exception e) when (SafeIo.IsExpected(e)) { S.Log.Error("App update", e); i.Status = e.Message; failed++; }
                finally { (i.Working, i.Chosen) = (false, false); }
            }
        }
        finally { (Busy, Updating) = (null, false); Count(); Headline(); }
        _found = [.. _found.Where(u => !todo.Any(i => i.Done && i.Update.Id == u.Id))];
        S.Toasts.Show(failed == 0 ? $"{Format.Count(good, "app")} updated" : $"{good} updated, {failed} not", restart ? "Restart your PC to finish." : failed > 0 ? "The list says why." : null, failed == 0 ? ToastKind.Success : ToastKind.Error);
    }
}
