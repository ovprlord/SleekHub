using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SleekHub.App.Services;
using SleekHub.Core.Games;

namespace SleekHub.App.ViewModels;

public abstract class PageViewModel(ShellViewModel shell) : ObservableObject
{
    public ShellViewModel Shell => shell;
    protected AppServices S => shell.S;
    public abstract string Title { get; }
    /// <summary>The sidebar entry that stays lit while this page is open.</summary>
    public abstract string Section { get; }
    public virtual void Enter() { }
    public virtual void Leave() { }
    /// <summary>The window went out of sight. Pages that follow live readings stop; work the user started carries on.</summary>
    public virtual void Rest() { }
    public virtual void Wake() { }

    /// <summary>Runs on the UI thread. Library and monitor events arrive on background threads.</summary>
    protected static void OnUi(Action a) => Application.Current?.Dispatcher.InvokeAsync(a);
}

public sealed partial class NavEntry(string key, string label, string icon, Action<string> go) : ObservableObject
{
    public string Key => key;
    public string Label => label;
    public string Icon => icon;
    /// <summary>The pages that look after Windows. They sit together under "This PC".</summary>
    public bool OfPc => key is "Optimizer" or "Debloater" or "Monitor" or "Cleanup" or "Restore";
    [ObservableProperty] public partial bool Selected { get; set; }
    [RelayCommand] private void Go() => go(key);
}

public sealed partial class ShellViewModel : ObservableObject
{
    public AppServices S { get; }
    public GameActions Actions { get; }
    public DialogService Dialogs => S.Dialogs;
    public ToastService Toasts => S.Toasts;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NavTop)), NotifyPropertyChangedFor(nameof(NavPc)), NotifyPropertyChangedFor(nameof(NavEnd))] public partial IReadOnlyList<NavEntry> Nav { get; private set; } = [];
    public IEnumerable<NavEntry> NavTop => Nav.Where(n => n.Key != "Settings" && !n.OfPc);
    public IEnumerable<NavEntry> NavPc => Nav.Where(n => n.OfPc);
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PcHere))] public partial bool PcOpen { get; private set; }
    /// <summary>One of the PC pages is open while their list is not showing.</summary>
    public bool PcHere => (!PcOpen || IsCollapsed) && NavPc.Any(n => n.Selected);
    [RelayCommand] private void TogglePc() { PcOpen = !PcOpen; S.Settings.Update(x => x.SidebarPcOpen = PcOpen); }
    /// <summary>Settings stays at the bottom, away from the pages.</summary>
    public IEnumerable<NavEntry> NavEnd => Nav.Where(n => n.Key == "Settings");
    private readonly Dictionary<string, PageViewModel> _pages = [];
    private readonly Stack<PageViewModel> _back = new();

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Shown))] public partial PageViewModel? Page { get; private set; }
    /// <summary>What the window draws. Nothing while resting, so all of a page's controls and pictures can be released.</summary>
    public PageViewModel? Shown => Resting || Big is not null ? null : Page;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Shown))] public partial bool Resting { get; private set; }
    public void SetResting(bool on)
    {
        if (on == Resting) return;
        Resting = on;
        if (Big is { } b) { if (on) b.Leave(); else b.Enter(); }
        else if (on) Page?.Rest(); else Page?.Wake();
    }

    // ---------- the full-screen view ----------
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Shown), nameof(BigShown))] public partial BigScreenViewModel? Big { get; private set; }
    public BigScreenViewModel? BigShown => Resting ? null : Big;
    [ObservableProperty] public partial bool HasPad { get; set; }
    [ObservableProperty] public partial Core.Input.PadKind PadKind { get; set; }
    partial void OnPadKindChanged(Core.Input.PadKind value) => Big?.Hint();
    partial void OnRestingChanged(bool value) => OnPropertyChanged(nameof(BigShown));
    [RelayCommand]
    public void OpenBig()
    {
        if (Big is not null) { CloseBig(); return; }
        if (Dialogs.Current is not null) return;
        Page?.Rest();
        var b = new BigScreenViewModel(this) { Pad = HasPad };
        if (!Resting) b.Enter();
        Big = b;
    }
    public void CloseBig()
    {
        if (Big is not { } b) return;
        b.Leave();
        Big = null;
        if (!Resting) Page?.Wake();
    }
    /// <summary>To the next or previous entry of the sidebar.</summary>
    public void StepSection(int by)
    {
        var i = Nav.ToList().FindIndex(s => s.Key == Page?.Section) + by;
        Navigate(Nav[(i + Nav.Count) % Nav.Count].Key);
    }
    [ObservableProperty] public partial bool CanGoBack { get; private set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsCollapsed)), NotifyPropertyChangedFor(nameof(PcHere))] public partial bool Collapsed { get; set; }
    /// <summary>Set by a small window. The sidebar then folds by itself, without changing the saved choice.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsCollapsed)), NotifyPropertyChangedFor(nameof(PcHere))] public partial bool Narrow { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsCollapsed)), NotifyPropertyChangedFor(nameof(PcHere))] private partial bool OpenWhileNarrow { get; set; }
    public bool IsCollapsed => Narrow ? !OpenWhileNarrow : Collapsed;
    partial void OnNarrowChanged(bool value) => OpenWhileNarrow = false;
    [ObservableProperty] public partial string? NowPlaying { get; private set; }
    private Game? _playing;

    /// <summary>Raised when a launched game's profile asks SleekHub to get out of the way.</summary>
    public event Action? MinimizeRequested;

    public static readonly (string Key, string Label, string Icon)[] Sections =
    [
        ("Home", "Home", "house"), ("Library", "Game Library", "library"), ("Launcher", "Game Launcher", "rocket"), ("Tools", "Tools", "layout-grid"), ("Anime", "Anime", "tv"), ("Optimizer", "PC Optimizer", "zap"), ("Debloater", "Windows Debloater", "package-x"),
        ("Monitor", "Performance Monitor", "activity"), ("Cleanup", "Cleanup Center", "brush-cleaning"), ("Restore", "Restore Center", "history"), ("Settings", "Settings", "settings"),
    ];

    public ShellViewModel(AppServices s)
    {
        S = s;
        Actions = new GameActions(this);
        Collapsed = s.Settings.Current.SidebarCollapsed;
        PcOpen = s.Settings.Current.SidebarPcOpen;
        var signs = Sections.ToDictionary(x => x.Label, x => x.Icon);
        foreach (var (title, icon) in new[] { ("Playtime", "chart-column"), ("Mod updates", "circle-arrow-up"), ("Browse modpacks", "boxes"), ("Quick Optimize", "zap"), ("Themes", "palette"), ("More themes", "palette"), ("Will it update?", "circle-arrow-up") }) signs[title] = icon;
        foreach (var c in ToolsViewModel.All(this).SelectMany(g => g.Cards)) signs.TryAdd(c.Title, c.Icon);
        Controls.PageFrame.Signs = signs;
        FillNav();
        s.Settings.Changed += () => Application.Current?.Dispatcher.InvokeAsync(FillNav);
        s.Library.RunningChanged += () => Application.Current?.Dispatcher.InvokeAsync(UpdatePlaying);
    }

    /// <summary>The pages this user wants to have. Anime can be left out.</summary>
    public IEnumerable<(string Key, string Label, string Icon)> Wanted => Sections.Where(x => x.Key != "Anime" || S.ShowAnime);
    private void FillNav()
    {
        var want = Wanted.ToList();
        if (want.Select(x => x.Key).SequenceEqual(Nav.Select(n => n.Key))) return;
        if (Page?.Section == "Anime" && want.All(x => x.Key != "Anime")) Navigate("Home");
        if (want.All(x => x.Key != "Anime")) _pages.Remove("Anime");
        Nav = [.. want.Select(x => new NavEntry(x.Key, x.Label, x.Icon, Navigate) { Selected = x.Key == Page?.Section })];
    }

    partial void OnCollapsedChanged(bool value) { if (S.Settings.Current.SidebarCollapsed != value) S.Settings.Update(x => x.SidebarCollapsed = value); }
    [RelayCommand] private void ToggleSidebar() { if (Narrow) OpenWhileNarrow = !OpenWhileNarrow; else Collapsed = !Collapsed; }

    private PageViewModel Get(string key)
    {
        if (_pages.TryGetValue(key, out var p)) return p;
        return _pages[key] = key switch
        {
            "Library" => new LibraryViewModel(this),
            "Launcher" => new LauncherViewModel(this),
            "Tools" => new ToolsViewModel(this),
            "Anime" => new AnimeViewModel(this),
            "Optimizer" => new OptimizerViewModel(this),
            "Debloater" => new DebloaterViewModel(this),
            "Monitor" => new MonitorViewModel(this),
            "Cleanup" => new CleanupViewModel(this),
            "Restore" => new RestoreViewModel(this),
            "Settings" => new SettingsViewModel(this),
            _ => new HomeViewModel(this),
        };
    }

    [RelayCommand]
    public void Navigate(string key)
    {
        var p = Get(key == "Anime" && !S.ShowAnime ? "Home" : key);
        _back.Clear();
        Show(p);
    }

    /// <summary>Opens a page on top of the current one; Back returns here.</summary>
    public void Open(PageViewModel p)
    {
        if (Page is { } c) _back.Push(c);
        Show(p);
    }

    /// <summary>Goes to a section and lets it pick a tab first.</summary>
    public void Navigate<T>(string key, Action<T> prepare) where T : PageViewModel { prepare((T)Get(key)); Navigate(key); }

    [RelayCommand] public void GoBack() { if (_back.TryPop(out var p)) Show(p); }

    private void Show(PageViewModel p)
    {
        if (Page != p) { Page?.Leave(); Page = p; p.Enter(); if (Resting || Big is not null) p.Rest(); }
        foreach (var n in Nav) n.Selected = n.Key == p.Section;
        if (NavPc.Any(n => n.Selected)) PcOpen = true;
        OnPropertyChanged(nameof(PcHere));
        CanGoBack = _back.Count > 0;
    }

    private void UpdatePlaying()
    {
        _playing = S.Library.Running.OrderByDescending(r => r.StartUtc).FirstOrDefault()?.Game;
        NowPlaying = _playing?.Title;
    }
    [RelayCommand] private void OpenPlaying() { if (_playing is { } g) Actions.Open(g); }

    [RelayCommand] private Task Search() => SearchDialog.ShowAsync(this);
    public void RequestMinimize() => MinimizeRequested?.Invoke();
}
