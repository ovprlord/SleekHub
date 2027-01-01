using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using SleekHub.App.Services;
using SleekHub.Core;
using SleekHub.Core.Games;
using SleekHub.Platform;

namespace SleekHub.App.ViewModels;

// ---------- backlog planner ----------

public sealed partial class PlanItem(PlanRow r, PlannerViewModel owner) : ObservableObject
{
    public Game Game => r.Game;
    public string Title => r.Game.Title;
    public string? Cover => r.Game.EffectiveCover;
    public string? Icon => r.Game.Icon;
    public double Percent => 100 * r.Part;
    public bool Known => r.Minutes is not null;
    public string Text => r.Over ? $"{Format.Playtime(r.Game.Playtime)} played, so you may be through" : r.Left is { } l ? $"About {Hours(l)} left" + (r.Done is { } d ? $", done around {d.ToString("d MMMM", CultureInfo.CurrentCulture)}" : "")
        : r.Game.Playtime > TimeSpan.Zero ? $"{Format.Playtime(r.Game.Playtime)} played" : "Not started";
    public static string Hours(TimeSpan t) => t.TotalHours < 1 ? "an hour" : t.TotalHours < 1.5 ? "1 hour" : $"{Math.Round(t.TotalHours):N0} hours";
    /// <summary>Hours to finish, as typed.</summary>
    public string Length
    {
        get => r.Minutes is { } m ? (m / 60.0).ToString("0.#", CultureInfo.CurrentCulture) : "";
        set
        {
            var t = (value ?? "").Trim().Replace(',', '.');
            if (t.Length == 0) { if (Known) owner.Set(r.Game, null); }
            else if (double.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var h) && h is > 0 and <= 5000) { if ((int)Math.Round(h * 60) != r.Minutes) owner.Set(r.Game, (int)Math.Round(h * 60)); }
            else OnPropertyChanged();
        }
    }
    [RelayCommand] private Task Play() => owner.Shell.Actions.PlayAsync(r.Game);
    [RelayCommand] private void Open() => owner.Shell.Actions.Open(r.Game);
    [RelayCommand] private void Finished() => owner.Mark(r.Game, PlayStatus.Finished);
    [RelayCommand] private void Drop() => owner.Mark(r.Game, PlayStatus.Dropped);
    [RelayCommand] private void LookUp() => owner.Shell.Actions.Try(() => GameLauncher.OpenUri("https://howlongtobeat.com/?q=" + Uri.EscapeDataString(r.Game.Title)), "The page did not open");
}
public sealed record PlanGame(Game Game) { public string Name => Game.Title; }

/// <summary>Unfinished games in the order that empties the list fastest, at the pace the user really plays.</summary>
public sealed partial class PlannerViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Backlog planner";
    public override string Section { get; } = shell.Page?.Section ?? "Tools";
    [ObservableProperty] public partial IReadOnlyList<PlanItem> Items { get; private set; } = [];
    [ObservableProperty] public partial PlanItem? First { get; private set; }
    [ObservableProperty] public partial string Summary { get; private set; } = "";
    [ObservableProperty] public partial string Pace { get; private set; } = "";
    [ObservableProperty] public partial bool Nothing { get; private set; }
    [ObservableProperty] public partial IReadOnlyList<PlanGame> Others { get; private set; } = [];
    [ObservableProperty] public partial PlanGame? Add { get; set; }
    public override void Enter() => Refresh();

    private void Refresh()
    {
        var now = DateTime.UtcNow;
        var pace = PlayPlan.HoursAWeek(S.Games.SessionsSince(now.AddDays(-60)), now);
        var games = S.Library.Games.Where(g => !g.Hidden && g.Platform is not (GamePlatform.Prism or GamePlatform.Minecraft or GamePlatform.Roblox)).ToList();
        var status = S.Backlog.All();
        var r = PlayPlan.Make(games, status, S.Lengths.All(), pace, DateOnly.FromDateTime(DateTime.Now));
        Items = [.. r.Rows.Select(x => new PlanItem(x, this))];
        First = r.First is { } f ? Items.First(i => i.Game.Id == f.Game.Id) : null;
        Nothing = Items.Count == 0;
        var known = r.Rows.Count - r.Unknown;
        Summary = Nothing ? "" : known == 0 ? "Type how many hours a game takes, and the plan fills itself in."
            : $"{PlanItem.Hours(r.Left)} left in {Format.Count(known, "game")}." + (r.Done is { } d ? $" At your pace that is done around {d.ToString("d MMMM yyyy", CultureInfo.CurrentCulture)}." : "") + (r.Unknown > 0 ? $" {Format.Count(r.Unknown, "game")} without a length yet." : "");
        Pace = pace is { } p ? $"You play about {p.ToString("0.#", CultureInfo.CurrentCulture)} hours a week lately." : "SleekHub has not seen you play lately, so it gives no dates.";
        Others = [.. games.Where(g => Items.All(i => i.Game.Id != g.Id)).OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase).Select(g => new PlanGame(g))];
    }
    public void Set(Game g, int? minutes) { S.Lengths.Set(g.Id, minutes); OnUi(Refresh); }
    public void Mark(Game g, PlayStatus s)
    {
        var before = S.Backlog.Get(g.Id);
        S.Backlog.Set(g.Id, s, DateTime.UtcNow);
        Refresh();
        S.Toasts.Show(s == PlayStatus.Finished ? $"{g.Title} is finished" : $"{g.Title} is off the list", null, ToastKind.Success, "Undo", () => { S.Backlog.Set(g.Id, before, DateTime.UtcNow); Refresh(); });
    }
    partial void OnAddChanged(PlanGame? value)
    {
        if (value is null) return;
        S.Backlog.Set(value.Game.Id, PlayStatus.WantToPlay, DateTime.UtcNow);
        System.Windows.Application.Current.Dispatcher.InvokeAsync(() => { Add = null; Refresh(); });
    }
}

// ---------- storage advisor ----------

public sealed record IdleChoice(string Name, int Days);
public sealed partial class SpaceAdviceItem(SpaceRow r, SpaceAdviceViewModel owner) : ObservableObject
{
    public SpaceRow Row => r;
    public string Title => r.Game.Title;
    public string? Cover => r.Game.EffectiveCover;
    public string? Icon => r.Game.Icon;
    public string Size => Format.Bytes(r.Bytes);
    public string Details => string.Join("  ·  ", PlatformInfo.Name(r.Game.Platform), r.Never ? $"Never played, added {Format.Ago(r.Game.AddedUtc)}" : $"Played {Format.Ago(r.Game.LastPlayedUtc!.Value)}", r.Game.InstallDir is { } d ? Path.GetPathRoot(d)?.TrimEnd('\\') ?? "" : "");
    [ObservableProperty] public partial bool Pick { get; set; }
    partial void OnPickChanged(bool value) => owner.Sum();
    public bool CanMove => MoveGameDialog.Fits(r.Game);
    [RelayCommand] private void Open() => owner.Shell.Actions.Open(r.Game);
    [RelayCommand] private Task Move() => owner.Shell.S.Dialogs.ShowAsync(MoveGameDialog.For(owner.Shell, r.Game));
    [RelayCommand] private Task Remove() => owner.RemoveAsync(r.Game);
}

public sealed partial class SpaceAdviceViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Storage advisor";
    public override string Section { get; } = shell.Page?.Section ?? "Tools";
    public static IReadOnlyList<IdleChoice> Choices { get; } = [new("One month", 30), new("Three months", 90), new("Six months", 180), new("One year", 365)];
    [ObservableProperty] public partial IdleChoice Idle { get; set; } = Choices[1];
    [ObservableProperty] public partial string Need { get; set; } = "";
    [ObservableProperty] public partial IReadOnlyList<SpaceAdviceItem> Items { get; private set; } = [];
    [ObservableProperty] public partial string Summary { get; private set; } = "";
    [ObservableProperty] public partial string? Picked { get; private set; }
    [ObservableProperty] public partial bool Busy { get; private set; }
    [ObservableProperty] public partial bool Nothing { get; private set; }
    [ObservableProperty] public partial string Drives { get; private set; } = "";
    private readonly GameSpaceViewModel _sizes = new(shell);

    public override void Enter() => _ = LoadAsync();
    public override void Leave() => _sizes.Stop();
    partial void OnIdleChanged(IdleChoice value) => Show();
    partial void OnNeedChanged(string value) => Suggest();

    private async Task LoadAsync()
    {
        Drives = await Task.Run(() => string.Join("  ·  ", S.Paths.FixedDriveRoots.Select(r => { try { return new DriveInfo(r) is { IsReady: true } d ? $"{r.TrimEnd('\\')} {Format.Bytes(d.AvailableFreeSpace)} free" : null; } catch (Exception e) when (SafeIo.IsExpected(e)) { return null; } }).OfType<string>()));
        Busy = true;
        await _sizes.LoadAsync();
        if (_sizes.Working) return; // the page was left
        Busy = false;
        Show();
    }
    private void Show()
    {
        if (Busy) return;
        var l = SpaceAdvice.Rows(_sizes.Items.Where(i => i.Bytes is > 0).Select(i => (i.Game, i.Bytes!.Value)), DateTime.UtcNow, Idle.Days);
        Items = [.. l.Select(r => new SpaceAdviceItem(r, this))];
        Nothing = l.Count == 0;
        Summary = Nothing ? "" : $"{Format.Count(l.Count, "game")} with {Format.Bytes(l.Sum(r => r.Bytes))} you would get back";
        Suggest();
    }
    /// <summary>Ticks as few games as it takes for the space the user needs.</summary>
    private void Suggest()
    {
        var want = double.TryParse(Need.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var gb) && gb is > 0 and < 100_000 ? (long)(gb * (1L << 30)) : 0;
        if (want > 0 || Need.Length == 0) { var some = SpaceAdvice.Enough([.. Items.Select(i => i.Row)], want).Select(r => r.Game.Id).ToHashSet(); foreach (var i in Items) i.Pick = some.Contains(i.Row.Game.Id); }
        Sum();
    }
    public void Sum()
    {
        var l = Items.Where(i => i.Pick).ToList();
        Picked = l.Count == 0 ? null : $"{Format.Count(l.Count, "game")} ticked, {Format.Bytes(l.Sum(i => i.Row.Bytes))}. Uninstall them one by one, so each launcher can ask you.";
    }
    public async Task RemoveAsync(Game g)
    {
        var folder = S.Saves.Folder(g.Id) is { } f && S.Saves.Problem(f.Path) is null;
        if (!await S.Dialogs.ConfirmAsync($"Uninstall {g.Title}?", "SleekHub opens the launcher or Windows, which removes the game and asks you once more.", "Go on",
            note: folder ? "Its saves are backed up first." : "SleekHub does not know where this game keeps its saves. Many games leave them on the PC or keep them online, but not all do.")) return;
        if (folder)
            try { await Task.Run(() => S.Saves.Create(g.Id, false, null, null)); }
            catch (Exception e) when (SafeIo.IsExpected(e) || e is InvalidDataException) { S.Log.Error("Saves before uninstalling", e); S.Toasts.Error("The saves were not backed up, so nothing was opened", e); return; }
        _sizes.Remove(g);
    }
}

// ---------- friend challenge ----------

public sealed record ChallengeCell(string Text, bool Best);
public sealed record ChallengeLine(string What, bool Words, IReadOnlyList<ChallengeCell> Cells);
public sealed record ChallengePerson(string Name, IRelayCommand? Remove);

public sealed partial class ChallengeViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Friend challenge";
    public override string Section { get; } = shell.Page?.Section ?? "Tools";
    public string Name { get => S.Settings.Current.FriendName ?? ""; set { S.Settings.Update(s => s.FriendName = value.Trim() is { Length: > 0 } n ? n[..Math.Min(n.Length, 40)] : null); OnPropertyChanged(); Show(); } }
    [ObservableProperty] public partial IReadOnlyList<MonthChoice> Months { get; private set; } = [];
    [ObservableProperty] public partial MonthChoice? Month { get; set; }
    [ObservableProperty] public partial IReadOnlyList<ChallengePerson> People { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<ChallengeLine> Lines { get; private set; } = [];
    [ObservableProperty] public partial string? Verdict { get; private set; }
    [ObservableProperty] public partial bool Alone { get; private set; }
    private Dictionary<DateOnly, int>? _achievements;
    private FriendMonth? _me;

    public override void Enter() => _ = LoadAsync();
    private async Task LoadAsync()
    {
        _achievements ??= await Task.Run(ReadAchievements);
        Fill(Month?.Month);
    }
    private void Fill(DateOnly? pick)
    {
        var now = DateOnly.FromDateTime(DateTime.Now);
        now = now.AddDays(1 - now.Day);
        Months = [.. Enumerable.Range(0, 12).Select(i => now.AddMonths(-i)).Union(S.Challenge.Months()).OrderDescending().Select(m => new MonthChoice(m.ToString("MMMM yyyy", CultureInfo.CurrentCulture), m))];
        Month = Months.FirstOrDefault(m => m.Month == pick) ?? Months.First(m => m.Month == now);
        Show();
    }
    /// <summary>How many achievements were unlocked in each month, from Steam's own files on this PC.</summary>
    private Dictionary<DateOnly, int> ReadAchievements()
    {
        var d = new Dictionary<DateOnly, int>();
        try
        {
            if (S.Steam.FindSteam() is not { } steam || Achievements.Accounts(steam) is not { Count: > 0 } accounts) return d;
            foreach (var g in S.Library.Games.Where(g => g.Platform == GamePlatform.Steam))
                foreach (var a in Achievements.Read(steam, accounts[0], g.PlatformId)?.All ?? [])
                    if (a is { Unlocked: true, UnlockedUtc: { } at }) { var m = DateOnly.FromDateTime(at.ToLocalTime()); m = m.AddDays(1 - m.Day); d[m] = d.GetValueOrDefault(m) + 1; }
        }
        catch (Exception e) when (SafeIo.IsExpected(e) || e is InvalidDataException) { S.Log.Error("Achievements", e); }
        return d;
    }
    partial void OnMonthChanged(MonthChoice? value) => Show();

    private void Show()
    {
        if (Month is not { } m || _achievements is null) return;
        var from = m.Month.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime();
        _me = Challenge.Mine(Name.Length > 0 ? Name : Controls.Words.Say("You"), m.Month, S.Games.SessionsSince(from.AddDays(-2)), S.Library.Games.ToDictionary(g => g.Id, g => g.Title), _achievements.Count == 0 ? null : _achievements.GetValueOrDefault(m.Month), DateTime.UtcNow, TimeZoneInfo.Local);
        var friends = S.Challenge.Friends(m.Month);
        IReadOnlyList<FriendMonth> all = [_me, .. friends];
        People = [new(_me.Name, null), .. friends.Select(f => new ChallengePerson(f.Name, new RelayCommand(() => { S.Challenge.Remove(f.Name, m.Month); Show(); })))];
        var rows = Challenge.Compare(all);
        var titles = all.SelectMany(p => p.Top.Select(t => t.Title)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Lines = [.. rows.Select(r => new ChallengeLine(r.What, !titles.Contains(r.What), [.. r.Values.Select((v, i) => new ChallengeCell(v is null ? "–" : r.Time ? v == 0 ? "–" : Format.Playtime(TimeSpan.FromMinutes(v.Value)) : $"{v:N0}", friends.Count > 0 && r.Best is { Count: 1 } b && b[0] == i))]))];
        Alone = friends.Count == 0;
        var lead = all.MaxBy(p => p.Minutes)!;
        Verdict = Alone ? null : lead.Minutes == 0 ? "Nobody has played yet this month" : all.Count(p => p.Minutes == lead.Minutes) > 1 ? "It is a draw so far" : lead == _me ? "You played the most" : $"{lead.Name} played the most";
    }

    [RelayCommand]
    private void Save()
    {
        if (Month is not { } m) return;
        if (Name.Length == 0) { S.Toasts.Show("Type your name first", "Your friends see it next to your numbers.", ToastKind.Error); return; }
        Show();
        var d = new SaveFileDialog { Title = "Save your month", Filter = "SleekHub month|*" + Challenge.Extension, FileName = string.Concat($"{Name} {m.Month:yyyy-MM}".Split(Path.GetInvalidFileNameChars())) + Challenge.Extension };
        if (d.ShowDialog() != true) return;
        Shell.Actions.Try(() =>
        {
            File.WriteAllText(d.FileName, Challenge.Write(_me!));
            S.Toasts.Show("Your month is saved", "Send the file to your friends. It holds your name, your hours and your five most played games.", ToastKind.Success, "Show file", () => Shell.Actions.Try(() => Platform.Shell.ShowInExplorer(d.FileName), "The folder did not open"));
        }, "The file was not saved");
    }
    [RelayCommand]
    private void Open()
    {
        var d = new OpenFileDialog { Title = "Open your friends' months", Filter = "SleekHub month|*" + Challenge.Extension, Multiselect = true };
        if (d.ShowDialog() != true) return;
        FriendMonth? last = null;
        foreach (var f in d.FileNames)
            try
            {
                if (new FileInfo(f).Length > 1 << 20) throw new InvalidDataException("That file is far too big for one month.");
                last = Challenge.Read(File.ReadAllText(f));
                if (last.Name.Equals(Name, StringComparison.OrdinalIgnoreCase)) { S.Toasts.Show("That is your own file", "Ask your friends for theirs.", ToastKind.Error); last = null; continue; }
                S.Challenge.Add(last);
            }
            catch (Exception e) when (SafeIo.IsExpected(e) || e is InvalidDataException) { S.Toasts.Error($"{Path.GetFileName(f)} was not opened", e); }
        if (last is not null) Fill(last.Month);
    }
}
