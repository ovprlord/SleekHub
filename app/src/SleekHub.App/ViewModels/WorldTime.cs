using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SleekHub.App.Services;
using SleekHub.Core;
using SleekHub.Core.Games;
using SleekHub.Core.Minecraft;
using SleekHub.Platform;

namespace SleekHub.App.ViewModels;

public sealed record TimeWorld(string Name, string Pack, Game Game, string GameDir, string Folder)
{
    public string Label => $"{Name}  ({Pack})";
    public string Dir => Path.Combine(GameDir, "saves", Folder);
}
/// <param name="Backup">Null is the world as it is now.</param>
public sealed partial class TimePoint(WorldBackup? backup) : ObservableObject
{
    public WorldBackup? Backup => backup;
    public string When => backup is null ? "Now" : $"{backup.CreatedUtc.ToLocalTime():dddd d MMMM, HH:mm}";
    public string Details => backup is null ? "Your world as it is" : string.Join("  ·  ", Format.Ago(backup.CreatedUtc), Format.Bytes(backup.SizeBytes), backup.BeforeChange ? "Before a change" : backup.Automatic ? "Made by itself" : "Made by you");
    [ObservableProperty] public partial string? Built { get; set; }
}

/// <summary>Old backups of a world, each with its map. Going back always adds a new world, so nothing is overwritten.</summary>
public sealed partial class WorldTimeViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "World time machine";
    public override string Section { get; } = shell.Page?.Section ?? "Tools";
    [ObservableProperty] public partial IReadOnlyList<TimeWorld> Worlds { get; private set; } = [];
    [ObservableProperty] public partial TimeWorld? World { get; set; }
    [ObservableProperty] public partial IReadOnlyList<TimePoint> Points { get; private set; } = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsBackup))] public partial TimePoint? Point { get; set; }
    public bool IsBackup => Point?.Backup is not null;
    [ObservableProperty] public partial WorldMap? Map { get; private set; }
    [ObservableProperty] public partial string? Nothing { get; private set; }
    [ObservableProperty] public partial string? NoWorlds { get; private set; }
    [ObservableProperty] public partial bool NoBackups { get; private set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Ready))] public partial string? Busy { get; private set; }
    public bool Ready => Busy is null;
    public bool Automatic { get => S.Settings.Current.BackUpWorldsAfterPlaying; set { S.Settings.Update(s => s.BackUpWorldsAfterPlaying = value); OnPropertyChanged(); } }
    public bool Before { get => S.Settings.Current.BackUpWorldsBeforeChanges; set { S.Settings.Update(s => s.BackUpWorldsBeforeChanges = value); OnPropertyChanged(); } }
    public bool Older { get => S.Settings.Current.KeepOlderWorlds; set { S.Settings.Update(s => s.KeepOlderWorlds = value); OnPropertyChanged(); } }

    private CancellationTokenSource _cts = new();
    private string? _temp;

    public override void Enter() => _ = LoadAsync();
    public override void Leave() { _cts.Cancel(); Map = null; Tidy(); }

    private async Task LoadAsync()
    {
        var games = S.Library.Games.Where(g => g is { Hidden: false, Installed: true, Platform: GamePlatform.Prism or GamePlatform.Minecraft }).ToList();
        var l = await Task.Run(() => games.Select(g => (Game: g, Target: S.Minecraft.Resolve(g))).Where(x => x.Target is not null).DistinctBy(x => x.Target!.GameDir, StringComparer.OrdinalIgnoreCase)
            .SelectMany(x => PrismService.ReadGameDir(x.Target!.GameDir, default).Worlds.Select(w => (w.LastPlayedUtc, W: new TimeWorld(w.Name, x.Game.Title, x.Game, x.Target.GameDir, w.FolderName))))
            .OrderByDescending(x => x.LastPlayedUtc ?? DateTime.MinValue).Select(x => x.W).ToList());
        var before = World;
        (Worlds, NoWorlds) = (l, l.Count == 0 ? "No Minecraft worlds were found." : null);
        World = l.FirstOrDefault(w => w == before) ?? l.FirstOrDefault();
        if (World is not null && Points.Count > 0) Show(null); // the page was left and opened again
    }
    partial void OnWorldChanged(TimeWorld? value) => Show(null);
    private void Show(string? pick)
    {
        if (World is not { } w) { Points = []; return; }
        var l = S.Worlds.List(w.GameDir, w.Folder);
        Point = null;
        Points = [new(null), .. l.Select(b => new TimePoint(b))];
        NoBackups = l.Count == 0;
        Point = Points.FirstOrDefault(p => p.Backup?.Path == pick && pick is not null) ?? Points[0];
    }

    partial void OnPointChanged(TimePoint? value) => _ = OpenAsync(value);
    private async Task OpenAsync(TimePoint? p)
    {
        _cts.Cancel();
        var ct = (_cts = new()).Token;
        (Map, Nothing) = (null, null);
        Tidy();
        if (p is null || World is not { } w) return;
        try
        {
            var dir = w.Dir;
            if (p.Backup is { } b)
            {
                Nothing = "Opening the backup…";
                dir = _temp = Path.Combine(Path.GetTempPath(), "sleekhub-map-" + Guid.NewGuid().ToString("N"));
                var to = dir;
                await Task.Run(() => WorldBackups.UnpackMap(b, to, ct), ct);
                if (p.Built is null)
                {
                    var n = await Task.Run(() => WorldBackups.ChunksChangedSince(b, w.Dir, ct), ct);
                    p.Built = n == 0 ? "The land is the same as now" : $"{Format.Count(n, "chunk")} changed since";
                }
            }
            if (ct.IsCancellationRequested) return;
            var map = await Task.Run(() => WorldMap.Open(dir, "Overworld"), ct);
            if (ct.IsCancellationRequested) return;
            if (map.Regions.Count == 0) { Nothing = "There is no land in here that SleekHub can draw."; return; }
            (Map, Nothing) = (map, null);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (SafeIo.IsExpected(e) || e is InvalidDataException) { S.Log.Error("World time machine", e); if (!ct.IsCancellationRequested) Nothing = "This backup could not be opened. " + e.Message; }
    }
    /// <summary>Only folders this page made itself. One that is still being read goes the next time.</summary>
    private void Tidy()
    {
        _temp = null;
        _ = Task.Run(async () =>
        {
            await Task.Delay(1000);
            foreach (var d in Directory.EnumerateDirectories(Path.GetTempPath(), "sleekhub-map-*"))
                if (d != _temp) try { Directory.Delete(d, true); } catch (Exception e) when (SafeIo.IsExpected(e)) { }
        });
    }

    private bool Blocked()
    {
        if (World is not { } w || S.Library.Running.All(r => r.Game.Id != w.Game.Id)) return false;
        S.Toasts.Show($"Close {w.Game.Title} first", "A world copied while it is being saved can come out broken.", ToastKind.Error);
        return true;
    }
    private async Task Work(string busy, string failed, Func<IProgress<string>, string?> work)
    {
        if (Busy is not null) return;
        Busy = busy;
        string? pick = null;
        try { pick = await Task.Run(() => work(new Progress<string>(t => OnUi(() => { if (Busy is not null) Busy = t; })))); }
        catch (Exception e) when (SafeIo.IsExpected(e) || e is InvalidDataException or ArgumentException) { S.Log.Error(failed, e); S.Toasts.Error(failed, e); }
        finally { Busy = null; }
        Show(pick);
    }
    [RelayCommand]
    private Task BackUp() => World is not { } w || Blocked() ? Task.CompletedTask : Work("Backing up…", "The world was not backed up", p => S.Worlds.Create(w.GameDir, w.Folder, false, p).Path);
    [RelayCommand]
    private async Task Restore()
    {
        if (World is not { } w || Point is not { Backup: { } b } at || Blocked()) return;
        if (!await S.Dialogs.ConfirmAsync($"Go back to {at.When}?", "The backup is added as a new world next to the one you have. Your world now stays as it is.", "Bring it back")) return;
        await Work("Restoring…", "The world was not restored", progress =>
        {
            var folder = S.Worlds.Restore(b, w.GameDir);
            OnUi(() => S.Toasts.Show("The old world is back", $"Minecraft shows both under the same name. The old one is in the folder “{folder}”.", ToastKind.Success, "Play", () => _ = Shell.Actions.PlayAsync(w.Game)));
            return b.Path;
        });
        await LoadAsync();
    }
    [RelayCommand]
    private async Task Delete()
    {
        if (Point is not { Backup: { } b } at || !await S.Dialogs.ConfirmAsync("Delete this backup?", $"The backup from {at.When} goes to the Recycle Bin.", "Delete")) return;
        Shell.Actions.Try(() => Platform.Shell.MoveToRecycleBin(b.Path), "The backup was not deleted");
        Show(null);
    }
}
