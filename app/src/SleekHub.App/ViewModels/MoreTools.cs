using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SleekHub.App.Services;
using SleekHub.Core;
using SleekHub.Core.Games;
using SleekHub.Core.Input;
using SleekHub.Core.Minecraft;

namespace SleekHub.App.ViewModels;

/// <summary>Turns the PC off later: at a time, after Steam's downloads, or after the game.</summary>
public sealed partial class TurnOffViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Turn off later";
    public override string Section { get; } = shell.Page?.Section ?? "Tools";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ByTime), nameof(Can), nameof(Problem))] public partial string When { get; set; } = "Time";
    [ObservableProperty] public partial string How { get; set; } = "ShutDown";
    [ObservableProperty] public partial int Minutes { get; set; } = 60;
    [ObservableProperty] public partial bool On { get; private set; }
    [ObservableProperty] public partial string Status { get; private set; } = "";
    [ObservableProperty] public partial string? Problem { get; private set; }
    public bool ByTime => When == "Time";
    public bool Can => !On && Problem is null;
    public static IReadOnlyList<KeyValuePair<string, int>> Times { get; } =
        [new("15 minutes", 15), new("30 minutes", 30), new("45 minutes", 45), new("1 hour", 60), new("1.5 hours", 90), new("2 hours", 120), new("3 hours", 180), new("4 hours", 240), new("6 hours", 360)];
    private DispatcherTimer? _timer;

    public override void Enter() { S.Off.Changed += Queue; Wake(); }
    public override void Leave() { S.Off.Changed -= Queue; Rest(); }
    public override void Rest() { _timer?.Stop(); _timer = null; }
    public override void Wake()
    {
        Show(); _ = LookAsync();
        if (_timer is not null) return;
        _timer = new() { Interval = TimeSpan.FromSeconds(1) };
        var n = 0;
        _timer.Tick += (_, _) => { Show(); if (++n % 10 == 0) _ = LookAsync(); };
        _timer.Start();
    }
    private void Queue() => OnUi(Show);
    partial void OnWhenChanged(string value) => _ = LookAsync();

    /// <summary>Waiting for something that is not going on would turn the PC off at once, so that cannot be started.</summary>
    private async Task LookAsync()
    {
        var when = When;
        var busy = when == "Time" || await Task.Run(() => S.StillBusy(when == "Game" ? OffWhen.Game : OffWhen.Downloads));
        if (when != When) return;
        Problem = busy || On ? null : when == "Game" ? "No game is running right now. Start one first." : "Steam is not downloading anything right now. Start the download first.";
        OnPropertyChanged(nameof(Can));
    }

    private void Show()
    {
        var o = S.Off;
        On = o.On;
        OnPropertyChanged(nameof(Can));
        var sleep = o.How == OffHow.Sleep;
        if (!o.On) Status = "";
        else if (o.AtUtc is { } at)
        {
            var left = at - DateTime.UtcNow; if (left < TimeSpan.Zero) left = TimeSpan.Zero;
            var clock = left.TotalHours >= 1 ? $"{(int)left.TotalHours}:{left:mm\\:ss}" : $"{left:m\\:ss}";
            Status = sleep ? $"Your PC goes to sleep in {clock}" : $"Your PC turns off in {clock}";
        }
        else Status = (o.When, sleep) switch
        {
            (OffWhen.Game, true) => "Your PC goes to sleep after your game", (OffWhen.Game, false) => "Your PC turns off after your game",
            (_, true) => "Your PC goes to sleep after the downloads", _ => "Your PC turns off after the downloads",
        };
    }

    [RelayCommand] private void Start()
    {
        if (!Can) return;
        S.Off.Start(When switch { "Downloads" => OffWhen.Downloads, "Game" => OffWhen.Game, _ => OffWhen.Time }, How == "Sleep" ? OffHow.Sleep : OffHow.ShutDown, TimeSpan.FromMinutes(Minutes), DateTime.UtcNow);
        Show();
    }
    [RelayCommand] private void Stop() { S.Off.Stop(); Show(); _ = LookAsync(); }
    [RelayCommand] private void Later() { S.Off.Later(TimeSpan.FromMinutes(30), DateTime.UtcNow); Show(); }
}

public sealed record AimRow(string Name, string Value, bool Same);

/// <summary>Finds the setting that keeps your aim when you change games.</summary>
public sealed partial class SensitivityViewModel : PageViewModel
{
    public override string Title => "Mouse sensitivity";
    public override string Section { get; }
    public IReadOnlyList<AimGame> Games => Sensitivity.Games;
    [ObservableProperty] public partial AimGame From { get; set; } = Sensitivity.Games[0];
    [ObservableProperty] public partial string Value { get; set; } = "1";
    [ObservableProperty] public partial string Dpi { get; set; } = "800";
    [ObservableProperty] public partial string NewDpi { get; set; } = "";
    [ObservableProperty] public partial IReadOnlyList<AimRow> Rows { get; private set; } = [];
    [ObservableProperty] public partial string? Turn { get; private set; }
    [ObservableProperty] public partial string? Problem { get; private set; }
    public SensitivityViewModel(ShellViewModel shell) : base(shell) { Section = shell.Page?.Section ?? "Tools"; Work(); }
    partial void OnFromChanged(AimGame value) => Work();
    partial void OnValueChanged(string value) => Work();
    partial void OnDpiChanged(string value) => Work();
    partial void OnNewDpiChanged(string value) => Work();

    /// <summary>People type both 1.5 and 1,5.</summary>
    private static double Number(string s) => double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d) ? d : 0;
    private void Work()
    {
        double v = Number(Value), dpi = Number(Dpi), to = NewDpi.Trim().Length == 0 ? dpi : Number(NewDpi);
        if (!Sensitivity.Sensible(v, dpi) || !Sensitivity.Sensible(v, to)) { (Rows, Turn, Problem) = ([], null, "Type your sensitivity and a DPI between 50 and 64000."); return; }
        Problem = null;
        Turn = $"One full turn takes {Sensitivity.Turn(From, v, dpi):0.0} cm on your mouse pad.";
        // Games want a dot, whatever the language of the PC.
        Rows = [.. Games.Select(g => new AimRow(g.Name, Sensitivity.Convert(From, v, dpi, g, to).ToString(g.Decimals == 0 ? "0" : "0." + new string('#', g.Decimals), CultureInfo.InvariantCulture), g == From))];
    }
    [RelayCommand] private void Copy(AimRow r)
    {
        try { Clipboard.SetText(r.Value); S.Toasts.Show("Copied", r.Value, ToastKind.Success); }
        catch (System.Runtime.InteropServices.COMException) { S.Toasts.Show("Another program is using the clipboard. Try again.", null, ToastKind.Error); }
    }
}

/// <summary>Five rounds of waiting for a colour.</summary>
public sealed partial class ReactionViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Reaction test";
    public override string Section { get; } = shell.Page?.Section ?? "Tools";
    /// <summary>Ready, Wait, Go, Early, Shown or Done.</summary>
    [ObservableProperty] public partial string Phase { get; private set; } = "Ready";
    [ObservableProperty] public partial string Big { get; private set; } = "Click to start";
    [ObservableProperty] public partial string Small { get; private set; } = "Five rounds. Click as soon as the field turns green. The space bar works too.";
    [ObservableProperty] public partial string Best { get; private set; } = "";
    public ObservableCollection<string> Times { get; } = [];
    private readonly List<int> _ms = [];
    private readonly DispatcherTimer _wait = new(DispatcherPriority.Send);
    private long _shown;

    public override void Enter() { _wait.Tick -= Green; _wait.Tick += Green; ShowBest(); }
    public override void Leave() { _wait.Stop(); if (Phase is "Wait" or "Go") Reset(); }
    public override void Rest() => Leave();
    private void ShowBest() => Best = S.Settings.Current.BestReaction is > 0 and var b ? $"Your best is {b} ms" : "";
    private void Reset() { _ms.Clear(); Times.Clear(); (Phase, Big, Small) = ("Ready", "Click to start", "Five rounds. Click as soon as the field turns green. The space bar works too."); }

    private void Green(object? o, EventArgs e)
    {
        _wait.Stop();
        (Phase, Big, Small) = ("Go", "Now!", "");
        // The clock starts when the picture with the green field is handed to the screen, not when it was asked for.
        void Drawn(object? s, EventArgs a) { System.Windows.Media.CompositionTarget.Rendering -= Drawn; _shown = Stopwatch.GetTimestamp(); }
        _shown = 0;
        System.Windows.Media.CompositionTarget.Rendering += Drawn;
    }

    [RelayCommand] public void Press()
    {
        switch (Phase)
        {
            case "Wait":
                _wait.Stop();
                (Phase, Big, Small) = ("Early", "Too early", "This round does not count. Click to try it again.");
                return;
            case "Go":
                var ms = _shown == 0 ? 0 : (int)Stopwatch.GetElapsedTime(_shown).TotalMilliseconds;
                if (ms < Reaction.Guess) { (Phase, Big, Small) = ("Early", "That was a guess", "Nobody reacts that fast, so this round does not count. Click to try it again."); return; }
                _ms.Add(ms); Times.Add($"{ms} ms");
                if (_ms.Count < Reaction.Rounds) { (Phase, Big, Small) = ("Shown", $"{ms} ms", $"Round {_ms.Count} of {Reaction.Rounds}. Click for the next one."); return; }
                var mid = Reaction.Middle(_ms);
                var before = S.Settings.Current.BestReaction; var record = before == 0 || mid < before;
                if (record) S.Settings.Update(s => s.BestReaction = mid);
                (Phase, Big, Small) = ("Done", $"{mid} ms", record ? "Your new best. It is the middle one of your five times. Click to go again." : "This is the middle one of your five times. Click to go again.");
                ShowBest();
                return;
            case "Done": Reset(); break;
        }
        (Phase, Big, Small) = ("Wait", "Wait for green", "");
        _wait.Interval = TimeSpan.FromMilliseconds(Random.Shared.Next(1500, 4500));
        _wait.Start();
    }
}

public sealed record SumRow(string Name, string Value);

/// <summary>Portal coordinates, stacks, experience, fuel and beacons.</summary>
public sealed partial class MinecraftSumsViewModel : PageViewModel
{
    public override string Title => "Minecraft calculator";
    public override string Section { get; }
    [ObservableProperty] public partial bool FromNether { get; set; }
    [ObservableProperty] public partial string X { get; set; } = "0";
    [ObservableProperty] public partial string Z { get; set; } = "0";
    [ObservableProperty] public partial string Portal { get; private set; } = "";
    [ObservableProperty] public partial string Items { get; set; } = "1000";
    [ObservableProperty] public partial int Size { get; set; } = 64;
    [ObservableProperty] public partial string Stacks { get; private set; } = "";
    [ObservableProperty] public partial IReadOnlyList<SumRow> Fuels { get; private set; } = [];
    [ObservableProperty] public partial string LevelFrom { get; set; } = "0";
    [ObservableProperty] public partial string LevelTo { get; set; } = "30";
    [ObservableProperty] public partial string Points { get; private set; } = "";
    public static IReadOnlyList<KeyValuePair<string, int>> Sizes { get; } = [new("Stacks of 64", 64), new("Stacks of 16", 16), new("Single items", 1)];
    public IReadOnlyList<SumRow> Beacons { get; } = [.. Enumerable.Range(1, 4).Select(i => new SumRow(i == 1 ? "1 layer" : $"{i} layers", $"{Sums.Beacon(i)} blocks"))];
    public MinecraftSumsViewModel(ShellViewModel shell) : base(shell) { Section = shell.Page?.Section ?? "Tools"; Work(); }
    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(FromNether) or nameof(X) or nameof(Z) or nameof(Items) or nameof(Size) or nameof(LevelFrom) or nameof(LevelTo)) Work();
    }

    private static int? Whole(string s, int min, int max) => int.TryParse(s.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) && n >= min && n <= max ? n : null;
    private void Work()
    {
        // The edge of a world is at 30 million blocks.
        Portal = Whole(X, -30_000_000, 30_000_000) is { } x && Whole(Z, -30_000_000, 30_000_000) is { } z
            ? FromNether ? $"X {Sums.ToOverworld(x)}, Z {Sums.ToOverworld(z)}" : $"X {Sums.ToNether(x)}, Z {Sums.ToNether(z)}" : "Type whole numbers.";
        if (Whole(Items, 1, 100_000_000) is { } n)
        {
            var (boxes, stacks, left) = Sums.Stacks(n, Size);
            var l = new List<string>();
            if (boxes > 0) l.Add(Format.Count((int)boxes, "full chest or shulker box", "full chests or shulker boxes"));
            if (Size > 1) { if (stacks > 0) l.Add(Format.Count((int)stacks, "stack")); if (left > 0) l.Add(Format.Count(left, "item")); }
            else if (stacks > 0) l.Add(Format.Count((int)stacks, "item"));
            Stacks = string.Join(", ", l);
            Fuels = [.. Sums.Fuels.Select(f => new SumRow(f.Name, $"{Sums.Fuel(n, f.Items):N0}"))];
        }
        else (Stacks, Fuels) = ("Type a whole number above 0.", []);
        Points = Whole(LevelFrom, 0, 20_000) is { } a && Whole(LevelTo, 0, 20_000) is { } b && b > a ? $"{Sums.Points(b) - Sums.Points(a):N0} experience points" : "The second level has to be higher than the first.";
    }
}

public sealed record TeamCard(string Name, IReadOnlyList<string> Players);
public sealed partial class BracketSide(string? name, bool won, bool can, Action pick) : ObservableObject
{
    public string? Name => name;
    public bool Won => won;
    public bool Can => can;
    [RelayCommand] private void Pick() { if (can) pick(); }
}
public sealed record BracketMatch(BracketSide A, BracketSide B, bool Free);
public sealed record BracketRound(string Name, IReadOnlyList<BracketMatch> Matches);

/// <summary>Fair teams, or a knockout tournament, out of a list of names.</summary>
public sealed partial class TeamsViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Teams and tournaments";
    public override string Section { get; } = shell.Page?.Section ?? "Tools";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Count), nameof(Few))] public partial string Text { get; set; } = "";
    [ObservableProperty] public partial int Number { get; set; } = 2;
    [ObservableProperty] public partial IReadOnlyList<TeamCard> Split { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<BracketRound> Rounds { get; private set; } = [];
    [ObservableProperty] public partial string? Champion { get; private set; }
    public static IReadOnlyList<int> Numbers { get; } = [2, 3, 4, 5, 6, 7, 8];
    public string Count => Teams.Names(Text).Count is > 0 and var n ? Format.Count(n, "player") : "One name on each line.";
    public bool Few => Teams.Names(Text).Count < 2;
    private Bracket? _bracket;

    [RelayCommand] private void MakeTeams()
    {
        if (Few) return;
        (Rounds, Champion, _bracket) = ([], null, null);
        Split = [.. Teams.Split(Teams.Mix(Teams.Names(Text), Random.Shared), Number).Select((t, i) => new TeamCard($"Team {i + 1}", t))];
    }
    [RelayCommand] private void MakeBracket()
    {
        if (Few) return;
        Split = [];
        _bracket = new Bracket(Teams.Mix(Teams.Names(Text), Random.Shared));
        Draw();
    }
    private void Draw()
    {
        if (_bracket is not { } b) return;
        Rounds = [.. b.Rounds.Select((r, i) => new BracketRound((b.Rounds.Count - i) switch { 1 => "Final", 2 => "Semi-finals", 3 => "Quarter-finals", _ => $"Round {i + 1}" }, [.. r.Select((m, k) => new BracketMatch(Side(i, k, true), Side(i, k, false), m.Free))]))];
        Champion = b.Champion;
        BracketSide Side(int r, int k, bool a) { var m = b.Rounds[r][k]; var n = a ? m.A : m.B; return new(n, n is not null && m.Winner == n, b.CanWin(r, k, a), () => { b.Win(r, k, a); Draw(); }); }
    }
}
