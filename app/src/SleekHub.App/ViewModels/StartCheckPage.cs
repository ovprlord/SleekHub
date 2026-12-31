using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SleekHub.App.Services;
using SleekHub.Core;
using SleekHub.Core.Data;
using SleekHub.Core.Games;
using SleekHub.Platform;

namespace SleekHub.App.ViewModels;

public sealed record StartItem(string Title, string Text, string Icon, bool Bad, string? Button, IRelayCommand? Go, string? Button2 = null, IRelayCommand? Go2 = null);

/// <summary>Looks for the reasons a game does not open. It reads and explains; every fix is a button the user presses.</summary>
public sealed partial class StartCheckViewModel(ShellViewModel shell, Game? first = null) : PageViewModel(shell)
{
    public override string Title => "Why won't it start?";
    public override string Section { get; } = shell.Page?.Section ?? "Tools";
    [ObservableProperty] public partial IReadOnlyList<Game> Games { get; private set; } = [];
    [ObservableProperty] public partial Game? Game { get; set; }
    [ObservableProperty] public partial bool Busy { get; private set; }
    [ObservableProperty] public partial IReadOnlyList<StartItem> Items { get; private set; } = [];
    [ObservableProperty] public partial string? Verdict { get; private set; }
    [ObservableProperty] public partial string? Detail { get; private set; }
    private CancellationTokenSource _cts = new();

    public override void Enter()
    {
        if (Games.Count > 0) { if (Game is not null) _ = LookAsync(); return; }
        Games = [.. S.Library.Games.Where(g => !g.Hidden || g.Id == first?.Id).OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase)];
        Game = first is null ? null : Games.FirstOrDefault(g => g.Id == first.Id);
    }
    public override void Leave() => _cts.Cancel();
    partial void OnGameChanged(Game? value) { if (value is not null) _ = LookAsync(); }

    [RelayCommand]
    private async Task LookAsync()
    {
        if (Game is not { } chosen) return;
        _cts.Cancel();
        var ct = (_cts = new()).Token;
        (Busy, Items, Verdict, Detail) = (true, [], null, null);
        try
        {
            var g = S.Library.Games.FirstOrDefault(x => x.Id == chosen.Id) ?? chosen;
            // Only links go through a launcher. A few of those belong to Windows itself.
            var needs = g.Launch.Kind == LaunchKind.Uri && g.Platform is not (GamePlatform.Minecraft or GamePlatform.Manual or GamePlatform.Other or GamePlatform.Xbox or GamePlatform.Roblox);
            var there = !needs || S.Library.LastScanUtc is null || S.Library.Launchers.Any(l => l.Platform == g.Platform);
            var l = await Task.Run(() =>
            {
                var crash = CrashesViewModel.Find(Shell, [g]).Items.FirstOrDefault();
                var facts = StartFactsReader.Read(g, there, crash is not null && DateTime.UtcNow - crash.AtUtc < TimeSpan.FromDays(7) ? $"{crash.Reason}, {Format.Ago(crash.AtUtc)}. {crash.Meaning}" : null, ct);
                return StartCheck.Run(g, facts, S.Paths, p => { try { return Path.GetPathRoot(p) is { Length: > 0 } r && new DriveInfo(r) is { IsReady: true } d ? (d.AvailableFreeSpace, d.TotalSize) : null; } catch (Exception e) when (SafeIo.IsExpected(e)) { return null; } }, ct);
            }, ct);
            if (ct.IsCancellationRequested) return;
            Items = [.. l.Select(f => Make(g, f))];
            var sure = l.Count(f => f.Weight == 2);
            Verdict = sure == 1 ? "One thing stops it" : sure > 1 ? $"{sure} things can stop it" : l.Any(f => f.Weight == 1) ? "Nothing certain, but look at this" : "Nothing wrong was found";
            Detail = sure + l.Count(f => f.Weight == 1) > 0 ? "Start at the top, then try the game again."
                : g.Platform is GamePlatform.Steam or GamePlatform.Epic or GamePlatform.Gog ? "Its files, Windows' packages and the drive look fine. Restart the PC, then let the launcher check the game's files."
                : "Its files, Windows' packages and the drive look fine. Restart the PC and try once more.";
        }
        catch (OperationCanceledException) { return; }
        catch (Exception e) when (SafeIo.IsExpected(e)) { S.Log.Error("Start check", e); (Verdict, Detail) = ("The check did not finish", e.Message); }
        if (!ct.IsCancellationRequested) Busy = false;
    }

    private StartItem Make(Game g, StartFinding f)
    {
        RelayCommand Web(string url) => new(() => Shell.Actions.Try(() => GameLauncher.OpenUri(url), "The page did not open"));
        RelayCommand Do(Action a) => new(() => Shell.Actions.Try(a, "It did not open"));
        var launcher = S.Library.Launchers.FirstOrDefault(l => l.Platform == g.Platform);
        (string?, IRelayCommand?, string?, IRelayCommand?) b = f.Fix switch
        {
            StartFix.VisualCpp => ("Get it from Microsoft", Web(f.Target == "x86" ? "https://aka.ms/vs/17/release/vc_redist.x86.exe" : "https://aka.ms/vs/17/release/vc_redist.x64.exe"), null, null),
            StartFix.OldVisualCpp => ("Get it from Microsoft", Web("https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist"), null, null),
            StartFix.DirectX => ("Get it from Microsoft", Web("https://www.microsoft.com/download/details.aspx?id=8109"), null, null),
            StartFix.Verify when g.PlatformId.Length > 0 && g.PlatformId.All(char.IsAsciiDigit) => ("Check the files in Steam", Do(() => GameLauncher.OpenUri("steam://validate/" + g.PlatformId)), null, null),
            StartFix.Reinstall or StartFix.Launcher when launcher is null => MoveKit.LauncherPage(g.Platform) is { } page ? ("Get the launcher", Web(page), null, null) : default,
            StartFix.Reinstall when MoveKit.InstallLink(new(g.Title, g.Platform, g.PlatformId, null)) is { } link => ("Install it", Do(() => GameLauncher.OpenUri(link)), null, null),
            StartFix.Verify or StartFix.Launcher or StartFix.Reinstall => ("Open the launcher", Do(() => GameLauncher.Launch(launcher!.Launch)), null, null),
            StartFix.OpenFolder when Directory.Exists(g.InstallDir) => ("Open the folder", Do(() => Platform.Shell.OpenFolder(g.InstallDir!)), "Edit details", new AsyncRelayCommand(() => Shell.Actions.EditAsync(g))),
            StartFix.OpenFolder => ("Edit details", new AsyncRelayCommand(() => Shell.Actions.EditAsync(g)), null, null),
            StartFix.FreeSpace => ("Free up space", new RelayCommand(() => Shell.Navigate("Cleanup")), "Storage advisor", new RelayCommand(() => Shell.Open(new SpaceAdviceViewModel(Shell)))),
            StartFix.CrashNotes => ("What to try", new RelayCommand(() => Shell.Open(new CrashesViewModel(Shell, g))), null, null),
            StartFix.ModCheck => ("Check the modpack", new RelayCommand(() => Shell.Open(new PackHealthViewModel(Shell, g))), null, null),
            StartFix.Properties when f.Target is { } file => ("Open Properties", Do(() => StartFactsReader.ShowProperties(file)), null, null),
            StartFix.SecurityHistory => ("Open Windows Security", Do(() => GameLauncher.OpenUri("ms-settings:windowsdefender")), null, null),
            StartFix.TaskManager => ("Open Task Manager", Do(StartFactsReader.OpenTaskManager), null, null),
            _ => default,
        };
        return new(f.Title, f.Text, f.Weight == 2 ? "circle-x" : f.Weight == 1 ? "triangle-alert" : "info", f.Weight == 2, b.Item1, b.Item2, b.Item3, b.Item4);
    }
    [RelayCommand] private Task Play() => Game is { } g ? Shell.Actions.PlayAsync(g) : Task.CompletedTask;
}
