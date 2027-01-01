using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SleekHub.App.Services;
using SleekHub.Core;
using SleekHub.Core.Games;
using SleekHub.Core.Mods;
using SleekHub.Core.Monitoring;
using SleekHub.Core.Text;
using SleekHub.Platform;

namespace SleekHub.App.ViewModels;

public sealed record GoodDay(DateTime Day, string Label);
public sealed record WorseRow(string Icon, string Title, string Text, string When, int Weight, string? Button, IRelayCommand? Go);

/// <summary>What changed since a game last ran well.</summary>
public sealed partial class WorseViewModel(ShellViewModel shell, Game? first = null) : PageViewModel(shell)
{
    public override string Title => "Why does a game run worse?";
    public override string Section { get; } = shell.Page?.Section ?? "Tools";
    [ObservableProperty] public partial IReadOnlyList<Game> Games { get; private set; } = [];
    [ObservableProperty] public partial Game? Game { get; set; }
    [ObservableProperty] public partial IReadOnlyList<GoodDay> Days { get; private set; } = [];
    [ObservableProperty] public partial GoodDay? Day { get; set; }
    [ObservableProperty] public partial bool Busy { get; private set; }
    [ObservableProperty] public partial string? Verdict { get; private set; }
    [ObservableProperty] public partial string? Detail { get; private set; }
    [ObservableProperty] public partial string? Measured { get; private set; }
    [ObservableProperty] public partial string? Nothing { get; private set; }
    [ObservableProperty] public partial IReadOnlyList<WorseRow> Likely { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<WorseRow> Others { get; private set; } = [];
    public bool Watch { get => S.Settings.Current.WatchChanges; set { S.Settings.Update(x => x.WatchChanges = value); OnPropertyChanged(); if (value) _ = Task.Run(() => { try { S.PcChanges.Compare(S.Inventory.Read(), DateTime.UtcNow); } catch (Exception e) when (SafeIo.IsExpected(e) || e is Microsoft.Data.Sqlite.SqliteException) { S.Log.Error("What changed", e); } }); } }
    private bool _filling;

    public override void Enter()
    {
        if (Games.Count > 0) { _ = LookAsync(); return; }
        Games = [.. S.Library.Games.Where(g => g is { Hidden: false, Installed: true }).OrderByDescending(g => g.LastPlayedUtc ?? DateTime.MinValue).ThenBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase)];
        Nothing = Games.Count == 0 ? "There are no installed games in your library yet." : null;
        Game = Games.FirstOrDefault(g => g.Id == first?.Id) ?? Games.FirstOrDefault();
    }

    partial void OnGameChanged(Game? value)
    {
        if (value is not { } g) return;
        var today = DateTime.Now.Date;
        var played = S.Games.SessionsSince(DateTime.UtcNow.AddDays(-365)).Where(s => s.GameId == g.Id).Select(s => s.StartUtc.ToLocalTime().Date).Distinct().OrderDescending().Take(40).ToList();
        var drop = WorseCheck.Drop(S.FpsTests.All().Where(t => t.Game == g.Title));
        var good = drop?.Good.AtUtc.ToLocalTime().Date;
        Measured = drop is var (a, b) ? $"Your FPS tests say so too: {a.Average:0} on {a.AtUtc.ToLocalTime():d MMMM}, {b.Average:0} on {b.AtUtc.ToLocalTime():d MMMM}." : null;
        _filling = true;
        Days = [.. played.Select(d => (Day: d, Played: true)).Concat(new[] { 7, 14, 30, 90 }.Select(n => (Day: today.AddDays(-n), Played: false))).Concat(good is { } x ? [(x, true)] : []).GroupBy(d => d.Day).Select(d => d.First()).OrderByDescending(d => d.Day)
            .Select(d => new GoodDay(d.Day, Name(d.Day, today) + (played.Contains(d.Day) ? "  ·  " + Controls.Words.Say("played") : "")))];
        // The last time it was played is when it was bad, so the time before is the first guess.
        var guess = good ?? (played.Count > 1 ? played[1] : today.AddDays(-7));
        Day = Days.FirstOrDefault(d => d.Day == guess) ?? Days[0];
        _filling = false;
        _ = LookAsync();
    }
    private static string Name(DateTime d, DateTime today) => d == today ? Controls.Words.Say("Today") : d == today.AddDays(-1) ? Controls.Words.Say("Yesterday") : d.ToString(d.Year == today.Year ? "dddd, d MMMM" : "d MMMM yyyy", CultureInfo.CurrentCulture);
    partial void OnDayChanged(GoodDay? value) { if (!_filling && value is not null) _ = LookAsync(); }

    private int _round;
    [RelayCommand]
    private async Task LookAsync()
    {
        if (Game is not { } g || Day is not { } day) return;
        var round = ++_round;
        Busy = true;
        try
        {
            var reasons = await Task.Run(() => WorseCheck.Explain(Read(g), day.Day));
            if (round != _round) return;
            Likely = [.. reasons.Where(r => r.Weight > 0).Select(r => Row(g, r))];
            Others = [.. reasons.Where(r => r.Weight == 0).Select(r => Row(g, r))];
            Verdict = Likely.Count == 0 ? "Nothing that usually slows a game down has changed" : Likely.Count == 1 ? "One thing to look at" : $"{Likely.Count} things to look at";
            Detail = Likely.Count == 0 ? "It may be something that is going on right now, such as heat, a full drive or a busy program." : "The likeliest first. This says what came before the trouble, not what is to blame. Change one thing at a time, then play again.";
        }
        catch (Exception e) when (SafeIo.IsExpected(e) || e is Microsoft.Data.Sqlite.SqliteException or InvalidDataException) { S.Toasts.Error("The list could not be read", e); }
        finally { if (round == _round) Busy = false; }
    }

    private WorseInput Read(Game g)
    {
        var now = S.Inventory.Read();
        var facts = WhatChangedViewModel.Facts(now, S.Inventory.UpdateHistory() ?? [], S.PcChanges.Log(), S.PcChanges.Since).Select(f => new WorseFact(f.AtUtc, f.Kind, f.Title, f.Text, f.Gone)).ToList();
        if (g.Platform is not (GamePlatform.Prism or GamePlatform.Minecraft)) return new() { Facts = facts, GameUpdated = Updated(g) };
        if (S.Minecraft.Resolve(g) is not { } t) return new() { Facts = facts, Minecraft = true };
        var batches = S.Mods.Batches(t.GameDir).ToList();
        var ours = batches.SelectMany(b => b.Files).Select(f => f.InstalledPath).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = new List<(DateTime, string)>();
        foreach (var m in Core.Minecraft.PrismService.ReadGameDir(t.GameDir, default).Mods.Where(m => m.Enabled && !ours.Contains(m.FilePath)))
            try { added.Add((File.GetCreationTimeUtc(m.FilePath), m.Name)); } catch (Exception e) when (SafeIo.IsExpected(e)) { }
        return new() { Facts = facts, Minecraft = true, Added = added, Updated = [.. batches.Select(b => new WorseMods(b.AtUtc, [.. b.Files.Select(f => f.Title ?? Path.GetFileNameWithoutExtension(f.OriginalPath))]))] };
    }

    /// <summary>Steam writes down when it changed a game last. Elsewhere the age of the game's program is the best there is.</summary>
    private static DateTime? Updated(Game g)
    {
        try
        {
            if (g is { Platform: GamePlatform.Steam, InstallDir: { } d } && Path.GetDirectoryName(Path.GetDirectoryName(d.TrimEnd('\\', '/'))) is { } lib && SafeIo.ReadText(Path.Combine(lib, $"appmanifest_{g.PlatformId}.acf")) is { } t
                && long.TryParse(Vdf.Parse(t)["AppState"]?.Str("LastUpdated"), NumberStyles.None, CultureInfo.InvariantCulture, out var s) && s is > 0 and < 99_999_999_999) return DateTimeOffset.FromUnixTimeSeconds(s).UtcDateTime;
            return g.ExePath is { } x && File.Exists(x) ? File.GetLastWriteTimeUtc(x) : null;
        }
        catch (Exception e) when (SafeIo.IsExpected(e)) { return null; }
    }

    private WorseRow Row(Game g, WorseReason r)
    {
        var (icon, button, go) = r.Fix switch
        {
            WorseFix.UndoMods => ("puzzle", "Undo the update", new RelayCommand(() => Shell.Open(new UndoUpdatesViewModel(Shell, g)))),
            WorseFix.Mods => ("puzzle", "Open the mods", new RelayCommand(() => Shell.Open(new GameDetailViewModel(Shell, g) { Tab = "Mods" }))),
            WorseFix.News => ("download", g.Platform == GamePlatform.Steam ? "Read the news" : null, new RelayCommand(() => Shell.Open(new GameNewsViewModel(Shell)))),
            WorseFix.Startup => ("power", "Open startup apps", new RelayCommand(() => Shell.Navigate<OptimizerViewModel>("Optimizer", o => o.Tab = "Startup"))),
            WorseFix.Apps => ("app-window", "Installed apps", new RelayCommand(() => Shell.Actions.Try(() => GameLauncher.OpenUri("ms-settings:appsfeatures"), "The settings did not open"))),
            _ => ("info", (string?)null, (RelayCommand?)null),
        };
        var d = r.AtUtc.ToLocalTime();
        return new(icon, r.Title, r.Text, Name(d.Date, DateTime.Now.Date), r.Weight, button, button is null ? null : go);
    }
    [RelayCommand] private void Slow() => Shell.Open(new SlowViewModel(Shell));
    [RelayCommand] private void TestFps() => Shell.Open(new MeasureViewModel(Shell));
    [RelayCommand] private void Everything() => Shell.Open(new WhatChangedViewModel(Shell));
}
