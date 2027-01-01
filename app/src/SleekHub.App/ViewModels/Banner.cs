using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using SleekHub.App.Services;
using SleekHub.Core;
using SleekHub.Core.Games;
using SleekHub.Core.Minecraft;

namespace SleekHub.App.ViewModels;

/// <summary>What the big card says about a game. Each part is missing when there is nothing true to say.</summary>
public sealed record BannerFacts(string Line, string? Update)
{
    public static BannerFacts Read(AppServices s, Game g, bool running)
    {
        var week = PlayLimits.Week(s.Games, DateTime.UtcNow, TimeZoneInfo.Local).Games.FirstOrDefault(x => x.GameId == g.Id)?.Played ?? TimeSpan.Zero;
        var next = AchievementsViewModel.For(s, g) is { } a && Achievements.Left(a) is [{ Hidden: false } first, ..] ? first.Name : null;
        var wait = g.Platform == GamePlatform.Steam && !running && s.Steam.FindSteam() is { } steam ? SteamUpdates.For(steam, g.PlatformId) : null;
        return new(string.Join("  ·  ", new[]
        {
            running ? null : g.LastPlayedUtc is { } d ? $"Played {Format.Ago(d)}" : null,
            week >= TimeSpan.FromMinutes(1) ? $"{Format.Playtime(week)} this week" : null,
            next is null ? null : $"Next achievement: {next}",
        }.OfType<string>()), wait is null ? null : wait.Bytes is { } b ? $"Needs an update before you can play: {Format.Bytes(b)}" : "Needs an update before you can play");
    }
}

public sealed partial class HomeViewModel
{
    /// <summary>The games the big card can show, the last played one first.</summary>
    [ObservableProperty] public partial IReadOnlyList<GameItem> Deck { get; private set; } = [];
    [ObservableProperty] public partial string HeroLine { get; private set; } = "";
    [ObservableProperty] public partial string? HeroUpdate { get; private set; }
    [ObservableProperty] public partial string? FriendsText { get; private set; }
    [ObservableProperty] public partial string FriendsButton { get; private set; } = "";
    public bool Several => Deck.Count > 1;
    public bool Moves => S.Settings.Current.BannerMoves;
    private GameItem? _first;
    private int _facts;
    private DispatcherTimer? _friendsTimer;

    partial void OnHeroChanged(GameItem? value) { value?.FindScene(); Label(); _ = Facts(); }

    private void SetDeck(IReadOnlyList<GameItem> next)
    {
        // The chosen game stays through a new scan. Starting or playing another one brings that one to the front.
        var stay = Hero is { } h && next.Contains(h) && ReferenceEquals(_first, next[0]);
        var keep = Hero;
        _first = next.FirstOrDefault();
        if (!next.SequenceEqual(Deck)) { Deck = next; OnPropertyChanged(nameof(Several)); }
        var want = stay ? keep : _first;
        if (!ReferenceEquals(want, Hero)) Hero = want; else { Hero?.FindScene(); Label(); _ = Facts(); }
    }
    private void Label() => HeroLabel = Hero is not { } h ? "" : h.Running ? "Playing now" : h.Game.LastPlayedUtc is null ? "Ready to play" : ReferenceEquals(h, _first) ? "Continue playing" : "Recently played";

    private async Task Facts()
    {
        var turn = ++_facts;
        if (Hero is not { } h) { (HeroLine, HeroUpdate) = ("", null); return; }
        try
        {
            var (g, on) = (h.Game, h.Running);
            var f = await Task.Run(() => BannerFacts.Read(S, g, on));
            if (turn == _facts) (HeroLine, HeroUpdate) = (f.Line, f.Update);
        }
        catch (Exception e) when (SafeIo.IsExpected(e) || e is System.Text.Json.JsonException or InvalidDataException) { S.Log.Error("Facts for the big card", e); if (turn == _facts) (HeroLine, HeroUpdate) = ("", null); }
    }

    [RelayCommand] private void Previous() => Turn(-1);
    [RelayCommand] private void Next() => Turn(1);
    [RelayCommand]
    private void Turn(int by)
    {
        if (Deck.Count < 2 || Hero is not { } h) return;
        var i = Deck.ToList().IndexOf(h);
        Hero = Deck[((i + by) % Deck.Count + Deck.Count) % Deck.Count];
    }
    [RelayCommand] private async Task ChoosePicture() { if (Hero is { } h && await S.Dialogs.ShowAsync(new BackdropDialog(S, h.Game))) h.FindScene(true); }

    // ---------- friends ----------
    private HostFriend? _host;
    private void WatchFriends(bool on)
    {
        S.Friends.Changed -= FriendsChanged;
        _friendsTimer?.Stop();
        if (!on) return;
        S.Friends.Changed += FriendsChanged;
        ShowFriends();
        if (_friendsTimer is null)
        {
            _friendsTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(1) };
            _friendsTimer.Tick += (_, _) => { if (System.Windows.Application.Current.MainWindow is { IsActive: true }) _ = S.Friends.LookAsync(); };
        }
        _friendsTimer.Start();
        _ = S.Friends.LookAsync();
    }
    private void FriendsChanged() => OnUi(ShowFriends);
    private void ShowFriends()
    {
        var open = S.Friends.All.Where(f => f.Open).ToList();
        var on = S.Friends.All.Where(f => f.State != "OFFLINE").ToList();
        _host = open.Count == 1 ? open[0] : null;
        FriendsButton = _host is not null ? "Ask to join" : "See friends";
        FriendsText = _host is { } h ? h.World.Length > 0 ? $"{h.Name} has a Minecraft world open: {h.World}" : $"{h.Name} has a Minecraft world open"
            : open.Count > 1 ? $"{open.Count} friends have a Minecraft world open"
            : on.Count == 1 ? on[0].State == "ONLINE" ? $"{on[0].Name} is online" : $"{on[0].Name} is playing Minecraft"
            : on.Count > 1 ? $"{on.Count} friends are online" : null;
    }
    [RelayCommand]
    private async Task ToFriends()
    {
        try { await (_host is { } h ? S.Friends.OpenAsync("--friends", h.Key) : S.Friends.OpenAsync("--friends")); }
        catch (Exception e) when (SafeIo.IsExpected(e) || e is System.ComponentModel.Win32Exception or InvalidDataException) { S.Toasts.Error("Sleek Host did not open", e); }
    }
}

public sealed partial class BackdropChoice(string? file, string name, string hint) : ObservableObject
{
    public string? File => file;
    public string Name => name;
    public string Hint => hint;
    [ObservableProperty] public partial bool Chosen { get; set; }
}

/// <summary>Chooses which picture stands behind a game's name on the Home page.</summary>
public sealed partial class BackdropDialog(AppServices s, Game g) : DialogBase
{
    public override string Title => $"Picture behind {g.Title}";
    public override double Width => 760;
    [ObservableProperty] public partial IReadOnlyList<BackdropChoice> Items { get; private set; } = [];
    [ObservableProperty] public partial string Note { get; private set; } = "Looking for your screenshots";
    private bool _begun;
    public IReadOnlyList<BackdropChoice> Start { get { if (!_begun) { _begun = true; _ = Load(); } return []; } }

    private async Task Load()
    {
        var now = s.Settings.Current.Backdrops.GetValueOrDefault(g.Id);
        try
        {
            var shots = await Task.Run(() => GameItem.Shots(s, g));
            var store = await s.Artwork.SceneAsync(g, default);
            var l = new List<BackdropChoice> { new(null, "Automatic", shots.Count > 0 ? "Your newest screenshot" : "A scene from the store") };
            if (now is not null && File.Exists(now) && now != store && !shots.Contains(now)) l.Add(new(now, "Your own picture", ""));
            if (store is not null) l.Add(new(store, "From the store", ""));
            l.AddRange(shots.Take(60).Select(p => new BackdropChoice(p, Format.Ago(File.GetLastWriteTimeUtc(p)), "")));
            (l.FirstOrDefault(x => x.File is not null && x.File == now) ?? l[0]).Chosen = true;
            Items = l;
            Note = shots.Count > 0 ? "Pick one of your screenshots, or a picture from your PC." : "There are no screenshots of this game on this PC yet. You can use any picture.";
        }
        catch (Exception e) when (SafeIo.IsExpected(e)) { Note = e.Message; }
    }
    private void Set(string? file)
    {
        s.Settings.Update(x => { if (file is null) x.Backdrops.Remove(g.Id); else x.Backdrops[g.Id] = file; });
        Finish(true);
    }
    [RelayCommand] private void Pick(BackdropChoice c) => Set(c.File);
    [RelayCommand]
    private void Browse()
    {
        var d = new OpenFileDialog { Title = "Choose a picture", Filter = "Pictures|*.jpg;*.jpeg;*.png;*.webp;*.bmp", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) };
        if (d.ShowDialog() == true) Set(d.FileName);
    }
}
