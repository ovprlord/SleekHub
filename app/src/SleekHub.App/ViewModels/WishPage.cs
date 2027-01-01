using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SleekHub.App.Services;
using SleekHub.Core;
using SleekHub.Core.Games;
using SleekHub.Core.Minecraft;
using SleekHub.Core.Mods;

namespace SleekHub.App.ViewModels;

/// <param name="Say">In the language of the app, as it goes into the box.</param>
public sealed record WishExample(string Say, IRelayCommand Use);

/// <summary>Finds mods from a wish in plain words, for the version and loader of one installation.</summary>
public sealed partial class WishViewModel : PageViewModel
{
    public override string Title => "Find mods by feeling";
    public override string Section { get; }
    private readonly Game? _first;
    private ModBrowserViewModel? _browser;
    private IReadOnlyList<KnownFile> _known = [];
    private CancellationTokenSource _cts = new();
    private CancellationTokenSource _reading = new();

    [ObservableProperty] public partial IReadOnlyList<MatchInstall> Packs { get; private set; } = [];
    [ObservableProperty] public partial MatchInstall? Pack { get; set; }
    [ObservableProperty] public partial string? Nothing { get; private set; }
    [ObservableProperty] public partial string Wish { get; set; } = "";
    /// <summary>Mod, ResourcePack or Shader</summary>
    [ObservableProperty] public partial string Kind { get; set; } = "Mod";
    [ObservableProperty] public partial bool Searching { get; private set; }
    [ObservableProperty] public partial string? Message { get; private set; }
    [ObservableProperty] public partial string? Searched { get; private set; }
    [ObservableProperty] public partial string? Left { get; private set; }
    [ObservableProperty] public partial ModBrowserViewModel? Browser { get; private set; }
    [ObservableProperty] public partial IReadOnlyList<ModResult> Best { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<ModResult> Close { get; private set; } = [];
    [ObservableProperty] public partial string CloseTitle { get; private set; } = "";
    public IReadOnlyList<WishExample> Examples { get; }

    public WishViewModel(ShellViewModel shell, Game? first = null, string? wish = null) : base(shell)
    {
        (Section, _first) = (shell.Page?.Section ?? "Tools", first);
        Examples = [.. new[] { "scarier caves", "cozier villages", "realistic weather", "harder monsters", "beautiful forests", "less lag" }.Select(e => Controls.Words.Say(e)).Select(e => new WishExample(e, new RelayCommand(() => { Wish = e; _ = FindAsync(); })))];
        if (wish is { Length: > 0 }) Wish = wish;
    }

    public override void Enter() => _ = LoadAsync();
    public override void Leave() { _cts.Cancel(); _reading.Cancel(); Searching = false; }

    private async Task LoadAsync()
    {
        if (Packs.Count == 0)
        {
            Packs = await Task.Run(() => PackHealthViewModel.Find(S));
            Nothing = Packs.Count == 0 ? "No Minecraft installation with a mod loader was found. Make one in Prism Launcher with Fabric or NeoForge, and it shows up here." : null;
            Pack = Packs.FirstOrDefault(p => p.Game.Id == _first?.Id) ?? Packs.FirstOrDefault();
            if (Wish.Length > 0 && Best.Count == 0) await FindAsync();
        }
        else await ReadAsync(); // mods may have changed on a page opened from here
    }

    partial void OnPackChanged(MatchInstall? value)
    {
        if (value is not { } p) return;
        _known = [];
        _browser = Browser = new ModBrowserViewModel(Shell, () => p.Target, () => _known, () => Blocked(p), ReadAsync);
        (Best, Close, Searched, Message, Left) = ([], [], null, null, null);
        _ = ReadAsync();
        if (Wish.Trim().Length > 0) _ = FindAsync();
    }
    partial void OnKindChanged(string value) { if (Wish.Trim().Length > 0) _ = FindAsync(); }

    private bool Blocked(MatchInstall p)
    {
        if (ModHunt.Load(S.Database, p.Target.GameDir) is { End: HuntEnd.None }) { S.Toasts.Show("Finish finding the bad mod first", "Some of your mods are off for now. Answer the question on the Mods tab, or put them all back.", ToastKind.Error); return true; }
        if (!S.Library.Running.Any(r => r.Game.Id == p.Game.Id)) return false;
        S.Toasts.Show($"Close {p.Game.Title} first", "Mod files cannot be changed while the game is using them.", ToastKind.Error);
        return true;
    }

    /// <summary>Learns which mods are there already, so that they can be marked and what a new one needs is not fetched twice.</summary>
    private async Task ReadAsync()
    {
        if (Pack is not { } p) return;
        _reading.Cancel();
        var ct = (_reading = new()).Token;
        try
        {
            var files = await Task.Run(() => new[] { ContentKind.Mod, ContentKind.ResourcePack, ContentKind.Shader }.SelectMany(k => SafeIo.Files(p.Target.Folder(k))).Where(f => f.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)).ToList(), ct);
            var known = files.Count == 0 ? [] : (await S.Mods.IdentifyAsync(files, ct)).Known;
            if (ct.IsCancellationRequested || Pack != p) return;
            _known = known;
            foreach (var r in Best.Concat(Close)) r.Installed = _browser?.InstalledFile(r.Project) is not null;
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is ModException || SafeIo.IsExpected(e)) { S.Log.Error("Reading the mods of " + p.Game.Title, e); }
    }

    [RelayCommand] private Task Find() => FindAsync();
    private async Task FindAsync()
    {
        _cts.Cancel();
        if (Pack is not { } p || _browser is not { } browser) return;
        var ct = (_cts = new()).Token;
        (Best, Close, Searched, Message, Left) = ([], [], null, null, null);
        var wish = ModWish.Parse(Wish);
        if (wish.Empty) { Searching = false; Message = Wish.Trim().Length == 0 ? null : "Say what it should be about, such as caves, or how it should feel, such as scary."; return; }
        var kind = Enum.Parse<ContentKind>(Kind);
        var queries = wish.Queries(kind);
        Searching = true;
        try
        {
            var sources = new[] { ModSource.Modrinth, ModSource.CurseForge }.Select(S.Mods.Get).Where(s => s.Available).ToList();
            var problems = new List<string>();
            var found = await Task.WhenAll(queries.SelectMany(q => sources.Select(async s =>
            {
                try { return await s.SearchAsync(q.Text, kind, p.Target, 0, ct, ModSort.Best, q.Category); }
                catch (ModException e) { lock (problems) if (!problems.Contains(e.Message)) problems.Add(e.Message); return []; }
            })));
            ct.ThrowIfCancellationRequested();
            var hits = await Task.Run(() => wish.Rank(found), ct);
            ct.ThrowIfCancellationRequested();
            ModResult Row(WishHit h)
            {
                var r = browser.Item(h.Project, kind);
                r.Why = $"Mentions {string.Join(", ", h.Mentions)}";
                return r;
            }
            var (best, close) = (hits.Where(h => h.Full).Take(20).ToList(), hits.Where(h => !h.Full).ToList());
            (Best, Close) = ([.. best.Select(Row)], [.. close.Take(Math.Max(6, 16 - best.Count)).Select(Row)]);
            CloseTitle = best.Count == 0 ? "Nothing has all of it. These come close" : "These have a part of it";
            Searched = "Searched for: " + string.Join(", ", queries.Select(q => q.Text).Where(q => q.Length > 0).Distinct());
            Left = wish.Unknown.Count > 0 && wish.Wanted.Count > 0 ? $"Not in SleekHub's word list, so searched for as it is: {string.Join(", ", wish.Unknown)}" : null;
            Message = hits.Count > 0 ? null : problems.Count > 0 ? string.Join(" ", problems) : $"Nothing was found for {p.Target.Loader} {p.Target.MinecraftVersion}. Try other words, or fewer.";
        }
        catch (OperationCanceledException) { }
        finally { if (_cts.Token == ct) Searching = false; }
    }
}
