using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SleekHub.App.Services;
using SleekHub.Core;
using SleekHub.Core.Games;
using SleekHub.Core.Minecraft;
using SleekHub.Core.Mods;

namespace SleekHub.App.ViewModels;

public sealed partial class UndoFile(BackupEntry f, string? waits, bool named, UndoBatch owner) : ObservableObject
{
    public BackupEntry File => f;
    public string Name { get; } = f.Title ?? Path.GetFileName(f.OriginalPath);
    public string Versions { get; } = f is { Old: { Length: > 0 } o, New: { Length: > 0 } n } ? $"{n}  →  {o}" : Path.GetFileName(f.OriginalPath);
    /// <summary>Why this one cannot be undone now, or what speaks for it.</summary>
    public string? Note { get; } = waits ?? (named ? "The crash names this mod" : ModManager.InPlace(f) is null ? "The new file is gone already. The old one comes back." : null);
    public bool Can => waits is null;
    [ObservableProperty] public partial bool Chosen { get; set; } = waits is null;
    partial void OnChosenChanged(bool value) => owner.Count();
    internal void Choose(bool on) => Chosen = on && Can;
}

public sealed partial class UndoBatch : ObservableObject
{
    private readonly UndoUpdatesViewModel _owner;
    public UpdateBatch Batch { get; }
    public Game? Game { get; }
    public string Name { get; }
    public string When { get; }
    public string? Crashed { get; }
    public IReadOnlyList<UndoFile> Files { get; }
    [ObservableProperty] public partial string ButtonText { get; private set; } = "";
    [ObservableProperty] public partial bool CanUndo { get; private set; }

    public UndoBatch(UpdateBatch b, Game? game, IReadOnlyList<string?> waits, bool crashed, IReadOnlyList<BackupEntry> named, UndoUpdatesViewModel owner)
    {
        (Batch, Game, _owner) = (b, game, owner);
        Name = game?.Title ?? Path.GetFileName(Path.GetDirectoryName(b.GameDir)) ?? b.GameDir;
        When = $"{Format.Count(b.Files.Count, "mod")} updated on {b.AtUtc.ToLocalTime():d MMMM yyyy, HH:mm}";
        Files = [.. b.Files.Select((f, i) => new UndoFile(f, waits[i], named.Contains(f), this))];
        Crashed = !crashed ? null : named.Count switch { 0 => "It crashed after this update. The crash names none of these mods, but one of them may still be the reason.", 1 => $"It crashed after this update, and the crash names {Files.First(f => f.File == named[0]).Name}. Only that one is ticked.", _ => "It crashed after this update. The mods that the crash names are ticked." };
        if (crashed && named.Count > 0) foreach (var f in Files) f.Choose(named.Contains(f.File));
        Count();
    }
    internal void Count()
    {
        if (Files is null) return;
        var n = Files.Count(f => f.Chosen);
        (ButtonText, CanUndo) = (n == 0 ? "Put back" : n == 1 ? "Put 1 old version back" : $"Put {n} old versions back", n > 0);
    }
    [RelayCommand] private Task Undo() => _owner.UndoAsync(this);
}

/// <summary>Every mod update that can still be undone, as a whole or mod by mod.</summary>
public sealed partial class UndoUpdatesViewModel(ShellViewModel shell, Game? only = null) : PageViewModel(shell)
{
    public override string Title => "Undo mod updates";
    public override string Section { get; } = shell.Page?.Section ?? "Tools";
    [ObservableProperty] public partial IReadOnlyList<UndoBatch> Items { get; private set; } = [];
    [ObservableProperty] public partial string? Nothing { get; private set; }
    [ObservableProperty] public partial bool Busy { get; private set; }
    public override void Enter() => _ = LoadAsync();

    private async Task LoadAsync()
    {
        if (Busy) return;
        Busy = true;
        try
        {
            var games = S.Library.Games.Where(g => g is { Hidden: false, Platform: GamePlatform.Prism or GamePlatform.Minecraft }).ToList();
            var l = await Task.Run(() =>
            {
                var dirs = games.Select(g => (Game: g, S.Minecraft.Resolve(g)?.GameDir)).Where(x => x.GameDir is not null).DistinctBy(x => x.GameDir, StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.GameDir!, x => x.Game, StringComparer.OrdinalIgnoreCase);
                return S.Mods.Batches().Where(b => Directory.Exists(b.GameDir)).Select(b =>
                {
                    // Only an update that was not seen to run well can have to do with a crash after it.
                    var crash = S.Mods.Suspect(b.GameDir)?.Id == b.Id && (ModHunt.CrashSince(b.GameDir, b.AtUtc) is not null || PackTrial.Look(b.GameDir, b.AtUtc) == TrialState.Crashed);
                    return (Batch: b, Game: dirs.GetValueOrDefault(b.GameDir), Waits: b.Files.Select(f => S.Mods.Later(b, f) is null ? null : "Updated again later. Undo that update first.").ToList(), Crash: crash, Named: crash ? UpdateBlame.Named(b, b.AtUtc) : []);
                }).ToList();
            });
            Items = [.. l.Where(x => only is null || x.Game?.Id == only.Id).OrderByDescending(x => x.Crash).Select(x => new UndoBatch(x.Batch, x.Game, x.Waits, x.Crash, x.Named, this))];
            Nothing = Items.Count > 0 ? null : "There is nothing to undo. When SleekHub updates mods, it keeps the old files, and they show up here.";
        }
        catch (Exception e) when (SafeIo.IsExpected(e)) { S.Toasts.Error("The list could not be read", e); }
        finally { Busy = false; }
    }

    internal async Task UndoAsync(UndoBatch b)
    {
        if (Busy) return;
        if (b.Game is { } g && S.Library.Running.Any(r => r.Game.Id == g.Id)) { S.Toasts.Show($"Close {b.Name} first", "Mod files cannot be changed while the game is using them.", ToastKind.Error); return; }
        if (ModHunt.Load(S.Database, b.Batch.GameDir) is { End: HuntEnd.None }) { S.Toasts.Show("Finish finding the bad mod first", "Some of your mods are off for now. Answer the question on the Mods tab, or put them all back.", ToastKind.Error); return; }
        var files = b.Files.Where(f => f.Chosen).ToList();
        if (!await S.Dialogs.ConfirmAsync(files.Count == 1 ? $"Put back the old {files[0].Name}?" : $"Put {files.Count} old versions back?", "The new files are replaced by the ones you had before.", "Put back", items: [.. files.Select(f => f.Name == f.Versions ? f.Name : $"{f.Name}: {f.Versions}")],
            note: "A world you played since then may hold blocks or items that only the new version knows. Mods that need the new version can complain at the start.") || !await Shell.Actions.WorldsFirstAsync(b.Batch.GameDir)) return;
        Busy = true;
        IReadOnlyList<string> bad;
        try { bad = await Task.Run(() => S.Mods.RollBack(b.Batch, [.. files.Select(f => f.File)])); }
        finally { Busy = false; }
        S.Toasts.Show(bad.Count == 0 ? "Previous versions are back" : "Some files could not be put back", bad.Count == 0 ? null : string.Join(" ", bad), bad.Count == 0 ? ToastKind.Success : ToastKind.Error,
            bad.Count == 0 && b.Game is not null ? "Play" : null, bad.Count == 0 && b.Game is { } p ? () => _ = Shell.Actions.PlayAsync(p) : null);
        await LoadAsync();
    }
}
