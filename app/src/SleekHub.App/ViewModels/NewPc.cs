using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using SleekHub.App.Services;
using SleekHub.Core;
using SleekHub.Core.Data;
using SleekHub.Core.Games;
using SleekHub.Core.Minecraft;
using SleekHub.Platform;

namespace SleekHub.App.ViewModels;

public sealed partial class MovePick(string name, string details, long bytes, object what, Action changed) : ObservableObject
{
    public string Name => name;
    public string Details => details;
    public long Bytes => bytes;
    public object What => what;
    [ObservableProperty] public partial bool Pick { get; set; } = true;
    [ObservableProperty] public partial string? Result { get; set; }
    partial void OnPickChanged(bool value) => changed();
}
public sealed partial class MoveGameRow(MovedGame g, bool here, NewPcViewModel owner) : ObservableObject
{
    public string Title => g.Title;
    public string Details => string.Join("  ·  ", new[] { PlatformInfo.Name(g.Platform), g.Bytes is > 0 ? Format.Bytes(g.Bytes.Value) : null }.OfType<string>());
    public bool Here => here;
    public string? Button => here ? null : MoveKit.InstallLink(g) is not null ? "Install" : "Get the launcher";
    [RelayCommand] private void Install() => owner.Install(g);
}

/// <summary>Packs everything into one file on the old PC, and unpacks it on the new one. Nothing there is overwritten without a question.</summary>
public sealed partial class NewPcViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Move to a new PC";
    public override string Section { get; } = shell.Page?.Section ?? "Tools";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Packing), nameof(Unpacking))] public partial string Side { get; set; } = "Old";
    public bool Packing => Side == "Old";
    public bool Unpacking => Side == "New";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Ready))] public partial string? Busy { get; private set; }
    public bool Ready => Busy is null;
    [ObservableProperty] public partial IReadOnlyList<MovePick> Saves { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<MovePick> Packs { get; private set; } = [];
    [ObservableProperty] public partial string Summary { get; private set; } = "";
    private MoveList? _mine;
    private Dictionary<string, string> _dirs = [];
    private CancellationTokenSource _cts = new();
    private bool _working;

    public override void Enter() { if (_cts.IsCancellationRequested) _cts = new(); if (_mine is null && Ready) _ = LookAsync(); }
    public override void Leave() { if (!_working) _cts.Cancel(); }

    private async Task LookAsync()
    {
        Busy = "Looking at what can go along…";
        try
        {
            var games = S.Library.Games;
            var ct = _cts.Token;
            (_mine, _dirs) = await Task.Run(() =>
            {
                var packs = S.Prism.FindInstalls().SelectMany(PrismService.ReadInstances).DistinctBy(i => i.Id, StringComparer.OrdinalIgnoreCase).ToList();
                return (S.NewMoveKit().Look(games, packs, DateTime.UtcNow, ct), packs.ToDictionary(p => p.Id, p => p.Dir, StringComparer.OrdinalIgnoreCase));
            }, ct);
            Saves = [.. _mine.Saves.OrderByDescending(s => s.Bytes).Select(s => new MovePick(s.Title, Format.Bytes(s.Bytes), s.Bytes, s, Sum))];
            Packs = [.. _mine.Packs.OrderByDescending(p => p.Bytes).Select(p => new MovePick(p.Name, string.Join("  ·  ", new[] { p.Version, Format.Bytes(p.Bytes) }.Where(x => !string.IsNullOrEmpty(x))), p.Bytes, p, Sum))];
            Sum();
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (SafeIo.IsExpected(e)) { S.Log.Error("New PC", e); S.Toasts.Error("SleekHub could not look through everything", e); }
        finally { Busy = null; }
    }
    private void Sum()
    {
        if (_mine is null) return;
        Summary = $"Your library with {Format.Count(_mine.Games.Count, "game")} to install again, {Format.Count(Saves.Count(s => s.Pick), "save folder")} and {Format.Count(Packs.Count(p => p.Pick), "modpack")}. Up to {Format.Bytes(Saves.Concat(Packs).Where(x => x.Pick).Sum(x => x.Bytes))}.";
    }

    [RelayCommand]
    private async Task Pack()
    {
        if (_mine is null || !Ready) return;
        if (S.Library.Running.Count > 0) { S.Toasts.Show("Close your game first", "Saves copied while a game writes them can come out broken.", ToastKind.Error); return; }
        var d = new SaveFileDialog { Title = "Save everything for the new PC", Filter = "Everything from SleekHub|*" + MoveKit.Extension, FileName = $"SleekHub {DateTime.Now:yyyy-MM-dd}{MoveKit.Extension}" };
        if (d.ShowDialog() != true) return;
        var list = _mine with { MadeUtc = DateTime.UtcNow, Saves = [.. Saves.Where(s => s.Pick).Select(s => (MovedSave)s.What)], Packs = [.. Packs.Where(s => s.Pick).Select(s => (MovedPack)s.What)] };
        await Work("Packing…", "The file was not made", async p =>
        {
            await Task.Run(() => S.NewMoveKit().Save(d.FileName, list, _dirs, p, _cts.Token));
            S.Toasts.Show("Everything is in one file", $"{Format.Bytes(new FileInfo(d.FileName).Length)}. Copy it to the new PC, install SleekHub there and open this page.", ToastKind.Success, "Show file", () => Shell.Actions.Try(() => Platform.Shell.ShowInExplorer(d.FileName), "The folder did not open"));
        });
    }
    [RelayCommand] private void Stop() => _cts.Cancel();

    private async Task Work(string busy, string failed, Func<IProgress<string>, Task> work)
    {
        (Busy, _working) = (busy, true);
        try { await work(new Progress<string>(t => { if (Busy is not null) Busy = t; })); }
        catch (OperationCanceledException) { }
        catch (Exception e) when (SafeIo.IsExpected(e) || e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException) { S.Log.Error(failed, e); S.Toasts.Error(failed, e); }
        finally { (Busy, _working) = (null, false); if (_cts.IsCancellationRequested) _cts = new(); }
    }

    // ---------- on the new PC ----------

    private string? _file;
    private MoveList? _theirs;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFile))] public partial string? FileText { get; private set; }
    public bool HasFile => FileText is not null;
    [ObservableProperty] public partial bool TookLibrary { get; private set; }
    [ObservableProperty] public partial IReadOnlyList<MoveGameRow> Games { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<MovePick> NewSaves { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<MovePick> NewPacks { get; private set; } = [];

    [RelayCommand]
    private async Task Open()
    {
        if (!Ready) return;
        var d = new OpenFileDialog { Title = "Open the file from your old PC", Filter = "Everything from SleekHub|*" + MoveKit.Extension };
        if (d.ShowDialog() != true) return;
        await Work("Opening…", "The file was not opened", async _ =>
        {
            var l = await Task.Run(() => MoveKit.Read(d.FileName));
            (_file, _theirs, TookLibrary) = (d.FileName, l, false);
            FileText = $"Made on {l.MadeUtc.ToLocalTime():d MMMM yyyy}, with {Format.Count(l.Games.Count, "game")}, {Format.Count(l.Saves.Count, "save folder")} and {Format.Count(l.Packs.Count, "modpack")}";
            NewSaves = [.. l.Saves.OrderBy(s => s.Title, StringComparer.CurrentCultureIgnoreCase).Select(s => new MovePick(s.Title, Format.Bytes(s.Bytes), s.Bytes, s, () => { }))];
            NewPacks = [.. l.Packs.OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).Select(s => new MovePick(s.Name, Format.Bytes(s.Bytes), s.Bytes, s, () => { }))];
            ShowGames();
        });
    }
    private void ShowGames()
    {
        if (_theirs is not { } l) return;
        bool Here(MovedGame g) => S.Library.Games.Any(x => x.Installed && x.Platform == g.Platform && x.PlatformId == g.PlatformId);
        Games = [.. l.Games.Select(g => new MoveGameRow(g, Here(g), this)).OrderBy(g => g.Here)];
    }

    [RelayCommand]
    private async Task TakeLibrary()
    {
        if (_file is not { } f || _theirs is not { } l || !Ready) return;
        if (S.Library.Running.Count > 0) { S.Toasts.Show("Close your game first", null, ToastKind.Error); return; }
        if (!await S.Dialogs.ConfirmAsync("Take over the library from your old PC?", "What this SleekHub knows is replaced: games, playtime, themes, pins, lists and notes. Your files and games on this PC stay as they are.", "Take it over",
            note: "A copy of what is here now is kept, so you can go back under Settings, Updates and data. Only use backups you made yourself: they decide what the Play buttons start.")) return;
        await Work("Taking over your library…", "The library was not taken over", async _ =>
        {
            await Task.Run(() =>
            {
                var safe = Path.Combine(S.DataDir, $"before-moving-{DateTime.Now:yyyyMMdd-HHmmss}.sleekhub");
                new DataBackup(S.Database).Save(safe);
                S.NewMoveKit().TakeLibrary(f, l);
            });
            S.Settings.Reload();
            S.Library.Reload();
            TookLibrary = true;
            Busy = "Looking for games on this PC…";
            await S.Library.ScanAsync();
            ShowGames();
            S.Toasts.Show("Your library is here", "Now the saves and modpacks. SleekHub starts the rest of your lists fresh the next time it opens.", ToastKind.Success, "Open again now", () => { try { S.Restart?.Invoke(); } catch (IOException e) { S.Toasts.Error("SleekHub did not open again", e); } });
        });
    }

    [RelayCommand]
    private async Task TakeSaves()
    {
        if (_file is not { } f || _theirs is not { } l || !Ready) return;
        if (!TookLibrary) { S.Toasts.Show("Take over the library first", "The saves belong to games that this SleekHub does not know yet.", ToastKind.Error); return; }
        var some = NewSaves.Where(s => s is { Pick: true, Result: null }).ToList();
        if (some.Count == 0 || !await S.Dialogs.ConfirmAsync($"Put back the saves of {Format.Count(some.Count, "game")}?", "Where a game has no saves here yet, they go into its folder. Where it has some, those stay, and the old ones go into the game's list of backups.", "Put them back")) return;
        await Work("Putting back saves…", "Not all saves were put back", async p =>
        {
            var kit = S.NewMoveKit();
            foreach (var s in some)
            {
                Busy = s.Name;
                try { s.Result = await Task.Run(() => kit.TakeSave(f, l, (MovedSave)s.What, p, _cts.Token)) ? "In place" : "In the game's backups"; }
                catch (Exception e) when (SafeIo.IsExpected(e) || e is InvalidDataException) { S.Log.Error($"Saves of {s.Name}", e); s.Result = e.Message; }
            }
        });
    }
    [RelayCommand]
    private async Task TakePacks()
    {
        if (_file is not { } f || !Ready) return;
        var prism = await Task.Run(() => S.Prism.FindInstalls().FirstOrDefault(i => i.Flavor == PrismFlavor.Prism) ?? S.Prism.FindInstalls().FirstOrDefault());
        if (prism is null) { S.Toasts.Show("Prism Launcher is not here yet", "Install it and open it once. Then the modpacks have a place to go.", ToastKind.Error, "Get Prism", () => Shell.Actions.Try(() => GameLauncher.OpenUri("https://prismlauncher.org/download/"), "The page did not open")); return; }
        var some = NewPacks.Where(s => s is { Pick: true, Result: null }).ToList();
        if (some.Count == 0) return;
        var need = some.Sum(s => s.Bytes);
        try { if (new DriveInfo(prism.InstancesDir).AvailableFreeSpace < need + (500L << 20)) { S.Toasts.Show("There is not enough room", $"The modpacks need {Format.Bytes(need)}.", ToastKind.Error); return; } } catch (Exception e) when (SafeIo.IsExpected(e)) { }
        await Work("Adding modpacks…", "Not all modpacks were added", async _ =>
        {
            var kit = S.NewMoveKit();
            foreach (var s in some)
            {
                Busy = s.Name;
                try { await Task.Run(() => kit.TakePack(f, (MovedPack)s.What, prism, _cts.Token)); s.Result = "Added to Prism"; }
                catch (Exception e) when (SafeIo.IsExpected(e) || e is InvalidDataException) { S.Log.Error($"Modpack {s.Name}", e); s.Result = e.Message; }
            }
            await S.Library.ScanAsync(GamePlatform.Prism);
        });
    }
    public void Install(MovedGame g)
    {
        if (MoveKit.InstallLink(g) is { } link && S.Library.Launchers.Any(l => l.Platform == g.Platform)) Shell.Actions.Try(() => GameLauncher.OpenUri(link), "The launcher did not open");
        else if (S.Library.Launchers.FirstOrDefault(l => l.Platform == g.Platform) is { } there) Shell.Actions.Start(there.Launch, there.Name);
        else if (MoveKit.LauncherPage(g.Platform) is { } page) Shell.Actions.Try(() => GameLauncher.OpenUri(page), "The page did not open");
        else S.Toasts.Show("Install this one yourself", $"{g.Title} did not come from a launcher that SleekHub can open.");
    }
}
