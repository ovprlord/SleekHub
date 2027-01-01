using System.ComponentModel;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SleekHub.App.Services;
using SleekHub.Core;
using SleekHub.Core.Games;
using SleekHub.Core.Input;

namespace SleekHub.App.ViewModels;

public enum BigKind { Game, App, Clip, Picture }

/// <summary>A game, a pinned app, a clip or a screenshot in big picture mode.</summary>
public sealed partial class BigItem(BigScreenViewModel owner, BigKind kind, string key, string title, string line) : ObservableObject, Controls.IPictured
{
    public BigKind Kind => kind;
    public string Key => key;
    public string Title => title;
    public string Line => line;
    public GameItem? Game { get; init; }
    public string? File { get; init; }
    public string? Cover { get; init; }
    public string? Icon { get; init; }
    public Action? Run { get; init; }
    public bool Favorite => Game?.Favorite == true;
    public bool IsClip => kind == BigKind.Clip;
    /// <summary>The one the controller is on.</summary>
    [ObservableProperty] public partial bool Focused { get; set; }
    [RelayCommand] private void Tap() => owner.Tap(this);
}

/// <summary>One row on the home page. Tall for covers, Wide for videos, Tile for icons.</summary>
public sealed partial class BigShelf(string name, string shape, IReadOnlyList<BigItem> items) : ObservableObject
{
    public string Name => name;
    public string Shape => shape;
    public IReadOnlyList<BigItem> Items => items;
    [ObservableProperty] public partial BigItem? Selected { get; set; } = items.FirstOrDefault();
}

public sealed partial class BigButton(BigScreenViewModel owner, Func<string> name, string icon, Action run, Action<int>? side = null) : ObservableObject
{
    /// <summary>The one thing to do here, drawn larger.</summary>
    public bool Main { get; init; }
    public int Order { get; init; }
    public int Delay => 60 + Order * 70;
    /// <summary>What left and right do, for something with a size.</summary>
    public bool Turn(int by) { if (side is null) return false; side(by); OnPropertyChanged(nameof(Name)); return true; }
    public void Renew() => OnPropertyChanged(nameof(Name));
    public string Name => name();
    public string Icon => icon;
    public void Run() { run(); OnPropertyChanged(nameof(Name)); }
    [ObservableProperty] public partial bool Focused { get; set; }
    [RelayCommand] private void Tap() => owner.Tap(this);
}

public sealed partial class BigTab(string name, Action<BigTab> pick) : ObservableObject
{
    public string Name => name;
    [ObservableProperty] public partial bool Selected { get; set; }
    [RelayCommand] private void Pick() => pick(this);
}
public sealed record BigHint(string Cap, string Text);

/// <summary>One game across the whole screen.</summary>
public sealed partial class BigPage(GameItem item) : ObservableObject
{
    public GameItem Item => item;
    [ObservableProperty] public partial string Facts { get; set; } = "";
    [ObservableProperty] public partial string? Update { get; set; }
    [ObservableProperty] public partial string? Achievements { get; set; }
    [ObservableProperty] public partial double Percent { get; set; }
    public IReadOnlyList<BigButton> Buttons { get; set; } = [];
    [ObservableProperty] public partial BigShelf? Pictures { get; set; }
    public int Button { get; set; }
    public bool Below { get; set; }
}

/// <summary>Between pressing Play and the game being there.</summary>
public sealed partial class BigLaunch(GameItem item) : ObservableObject
{
    public GameItem Item => item;
    public DateTime SinceUtc { get; } = DateTime.UtcNow;
    [ObservableProperty] public partial string Text { get; set; } = "Starting";
}

/// <summary>Nobody has pressed anything for a while: pictures of the user's own games, one after the other, and the time.</summary>
public sealed partial class BigRest(IReadOnlyList<(string File, string Title)> all) : ObservableObject
{
    private int _at;
    private DateTime _next = DateTime.UtcNow.AddSeconds(14);
    [ObservableProperty] public partial string Picture { get; private set; } = all[0].File;
    [ObservableProperty] public partial string Title { get; private set; } = all[0].Title;
    /// <summary>The words change sides with every picture, so nothing burns into the screen.</summary>
    [ObservableProperty] public partial bool Right { get; private set; }
    public void Tick()
    {
        if (DateTime.UtcNow < _next) return;
        _next = DateTime.UtcNow.AddSeconds(14);
        _at = (_at + 1) % all.Count;
        (Picture, Title, Right) = (all[_at].File, all[_at].Title, !Right);
    }
}

/// <summary>Shows a clip or a screenshot across the whole screen.</summary>
public sealed partial class BigViewer(IReadOnlyList<BigItem> items, BigItem first) : ObservableObject
{
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Video), nameof(Picture), nameof(Count))] public partial BigItem Item { get; private set; } = first;
    public string? Video => Item.IsClip ? Item.File : null;
    public string? Picture => Item.IsClip ? null : Item.File;
    public string Count => $"{items.ToList().IndexOf(Item) + 1} / {items.Count}";
    public event Action? PauseAsked;
    public event Action<int>? SkipAsked;
    public void Pause() => PauseAsked?.Invoke();
    public void Skip(int seconds) => SkipAsked?.Invoke(seconds);
    public bool Step(int by)
    {
        var i = items.ToList().IndexOf(Item) + by;
        if (i < 0 || i >= items.Count) return false;
        Item = items[i];
        return true;
    }
}

/// <summary>SleekHub across the whole screen, made for a controller and a sofa. It is SleekHub's own window and never sits on top of a game.</summary>
public sealed partial class BigScreenViewModel : ObservableObject
{
    private readonly ShellViewModel _shell;
    private AppServices S => _shell.S;
    private readonly GameItems _cache;
    private readonly BigSounds _sounds = new();
    private readonly DispatcherTimer _clock = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(10) };
    public IReadOnlyList<BigTab> Tabs { get; }
    [ObservableProperty] public partial string Clock { get; private set; } = "";
    [ObservableProperty] public partial string? Battery { get; private set; }
    [ObservableProperty] public partial string Empty { get; private set; } = "";
    /// <summary>Shows the controller's buttons at the bottom, or the keyboard's.</summary>
    [ObservableProperty] public partial bool Pad { get; set; }
    [ObservableProperty] public partial IReadOnlyList<BigHint> Hints { get; private set; } = [];

    // ---------- what is on show ----------
    [ObservableProperty] public partial IReadOnlyList<BigShelf> Shelves { get; private set; } = [];
    [ObservableProperty] public partial int Row { get; set; }
    [ObservableProperty] public partial IReadOnlyList<BigItem> Grid { get; private set; } = [];
    [ObservableProperty] public partial BigItem? GridSelected { get; set; }
    [ObservableProperty] public partial string GridShape { get; private set; } = "Tall";
    [ObservableProperty] public partial int Columns { get; set; } = 1;
    [ObservableProperty] public partial bool IsHome { get; private set; } = true;
    [ObservableProperty] public partial BigItem? Current { get; private set; }
    [ObservableProperty] public partial string? Scene { get; private set; }
    [ObservableProperty] public partial string Facts { get; private set; } = "";
    [ObservableProperty] public partial BigPage? Page { get; private set; }
    [ObservableProperty] public partial BigViewer? Viewer { get; private set; }
    [ObservableProperty] public partial IReadOnlyList<BigButton>? Menu { get; private set; }
    [ObservableProperty] public partial int TabAt { get; private set; }
    /// <summary>The clip that plays in the background without sound.</summary>
    [ObservableProperty] public partial string? Preview { get; private set; }
    [ObservableProperty] public partial BigLaunch? Launch { get; private set; }
    [ObservableProperty] public partial BigRest? Rest { get; private set; }
    /// <summary>The letter a jump through the library arrived at, for a moment.</summary>
    [ObservableProperty] public partial string? Letter { get; private set; }
    /// <summary>The signs of the two buttons that change the tab, beside the tabs.</summary>
    [ObservableProperty] public partial string TabBack { get; private set; } = "";
    [ObservableProperty] public partial string TabOn { get; private set; } = "";
    private DateTime _pressed = DateTime.UtcNow;
    private System.Windows.Point _mouse;
    private int _letters;
    private static readonly TimeSpan Idle = TimeSpan.FromMinutes(4);
    private const int Home = 0, Library = 1, Apps = 2, Videos = 3;
    private int _tab, _menu, _turn;
    private bool _here, _came;
    private IReadOnlyList<(Clip Clip, string? Game)> _clips = [];

    public BigScreenViewModel(ShellViewModel shell)
    {
        _shell = shell;
        _cache = new GameItems(shell);
        Tabs = [.. new[] { "Home", "Library", "Apps", "Clips" }.Select(n => new BigTab(n, t => Go(Tabs!.ToList().IndexOf(t))))];
        _clock.Tick += (_, _) => Tick();
        Tabs[0].Selected = true;
    }

    public void Enter()
    {
        if (!_came) { _came = true; Sound(BigSound.Open); }
        _here = true;
        S.Library.Changed += Queue; S.Library.RunningChanged += Queue; S.Library.RunningChanged += Came;
        _pressed = DateTime.UtcNow;
        Tick();
        _clock.Start();
        Fill();
        Hint();
        _ = Clips();
    }
    public void Leave()
    {
        _here = false;
        S.Library.Changed -= Queue; S.Library.RunningChanged -= Queue; S.Library.RunningChanged -= Came;
        _clock.Stop();
        (Viewer, Preview, Rest, Launch) = (null, null, null, null); // a video must not go on behind a game
    }
    private void Queue() => System.Windows.Application.Current?.Dispatcher.InvokeAsync(() => { if (_here) Fill(); });
    private void Tick()
    {
        Clock = $"{DateTime.Now:HH:mm}";
        Battery = Platform.Power.BatteryPercent() is { } p ? $"{p}%" : null;
        if (Launch is { } l && DateTime.UtcNow - l.SinceUtc > TimeSpan.FromSeconds(40)) Launch = null; // some games take longer, and some never say that they run
        var window = System.Windows.Application.Current?.MainWindow;
        var at = window is null ? default : System.Windows.Input.Mouse.GetPosition(window);
        if (at != _mouse) { _mouse = at; Wake(); }
        if (Rest is { } r) { if (window is { IsActive: true }) r.Tick(); else Wake(); }
        else if (DateTime.UtcNow - _pressed > Idle && S.Settings.Current.BigRests && window is { IsActive: true } && Viewer is null && Launch is null && _shell.Dialogs.Current is null && S.Library.Running.Count == 0) _ = Sleep();
    }
    /// <summary>Back to what was there. True when there was something to wake from, so that the press does nothing else.</summary>
    [RelayCommand]
    private void Wake()
    {
        _pressed = DateTime.UtcNow;
        if (Rest is null) return;
        Rest = null;
        _clock.Interval = TimeSpan.FromSeconds(10);
        ShowPreview();
    }
    private async Task Sleep()
    {
        _pressed = DateTime.UtcNow; // asked once every few minutes, also without any picture
        var games = S.Library.Games.Where(g => g is { Hidden: false, Installed: true }).OrderByDescending(g => g.LastPlayedUtc).Take(15).ToList();
        var items = _cache.For(games);
        var since = _pressed;
        try
        {
            var l = await Task.Run(() => games.Zip(items).SelectMany(x => GameItem.Shots(S, x.First).Take(4).Append(x.Second.Scene).OfType<string>().Distinct().Select(f => (f, x.First.Title))).ToList());
            if (l.Count == 0 || !_here || since != _pressed) return;
            Random.Shared.Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(l));
            (Preview, Rest) = (null, new BigRest(l));
            _clock.Interval = TimeSpan.FromSeconds(1);
        }
        catch (Exception e) when (SafeIo.IsExpected(e)) { S.Log.Error("Pictures for big picture mode", e); }
    }

    // ---------- starting a game ----------

    private async Task PlayAsync(GameItem g)
    {
        if (g.Running) { ToGame(g); return; }
        Sound(BigSound.Launch);
        var l = Launch = new BigLaunch(g);
        Preview = null;
        Hint();
        if (await _shell.Actions.PlayAsync(g.Game)) return;
        if (ReferenceEquals(l, Launch)) { Launch = null; Hint(); }
    }
    private void ToGame(GameItem g)
    {
        if (S.Library.Running.FirstOrDefault(r => r.Game.Id == g.Game.Id) is not { } r || Platform.Recording.GameWindow.Find(r.Pids.ToHashSet()) is not (not 0 and var w)) { S.Toasts.Show("The game has no window yet"); return; }
        TrayIcon.BringForward(w);
    }
    private void Came() => System.Windows.Application.Current?.Dispatcher.InvokeAsync(async () =>
    {
        if (Page is { } p) foreach (var b in p.Buttons) b.Renew();
        if (Launch is not { } l || S.Library.Running.All(r => r.Game.Id != l.Item.Game.Id)) return;
        l.Text = "Have fun";
        await Task.Delay(2500); // its window comes up over this one
        if (ReferenceEquals(l, Launch)) { Launch = null; Hint(); }
    });

    private void ShowPreview() => Preview = Current is { IsClip: true } c && Page is null && Viewer is null && Menu is null && Rest is null && Launch is null && !S.Settings.Current.SaveResources ? c.File : null;
    private async Task Clips()
    {
        var l = await Task.Run(() =>
        {
            var titles = Core.Games.Clips.Titles(S.Library.Games);
            return Core.Games.Clips.Find([Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)]).OrderByDescending(c => c.ChangedUtc).Take(300).Select(c => (c, Core.Games.Clips.GameOf(c, titles))).ToList();
        });
        if (l.SequenceEqual(_clips)) return;
        _clips = l;
        if (_here) Fill();
    }

    // ---------- making the items ----------

    private BigItem Make(GameItem g) => new(this, BigKind.Game, "g" + g.Game.Id, g.Title, string.Join("  ·  ", new[] { g.Details, g.PlaytimeText }.Distinct())) { Game = g, Cover = g.Cover, Icon = g.Icon };
    private BigItem Make((Clip Clip, string? Game) c) => new(this, BigKind.Clip, "c" + c.Clip.Path, c.Clip.Name, string.Join("  ·  ", new[] { c.Game, Format.Ago(c.Clip.ChangedUtc) }.OfType<string>())) { File = c.Clip.Path, Cover = c.Clip.Path };

    private void Fill()
    {
        var games = S.Library.Games.Where(g => g is { Hidden: false, Installed: true }).ToList();
        var running = S.Library.Running.Select(r => r.Game.Id).ToHashSet();
        IReadOnlyList<BigItem> Of(IEnumerable<Game> l) => [.. _cache.For(l).Select(Make)];
        IReadOnlyList<BigItem> pins = [.. S.Pins.All().Select(p => new BigItem(this, BigKind.App, "p" + p.Id, p.Title, p.IsWebsite ? "Opens in your browser" : "App on this PC") { Icon = p.Icon, Run = () => _shell.Actions.Start(p.Launch, p.Title) })];
        var (keep, row) = (Current?.Key, Row);
        if (_tab == Home)
        {
            var was = Shelves.ToDictionary(s => s.Name, s => s.Selected?.Key);
            var played = games.Where(g => g.LastPlayedUtc is not null || running.Contains(g.Id)).OrderByDescending(g => running.Contains(g.Id)).ThenByDescending(g => g.LastPlayedUtc).Take(12).ToList();
            var l = new List<BigShelf>
            {
                new("Continue playing", "Tall", Of(played)),
                new("Favourites", "Tall", Of(games.Where(g => g.Favorite).OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase).Take(30))),
                new("Newest clips", "Wide", [.. _clips.Take(12).Select(Make)]),
                new("Pinned", "Tile", pins),
                new("Recently added", "Tall", Of(games.Except(played).OrderByDescending(g => g.AddedUtc).Take(12))),
            };
            l.RemoveAll(s => s.Items.Count == 0);
            foreach (var s in l) if (was.TryGetValue(s.Name, out var k) && s.Items.FirstOrDefault(i => i.Key == k) is { } same) s.Selected = same;
            foreach (var s in l) s.PropertyChanged += (o, e) => { if (e.PropertyName == nameof(BigShelf.Selected) && Shelves.Contains(s)) { Row = Shelves.ToList().IndexOf(s); Settle(); } };
            Shelves = l;
            // A row can come in above, such as the clips once they are found.
            var at = l.FindIndex(s => s.Selected?.Key == keep && keep is not null);
            Row = at >= 0 ? at : Math.Clamp(row, 0, Math.Max(0, l.Count - 1));
            Empty = l.Count > 0 ? "" : "Games you play show up here";
        }
        else
        {
            GridShape = _tab switch { Library => "Tall", Apps => "Tile", _ => "Wide" };
            Grid = _tab switch { Library => Of(games.OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase)), Apps => pins, _ => [.. _clips.Select(Make)] };
            GridSelected = Grid.FirstOrDefault(i => i.Key == keep) ?? Grid.FirstOrDefault();
            Empty = Grid.Count > 0 ? "" : _tab switch { Library => "No games found yet", Apps => "Websites and apps you pin show up here", _ => "Videos from your Videos folder show up here" };
        }
        Settle();
        if (Page is { } p && !games.Any(g => g.Id == p.Item.Game.Id)) Page = null;
    }

    partial void OnRowChanged(int value) => Settle();
    partial void OnGridSelectedChanged(BigItem? value) => Settle();
    partial void OnPadChanged(bool value) => Hint();

    /// <summary>Works out which item the controller is on, and what the top of the screen says about it.</summary>
    private void Settle()
    {
        var now = _tab == Home ? Row >= 0 && Row < Shelves.Count ? Shelves[Row].Selected : null : GridSelected;
        if (ReferenceEquals(now, Current)) return;
        if (Current is { } was) { was.Focused = false; if (was.Game is { } o) o.PropertyChanged -= SceneFound; }
        Current = now;
        if (now is null) { (Scene, Facts, Preview) = (null, "", null); return; }
        now.Focused = true;
        if (now.Game is { } g) g.PropertyChanged += SceneFound;
        Hint();
        ShowPreview();
        _ = Tell(now);
    }
    private void SceneFound(object? s, PropertyChangedEventArgs e) { if (ReferenceEquals(s, Current?.Game) && e.PropertyName == nameof(GameItem.Backdrop)) Scene = Current!.Game!.Scene; }
    private async Task Tell(BigItem i)
    {
        var turn = ++_turn;
        Facts = "";
        await Task.Delay(260); // whoever runs along a row does not want every picture on the way
        if (turn != _turn || !_here) return;
        if (i.Game is not { } g) { Scene = i.Cover; return; }
        Scene = g.Scene;
        g.FindScene();
        var (game, on) = (g.Game, g.Running);
        try { var f = await Task.Run(() => BannerFacts.Read(S, game, on)); if (turn == _turn) Facts = f.Update is { } u ? f.Line.Length > 0 ? $"{f.Line}  ·  {u}" : u : f.Line; }
        catch (Exception e) when (SafeIo.IsExpected(e) || e is System.Text.Json.JsonException or InvalidDataException) { S.Log.Error("Facts for big picture mode", e); }
    }

    private void Go(int tab)
    {
        tab = Math.Clamp(tab, 0, Tabs.Count - 1);
        (Viewer, Page) = (null, null);
        CloseMenu();
        if (tab == _tab) { Hint(); ShowPreview(); return; }
        _tab = TabAt = tab;
        for (var i = 0; i < Tabs.Count; i++) Tabs[i].Selected = i == tab;
        IsHome = tab == Home;
        Fill();
        Hint();
        Sound(BigSound.Move);
    }

    // ---------- what a press does ----------

    private void Sound(BigSound s) { if (S.Settings.Current.BigSounds) _sounds.Play(s); }

    public void Press(PadKey k)
    {
        if (Rest is not null) { Wake(); return; }
        _pressed = DateTime.UtcNow;
        if (Launch is not null) { if (k == PadKey.Back) { Launch = null; Sound(BigSound.Back); Hint(); } return; }
        if (Menu is not null) InMenu(k);
        else if (k == PadKey.Menu) OpenMenu();
        else if (Viewer is { } v) InViewer(v, k);
        else if (Page is { } p) InPage(p, k);
        else if (k is PadKey.PreviousTab or PadKey.NextTab) Go(_tab + (k == PadKey.NextTab ? 1 : -1));
        else if (k == PadKey.Back) { Sound(BigSound.Back); if (_tab == Home) OpenMenu(); else Go(Home); }
        else if (k == PadKey.Accept) { if (Current is { } c) Accept(c); }
        else if (k == PadKey.Details) { if (Current?.Game is { } play) _ = PlayAsync(play); }
        else if (k == PadKey.Favorite) { if (Current?.Game is { } g) { Sound(BigSound.Accept); _shell.Actions.ToggleFavorite(g.Game); } }
        else if (_tab == Home) InShelves(k);
        else InGrid(k);
    }

    public void Tap(BigItem i)
    {
        if (Page is { } p) { Accept(i); return; }
        if (ReferenceEquals(i, Current)) { Accept(i); return; }
        if (_tab == Home) { if (Shelves.FirstOrDefault(s => s.Items.Contains(i)) is { } s) { s.Selected = i; Row = Shelves.ToList().IndexOf(s); } }
        else GridSelected = i;
        Sound(BigSound.Move);
    }
    public void Tap(BigButton b) { Sound(BigSound.Accept); b.Run(); }

    private void Accept(BigItem i)
    {
        Sound(BigSound.Accept);
        switch (i.Kind)
        {
            case BigKind.Game: OpenPage(i.Game!); break;
            case BigKind.App: i.Run?.Invoke(); break;
            default:
                IReadOnlyList<BigItem> all = Page?.Pictures?.Items ?? (_tab == Home ? Shelves.FirstOrDefault(s => s.Items.Contains(i))?.Items : Grid) ?? [i];
                Preview = null;
                Viewer = new BigViewer(all, i);
                Hint();
                break;
        }
    }

    private void InShelves(PadKey k)
    {
        if (Shelves.Count == 0) return;
        var s = Shelves[Math.Clamp(Row, 0, Shelves.Count - 1)];
        if (k is PadKey.Up or PadKey.Down) { var to = Math.Clamp(Row + (k == PadKey.Down ? 1 : -1), 0, Shelves.Count - 1); if (to != Row) { Row = to; Sound(BigSound.Move); } return; }
        Along(s, k switch { PadKey.Left => -1, PadKey.Right => 1, PadKey.PageBack => -5, _ => 5 });
    }
    private bool Along(BigShelf s, int by)
    {
        var i = s.Selected is null ? 0 : s.Items.ToList().IndexOf(s.Selected);
        var to = Math.Clamp(i + by, 0, s.Items.Count - 1);
        if (to == i) return false;
        s.Selected = s.Items[to];
        Sound(BigSound.Move);
        return true;
    }

    private void InGrid(PadKey k)
    {
        if (Grid.Count == 0) return;
        var l = Grid.ToList();
        var i = GridSelected is null ? 0 : l.IndexOf(GridSelected);
        var to = k switch { PadKey.Left => i - 1, PadKey.Right => i + 1, PadKey.Up => i - Columns < 0 ? i : i - Columns, PadKey.Down => i + Columns, _ => _tab == Library ? BigLetters.Jump(l.ConvertAll(x => x.Title), i, k == PadKey.PageForward ? 1 : -1) : i + (k == PadKey.PageForward ? 3 : -3) * Columns };
        to = Math.Clamp(to, 0, l.Count - 1);
        if (to == i) return;
        GridSelected = l[to];
        Sound(BigSound.Move);
        if (_tab == Library && k is PadKey.PageBack or PadKey.PageForward) _ = ShowLetterAsync(BigLetters.Of(l[to].Title).ToString());
    }
    private async Task ShowLetterAsync(string letter)
    {
        var mine = ++_letters;
        Letter = letter;
        await Task.Delay(900);
        if (mine == _letters) Letter = null;
    }

    // ---------- the page of a game ----------

    private void OpenPage(GameItem g)
    {
        var p = new BigPage(g);
        p.Buttons =
        [
            new(this, () => g.Running ? "Back to the game" : "Play", "play", () => _ = PlayAsync(g)) { Main = true },
            new(this, () => g.FavoriteLabel, "star", () => _shell.Actions.ToggleFavorite(g.Game)) { Order = 1 },
            new(this, () => "Open its page in SleekHub", "panel-left", () => { _shell.CloseBig(); _shell.Actions.Open(g.Game); }) { Order = 2 },
        ];
        p.Buttons[0].Focused = true;
        Page = p;
        Preview = null;
        Sound(BigSound.Accept);
        Hint();
        _ = Load(p);
    }
    private async Task Load(BigPage p)
    {
        var (g, on) = (p.Item.Game, p.Item.Running);
        try
        {
            var (f, a, shots) = await Task.Run(() => (BannerFacts.Read(S, g, on), AchievementsViewModel.For(S, g), GameItem.Shots(S, g)));
            if (!ReferenceEquals(p, Page)) return;
            (p.Facts, p.Update) = (f.Line, f.Update);
            if (a is { All.Count: > 0 })
            {
                var got = a.All.Count(x => x.Unlocked);
                (p.Achievements, p.Percent) = ($"{got} of {a.All.Count} achievements", 100.0 * got / a.All.Count);
            }
            List<BigItem> l = [.. _clips.Where(c => c.Game == g.Title).Take(10).Select(Make), .. shots.Take(30).Select(f => new BigItem(this, BigKind.Picture, "s" + f, Path.GetFileNameWithoutExtension(f), Format.Ago(File.GetLastWriteTimeUtc(f))) { File = f, Cover = f })];
            if (l.Count > 0) p.Pictures = new BigShelf("Clips and screenshots", "Wide", l);
        }
        catch (Exception e) when (SafeIo.IsExpected(e) || e is System.Text.Json.JsonException or InvalidDataException) { S.Log.Error("Game page in big picture mode", e); }
    }
    private void InPage(BigPage p, PadKey k)
    {
        switch (k)
        {
            case PadKey.Back: Page = null; Sound(BigSound.Back); Hint(); ShowPreview(); return;
            case PadKey.Details: _ = PlayAsync(p.Item); return;
            case PadKey.Accept: if (p.Below) { if (p.Pictures?.Selected is { } i) Accept(i); } else { Sound(BigSound.Accept); p.Buttons[p.Button].Run(); } return;
            case PadKey.Favorite: p.Buttons[1].Run(); Sound(BigSound.Accept); return;
            case PadKey.Up or PadKey.Down:
                var below = k == PadKey.Down && p.Pictures is not null;
                if (below == p.Below) return;
                p.Below = below;
                p.Buttons[p.Button].Focused = !below;
                if (p.Pictures?.Selected is { } s) s.Focused = below;
                Sound(BigSound.Move);
                return;
        }
        var by = k switch { PadKey.Left => -1, PadKey.Right => 1, PadKey.PageBack => -4, PadKey.PageForward => 4, _ => 0 };
        if (by == 0) return;
        if (p.Below && p.Pictures is { } shelf)
        {
            var was = shelf.Selected;
            if (!Along(shelf, by)) return;
            if (was is not null) was.Focused = false;
            shelf.Selected!.Focused = true;
            return;
        }
        var to = Math.Clamp(p.Button + Math.Sign(by), 0, p.Buttons.Count - 1);
        if (to == p.Button) return;
        p.Buttons[p.Button].Focused = false;
        p.Buttons[p.Button = to].Focused = true;
        Sound(BigSound.Move);
    }

    private void InViewer(BigViewer v, PadKey k)
    {
        switch (k)
        {
            case PadKey.Back: Viewer = null; Sound(BigSound.Back); Hint(); ShowPreview(); break;
            case PadKey.Accept when v.Video is not null: v.Pause(); break;
            case PadKey.Left or PadKey.Right when v.Video is not null: v.Skip(k == PadKey.Left ? -5 : 5); break;
            case PadKey.Left or PadKey.Up or PadKey.PreviousTab or PadKey.PageBack: if (v.Step(-1)) Hint(); break;
            case PadKey.Right or PadKey.Down or PadKey.NextTab or PadKey.PageForward: if (v.Step(1)) Hint(); break;
        }
    }

    // ---------- the menu ----------

    private void OpenMenu()
    {
        Sound(BigSound.Accept);
        _menu = 0;
        Preview = null;
        var loud = Platform.Volumes.Master();
        Menu =
        [
            new(this, () => "Leave big picture", "arrow-left", _shell.CloseBig),
            .. loud is null ? Array.Empty<BigButton>() : [new BigButton(this, () => $"Volume: {loud}%", "volume-2", () => { }, by => { loud = Math.Clamp(loud.Value + by * 5, 0, 100); Platform.Volumes.SetMaster(loud.Value); })],
            new(this, () => S.Settings.Current.BigAtStart ? "Open in big picture: on" : "Open in big picture: off", "rocket", () => S.Settings.Update(x => x.BigAtStart = !x.BigAtStart)),
            new(this, () => S.Settings.Current.BigSounds ? "Sounds: on" : "Sounds: off", "music", () => S.Settings.Update(x => x.BigSounds = !x.BigSounds)),
            new(this, () => S.Settings.Current.BigRests ? "Pictures when idle: on" : "Pictures when idle: off", "image", () => S.Settings.Update(x => x.BigRests = !x.BigRests)),
            new(this, () => "Put the PC to sleep", "moon", () => _ = Power(true)),
            new(this, () => "Shut down the PC", "power", () => _ = Power(false)),
        ];
        Menu[0].Focused = true;
        Hint();
    }
    private void CloseMenu() { Menu = null; ShowPreview(); }
    [RelayCommand] private void ShowMenu() { if (Menu is null) OpenMenu(); else { CloseMenu(); Hint(); } }
    private void InMenu(PadKey k)
    {
        switch (k)
        {
            case PadKey.Back or PadKey.Menu: CloseMenu(); Sound(BigSound.Back); Hint(); break;
            case PadKey.Accept: Sound(BigSound.Accept); Menu![_menu].Run(); break;
            case PadKey.Left or PadKey.Right: if (Menu![_menu].Turn(k == PadKey.Left ? -1 : 1)) Sound(BigSound.Move); break;
            case PadKey.Up or PadKey.Down:
                var to = Math.Clamp(_menu + (k == PadKey.Down ? 1 : -1), 0, Menu!.Count - 1);
                if (to == _menu) return;
                Menu[_menu].Focused = false;
                Menu[_menu = to].Focused = true;
                Sound(BigSound.Move);
                break;
        }
    }
    private async Task Power(bool sleep)
    {
        CloseMenu();
        Hint();
        if (!await S.Dialogs.ConfirmAsync(sleep ? "Put the PC to sleep?" : "Shut down the PC?", sleep ? "Everything stays open and is there again when you wake it." : "Save your work in other programs first.", sleep ? "Sleep" : "Shut down", !sleep)) return;
        try { await Task.Run(() => { if (sleep) Platform.PcOff.Sleep(); else Platform.PcOff.ShutDown(); }); }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException) { S.Toasts.Error("Windows did not do that", e); }
    }

    /// <summary>The buttons at the bottom, with the signs of the controller in use.</summary>
    public void Hint()
    {
        BigHint? H(string pad, string key, string text) => (Pad ? PadCaps.Of(_shell.PadKind, pad) : key) is { } cap ? new(cap, text) : null;
        var sides = (H("LB  RB", "Q  E", "")?.Cap ?? "").Split("  ");
        (TabBack, TabOn) = sides.Length == 2 ? (sides[0], sides[1]) : ("", "");
        IReadOnlyList<BigHint?> all = Launch is not null ? [H("B", "Esc", "Hide this")] : Menu is not null ? [H("A", "Enter", "Choose"), H("B", "Esc", "Back")]
            : Viewer is { } v ? v.Video is not null ? [H("A", "Enter", "Pause"), H("LB  RB", "Up  Down", "Next clip"), H("B", "Esc", "Back")] : [H("LB  RB", "Left  Right", "Next picture"), H("B", "Esc", "Back")]
            : Page is not null ? [H("A", "Enter", "Choose"), H("Y", "D", "Play"), H("X", "F", "Favourite"), H("B", "Esc", "Back")]
            : [H("A", "Enter", Current?.Kind is BigKind.Clip ? "Watch" : "Open"), .. Current?.Game is null ? Array.Empty<BigHint?>() : [H("Y", "D", "Play"), H("X", "F", "Favourite")], .. _tab == Library ? new BigHint?[] { H("LT  RT", "PgUp  PgDn", "Next letter") } : [], H("≡", "Esc", "Menu")];
        Hints = [.. all.OfType<BigHint>()];
    }
}
