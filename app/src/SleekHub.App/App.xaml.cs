using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using SleekHub.App.Controls;
using SleekHub.App.Services;
using SleekHub.App.ViewModels;
using SleekHub.Core;
using SleekHub.Core.Data;
using SleekHub.Core.Games;
using SleekHub.Core.Minecraft;
using SleekHub.Core.Monitoring;
using SleekHub.Platform;

namespace SleekHub.App;

public partial class App : Application
{
    private AppServices _s = null!;
    private ShellViewModel _shell = null!;
    private MainWindow? _window;
    private TrayIcon? _tray;
    private Hotkeys? _keys;
    private Overlay? _overlay;
    private ControllerInput? _pad;
    private Mutex? _single, _alsoPortable;
    private readonly CancellationTokenSource _stop = new();
    private static string InstanceName => "SleekHub-" + (WindowsIdentity.GetCurrent().User?.Value ?? "user");

    [STAThread]
    public static int Main(string[] args)
    {
        Guard.Up();
        // The administrator helper: handles one confirmed batch and exits, without ever creating a window.
        if (args is [SystemOps.WorkerSwitch, var pipe]) return SystemOps.RunWorker(pipe);
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var dataAt = Array.IndexOf(e.Args, "--data");
        var data = dataAt >= 0 && dataAt + 1 < e.Args.Length ? Path.GetFullPath(e.Args[dataAt + 1]) : null; // a separate profile, used for testing
        // Windows shows a 32-bit program other folders and settings than it uses itself, so the system tools would look in the wrong places.
        if (data is null && !Environment.Is64BitProcess && Environment.Is64BitOperatingSystem)
        {
            Words.Use("");
            MessageBox.Show(Words.Say("This is the SleekHub for 32-bit Windows, and yours is 64-bit. Please download the other one from the SleekHub website."), "SleekHub", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(0);
            return;
        }
        // A new version opens while the one it replaces is still closing.
        var after = Array.IndexOf(e.Args, "--updated");
        if (after >= 0 && after + 1 < e.Args.Length && int.TryParse(e.Args[after + 1], out var pid))
            try { using var p = System.Diagnostics.Process.GetProcessById(pid); p.WaitForExit(60_000); }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { } // it is gone already
        AppServices.PortableData = data is null ? Portable.DataFor(Environment.ProcessPath) : null;
        if (data is null)
        {
            var name = InstanceName;
            if (AppServices.PortableData is not null)
            {
                Words.Use("");
                _alsoPortable = new Mutex(true, name + "-portable", out var firstHere);
                if (!firstHere) { SignalFirst(PlayArg(e.Args)); Shutdown(0); return; }
            }
            _single = new Mutex(true, name, out var first);
            if (!first && AppServices.PortableData is not null)
            {
                MessageBox.Show(Words.Say("Another SleekHub is open on this PC.\n\nRight-click its icon next to the clock, choose Quit, and start this one again."), "SleekHub", MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown(0);
                return;
            }
            if (!first) { SignalFirst(PlayArg(e.Args)); Shutdown(0); return; }
            // The same program under its old name would write to the same data.
            if (Mutex.TryOpenExisting(OwnFolder.Before + InstanceName[OwnFolder.Name.Length..], out var old))
            {
                old.Dispose();
                MessageBox.Show(Words.Say("SleekOS is now called SleekHub, and the old one is still open.\n\nRight-click its icon next to the clock, choose Quit, and start SleekHub again."), "SleekHub", MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown(0);
                return;
            }
        }
        Words.Use(""); // until the settings are read
        try
        {
            if (AppServices.PortableData is { } p) Portable.Arrive(p, AppServices.ThisPc);
            _s = new AppServices(data ?? AppServices.PortableData);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            MessageBox.Show(Words.Say($"SleekHub could not open its data folder, so it cannot start.\n\n{ex.Message}"), "SleekHub", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }
        HookErrors();
        if (data is null && AppServices.PortableData is null) try { AppServices.MoveStartEntry(); } catch (Exception ex) when (SafeIo.IsExpected(ex)) { _s.Log.Error("Start with Windows", ex); }
        _s.Log.Info($"SleekHub {AppServices.Version} starting");
        ImageLoader.Http = _s.Http;
        ImageLoader.KeepFolder = Path.Combine(_s.DataDir, "pictures");
        ImageLoader.ExeIcon = ArtworkService.ExeIcon;
        ImageLoader.VideoPicture = ArtworkService.VideoPicture;
        _keys = new Hotkeys();
        if (e.Args.Contains("--untranslated")) Words.Check((code, text) => _s.Log.Info($"UNTRANSLATED {code} {text.Replace("\n", "\\n")}"));
        ApplySettings();
        _s.Settings.Changed += () => Dispatcher.InvokeAsync(ApplySettings);
        SystemEvents.UserPreferenceChanged += (_, a) => { if (a.Category == UserPreferenceCategory.General) Dispatcher.InvokeAsync(ApplySettings); };

        _shell = new ShellViewModel(_s);
        _s.Tuner.Ended += () => Dispatcher.BeginInvoke(ShowWindow); // it was minimised when the game opened, and now there is a result
        _shell.MinimizeRequested += () => { if (_window is { IsVisible: true } w) w.WindowState = WindowState.Minimized; };
        _s.Changes.ResolveInterrupted();
        _s.Monitor.Start();
        _shell.Navigate(_s.Settings.Current.StartPage);

        _tray = new TrayIcon("SleekHub");
        _tray.Clicked += ShowWindow;
        _tray.MenuRequested += TrayMenu;
        var play = PlayArg(e.Args);
        var quiet = play is not null || e.Args.Contains("--minimized");
        if (!quiet) { ShowWindow(); if (_s.Settings.Current.StartMinimized) _window!.WindowState = WindowState.Minimized; }
        else SetOutOfSight(true);
        if (!quiet && _s.Settings.Current.BigAtStart) _shell.OpenBig();

        WireLibrary();
        _overlay = new Overlay(_s);
        _s.Library.Start();
        if (data is null) { _ = ListenAsync(); _s.Library.Changed += () => Dispatcher.InvokeAsync(UpdateJumpList, DispatcherPriority.Background); UpdateJumpList(); }
        if (play is { } id) PlayFromOutside(id);
        _s.Restart = () => Restart(data);
        WatchUpdates();
        if (after >= 0) _s.Toasts.Show($"SleekHub is now version {AppServices.Version}", null, ToastKind.Success);
        if (Environment.ProcessPath is { } exe) _ = Task.Run(async () => { await Task.Delay(5000); SelfUpdate.Tidy(SelfUpdate.Real(exe)); });
    }

    private void WireLibrary()
    {
        var lib = _s.Library;
        lib.NewGamesFound += g => { if (_s.Settings.Current.NotifyNewGames) Notify(g.Count == 1 ? $"{g[0].Title} added" : $"{g.Count} games added", "They are in your library now."); };
        WatchPc();
        WatchFreeGames();
        WatchTools();
        WatchAnime();
        WatchLimits();
        WatchServers();
        WatchNight();
        WatchOff();
        WatchSeries();
        WatchChanges();
        WatchSharedPacks();
        WatchMods();
        lib.RunningChanged += () => _ = Task.Run(_s.PackSettings.Look);
        lib.RunningChanged += () => _ = Task.Run(async () => { try { await _s.WorldGuard.LookAsync(Notify, _stop.Token); } catch (OperationCanceledException) { } });
        lib.SessionEnded += (g, t) => _ = KeepSettingsAsync(g);
        lib.Changed += () => { if (_s.Settings.Current.Look is { Picture: "Game" } or { GameColors: true }) Dispatcher.InvokeAsync(Paint, DispatcherPriority.Background); };
        lib.BreakDue += (g, t) => Notify("Time for a short break?", $"You have been playing {g.Title} for {Format.Playtime(t)}.");
        lib.SessionEnded += (g, t) => { if (_s.Settings.Current.NotifyGameSessions && t > TimeSpan.FromMinutes(1)) Notify(g.Title, $"You played for {Format.Playtime(t)}."); };
        lib.SessionEnded += (g, t) => { if (_s.Settings.Current.BackUpWorldsAfterPlaying && g.Platform is GamePlatform.Prism or GamePlatform.Minecraft) _ = BackUpWorldsAsync(g, t); };
        lib.SessionEnded += (g, t) => { if (_s.Saves.Folder(g.Id) is { Automatic: true }) _ = BackUpSavesAsync(g, t); };
        lib.SessionEnded += (g, t) => { if (_s.Settings.Current.BackUpAllSaves && _s.Saves.Folder(g.Id) is null && g.Platform is not (GamePlatform.Prism or GamePlatform.Minecraft or GamePlatform.Roblox)) _ = BackUpSavesAsync(g, t); };
        lib.SessionEnded += (g, t) => { if (_s.Settings.Current.NotifyCrashes || g.Platform is GamePlatform.Prism or GamePlatform.Minecraft) _ = LookAtCrashAsync(g, t); };
        lib.Changed += WatchMoves;
        // Whoever plays from the sofa comes back to where they started.
        lib.SessionEnded += (_, _) => Dispatcher.InvokeAsync(async () => { await Task.Delay(1500); if (_shell.Big is not null && _s.Library.Running.Count == 0) ShowWindow(); });
        _s.Sounds.Changed += () => Dispatcher.InvokeAsync(SetSoundKeys);
        _ = Task.Run(async () => { await Task.Delay(TimeSpan.FromSeconds(30)); ClearTestCopies(); });
        _ = _s.Tuner.SettleAsync(_stop.Token); // left over if SleekHub or the PC went down while settings were tried
        // Starting a game lifts efficiency mode; once the game is up SleekHub steps back again.
        lib.Launched += (_, _) => Dispatcher.InvokeAsync(async () => { await Task.Delay(15_000); if (_shell.Resting) Efficiency.Set(true); });
        _s.PacksFilled += l => Notify("Sleek Host was added", $"{(l.Count > 3 ? $"{l[0]}, {l[1]} and {l.Count - 2} more modpacks have it" : string.Join(", ", l) + (l.Count == 1 ? " has it" : " have it"))}, so you can play in your worlds with friends. Change this under Settings, Minecraft.");
        // Covers are fetched after a scan settles, and only when something is missing.
        var last = DateTime.MinValue;
        lib.Changed += () =>
        {
            if (lib.Scanning || lib.LastScanUtc is not { } at || at == last) return;
            last = at;
            _ = Task.Run(_s.FillPacks);
            _ = Task.Run(async () => { try { if (await _s.Artwork.FillMissingAsync(lib.Games, _stop.Token) + await _s.Artwork.PackIconsAsync(lib.Games, _s.Minecraft, _s.Mods, _stop.Token) > 0) lib.Reload(); } catch (OperationCanceledException) { } });
        };
    }

    /// <summary>In the window when it is on screen, otherwise as a Windows notification.</summary>
    private readonly HeatWatch _heat = new();
    private readonly SpaceWatch _space = new();
    private Timer? _spaceTimer;
    private void WatchPc()
    {
        var c = _s.Settings.Current;
        void Follow() => _s.Monitor.WatchHeat(c.WarnAboveDegrees > 0 && _s.Library.Running.Count > 0);
        _s.Library.RunningChanged += Follow;
        _s.Settings.Changed += Follow;
        _s.Monitor.Sampled += m =>
        {
            if (c.WarnAboveDegrees <= 0) return;
            var gpu = (m.GpuTemp ?? 0) >= (m.CpuTemp ?? 0);
            if (_heat.Add(gpu ? m.GpuTemp : m.CpuTemp, c.WarnAboveDegrees, m.TimeUtc)) Notify($"Your {(gpu ? "graphics card" : "processor")} is at {(gpu ? m.GpuTemp : m.CpuTemp):0}°", "It has been hot for a minute. Check that the PC's vents are clear and its fans are turning.");
        };
        _spaceTimer = new Timer(_ =>
        {
            try { _s.DriveLog.NoteToday(_s.Paths.FixedDriveRoots); } catch (Exception e) { _s.Log.Error("Free space note", e); } // nothing may escape a timer
            if (!c.NotifyLowSpace) return;
            foreach (var root in _s.Paths.FixedDriveRoots)
                try { var d = new DriveInfo(root); if (d.IsReady && _space.Add(root, d.AvailableFreeSpace, d.TotalSize)) Notify($"{root.TrimEnd('\\')} is almost full", $"{Format.Bytes(d.AvailableFreeSpace)} left. The Cleanup Center shows what takes up the space."); }
                catch (Exception e) when (SafeIo.IsExpected(e)) { }
        }, null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(30));
    }

    private Timer? _freeTimer;
    private DateTime _freeAsked;
    /// <summary>Looks once an hour whether it is time, and asks the shops twice a day. Off unless the user turned it on.</summary>
    private void WatchFreeGames() => _freeTimer = new Timer(async _ =>
    {
        if (!_s.Settings.Current.NotifyFreeGames || DateTime.UtcNow - _freeAsked < TimeSpan.FromHours(12)) return;
        _freeAsked = DateTime.UtcNow;
        try { if (await _s.FreeGames.NewsAsync(_stop.Token) is var (title, text)) Notify(title, text); }
        catch (OperationCanceledException) { }
        catch (Exception e) { _s.Log.Error("Free games", e); } // nothing may escape a timer
    }, null, TimeSpan.FromMinutes(2), TimeSpan.FromHours(1));

    private Timer? _animeTimer;
    private DateTime _animeAsked;
    /// <summary>Tells when an episode of a followed show airs. Works from saved times and asks AniList for new ones twice a day. Off unless the user turned it on.</summary>
    private void WatchAnime() => _animeTimer = new Timer(async _ =>
    {
        try
        {
            if (!_s.Settings.Current.NotifyAnime || !_s.ShowAnime) return;
            if (_s.Anime.TakeNews(DateTime.UtcNow) is { Count: > 0 } l)
                Notify(l.Count == 1 ? $"{l[0].Show.Info.Title}: episode {l[0].Episode} is airing" : $"{l.Count} shows have a new episode", l.Count == 1 ? $"{l[0].Show.Where} may add it a little later." : string.Join(", ", l.Select(x => x.Show.Info.Title)));
            // Twice a day when all is well, and no more than hourly when AniList does not answer.
            if (DateTime.UtcNow - _animeAsked < TimeSpan.FromHours(1) || !_s.Anime.All().Any(x => x.State != Core.Anime.AnimeState.Finished && DateTime.UtcNow - (x.CheckedUtc ?? default) > TimeSpan.FromHours(12))) return;
            _animeAsked = DateTime.UtcNow;
            await AnimeActions.RefreshAsync(_s, _stop.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { _s.Log.Error("Anime", e); } // nothing may escape a timer
    }, null, TimeSpan.FromSeconds(70), TimeSpan.FromMinutes(5));

    private Timer? _offTimer;
    /// <summary>Does what was set under "Turn off later". It sleeps while nothing is set.</summary>
    private void WatchOff()
    {
        var o = _s.Off;
        _offTimer = new Timer(_ =>
        {
            try
            {
                var step = o.Tick(DateTime.UtcNow, o.When != OffWhen.Time && _s.StillBusy(o.When));
                var sleep = o.How == OffHow.Sleep;
                if (step == OffStep.Warn) Notify(sleep ? "Your PC goes to sleep soon" : "Your PC turns off soon", "In one to two minutes. To stop it, open SleekHub and press Do not turn off, or use the SleekHub icon by the clock.");
                if (step != OffStep.Go) return;
                _s.Log.Info(sleep ? "Putting the PC to sleep, as set by the user" : "Turning the PC off, as set by the user");
                if (sleep) SleekHub.Platform.PcOff.Sleep(); else SleekHub.Platform.PcOff.ShutDown();
            }
            catch (Exception e) { _s.Log.Error("Turn off later", e); Notify("Your PC could not be turned off", e.Message); } // nothing may escape a timer
        }, null, Timeout.Infinite, Timeout.Infinite);
        var on = false;
        o.Changed += () => { if (o.On == on) return; on = o.On; _offTimer?.Change(on ? 1000 : Timeout.Infinite, on ? 5000 : Timeout.Infinite); };
    }

    private Timer? _serverTimer, _nightTimer;
    /// <summary>Copies the worlds of running servers every few hours, where the user asked for it.</summary>
    private void WatchServers() => _serverTimer = new Timer(async _ =>
    {
        if (Interlocked.Exchange(ref _copyingServers, 1) != 0) return;
        try
        {
            if (_s.ServerRuns.Active is not { Count: > 0 } runs) return;
            var all = _s.Servers.All();
            foreach (var run in runs.Where(r => r.State == ServerState.Running))
                // The schedule may have been changed since the server was started.
                if (all.FirstOrDefault(x => x.Id == run.Info.Id) is { } info && _s.Servers.BackupDue(info, DateTime.UtcNow, run.StartedUtc))
                    try
                    {
                        await run.BackUpAsync(null, _stop.Token, true);
                        _s.Servers.Thin(info);
                        _s.ServerRuns.Saved(info.Id);
                    }
                    catch (Exception e) when (SafeIo.IsExpected(e) || e is InvalidDataException)
                    {
                        _s.Log.Error("Automatic server backup", e);
                        if (_serversTold.Add(info.Id)) Notify($"{info.Name} was not backed up", e.Message); // said once and not every few minutes
                    }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { _s.Log.Error("Server backups", e); } // nothing may escape a timer
        finally { _copyingServers = 0; }
    }, null, TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5));
    private int _copyingServers;
    private readonly HashSet<string> _serversTold = [];

    private readonly QuietHours _quiet = new();
    private void WatchNight() => _nightTimer = new Timer(_ =>
    {
        try
        {
            var c = _s.Settings.Current;
            if (!_quiet.Due(DateTime.Now, c.QuietHours, c.QuietFrom, c.QuietTo, _s.Library.Running.Count > 0)) return;
            var title = $"It is {DateTime.Now:t}";
            Notify(title, "You wanted to be reminded at this hour. Nothing is closed.");
            // Windows holds messages back during a game in full screen. This one shows above it.
            Dispatcher.InvokeAsync(() => { if (_window is not { IsActive: true }) _overlay?.Say($"{title}. You wanted to be reminded", false); });
        }
        catch (Exception e) { _s.Log.Error("Quiet hours", e); } // nothing may escape a timer
    }, null, TimeSpan.FromSeconds(50), TimeSpan.FromMinutes(1));

    private Timer? _limitTimer;
    private bool _limitsMayMove = true;
    /// <summary>Says once a week that a play limit is reached. It only looks while a game runs, and once more afterwards.</summary>
    private void WatchLimits() => _limitTimer = new Timer(_ =>
    {
        try
        {
            var playing = _s.Library.Running.Count > 0;
            if (!playing && !_limitsMayMove) return;
            _limitsMayMove = playing;
            var titles = _s.Library.Games.ToDictionary(g => g.Id, g => g.Title);
            foreach (var l in _s.PlayLimits.TakeNews(_s.Games, DateTime.UtcNow, TimeZoneInfo.Local))
                Notify(l.GameId == PlayLimits.Everything ? "That was your play time for this week" : $"{titles.GetValueOrDefault(l.GameId, "This game")}: that was your time for this week",
                    $"You wanted to play {PlayLimits.Say(l.Limit)} and are at {PlayLimits.Say(l.Played)}. Nothing is closed; this is only a reminder.");
        }
        catch (Exception e) { _s.Log.Error("Play limits", e); } // nothing may escape a timer
    }, null, TimeSpan.FromSeconds(80), TimeSpan.FromMinutes(1));
    private Timer? _seriesTimer;
    private DateTime _seriesAsked;
    /// <summary>The same for series, with dates from TVmaze.</summary>
    private void WatchSeries() => _seriesTimer = new Timer(async _ =>
    {
        try
        {
            if (!_s.Settings.Current.NotifySeries) return;
            if (_s.Series.TakeNews(DateTime.UtcNow) is { Count: > 0 } l)
                Notify(l.Count == 1 ? $"{l[0].Show.Info.Title}: {l[0].Episode.Spoken} is out" : $"{l.Count} series have a new episode", l.Count == 1 ? "Your country can get it a little later." : string.Join(", ", l.Select(x => x.Show.Info.Title)));
            var half = TimeSpan.FromHours(12);
            if (DateTime.UtcNow - _seriesAsked < TimeSpan.FromHours(1) || !_s.Series.All().Any(x => SeriesActions.Old(x, half))) return;
            _seriesAsked = DateTime.UtcNow;
            await SeriesActions.RefreshAsync(_s, half, _stop.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { _s.Log.Error("Series", e); } // nothing may escape a timer
    }, null, TimeSpan.FromSeconds(100), TimeSpan.FromMinutes(5));

    private Timer? _toolTimer;
    private DateTime _pricesAsked;
    /// <summary>Update night and wishlist prices. Both are off unless the user turned them on.</summary>
    private void WatchTools() => _toolTimer = new Timer(async _ =>
    {
        try
        {
            var c = _s.Settings.Current;
            // Nobody wants a launcher to open in the middle of a match. It is looked at again a minute later.
            if (c.UpdateNight && _s.Library.Running.Count == 0 && SteamUpdates.Due(DateTime.Now, TimeSpan.FromMinutes(c.UpdateNightMinutes), c.UpdateNightDays, c.UpdateNightLast))
            {
                _s.Settings.Update(x => x.UpdateNightLast = DateTime.Now);
                if (UpdateNightViewModel.Run(_s) is { Count: > 0 } n) Notify("Update night", $"Opening {string.Join(", ", n)} so your games can update.");
            }
            if (c.NotifyMonth && _s.Library.Running.Count == 0 && $"{DateTime.Now:yyyy-MM}" is var month && c.MonthTold != month)
            {
                // Switched on in the middle of a month, it waits for the next one.
                var first = c.MonthTold is null && DateTime.Now.Day > 7;
                _s.Settings.Update(x => x.MonthTold = month);
                var last = DateOnly.FromDateTime(DateTime.Now).AddMonths(-1);
                var r = MonthReview.For(_s.Games.SessionsSince(DateTime.UtcNow.AddDays(-100)), _s.Backlog.All().Values, last, TimeZoneInfo.Local);
                if (!first && r.Total > TimeSpan.FromHours(1)) Notify($"Your {last:MMMM} in games", $"You played for {Format.Playtime(r.Total)} on {Format.Count(r.DaysPlayed, "day")}. Tools, Your month shows the rest.");
            }
            if (!c.NotifyWishlist || DateTime.UtcNow - _pricesAsked < TimeSpan.FromHours(12)) return;
            _pricesAsked = DateTime.UtcNow;
            await WishlistViewModel.UpdatePricesAsync(_s, _stop.Token);
            if (_s.Wishlist.TakeNews() is { Count: > 0 } l) Notify(l.Count == 1 ? $"{l[0].Title} is {l[0].Price?.Text ?? "cheaper"}" : $"{l.Count} games on your wishlist are cheap now", l.Count == 1 ? l[0].Price is { Discount: > 0 } p ? $"{p.Discount}% off on Steam." : "That is the price you were waiting for." : string.Join(", ", l.Take(4).Select(g => g.Title)));
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { _s.Log.Error("Update night and wishlist", e); } // nothing may escape a timer
    }, null, TimeSpan.FromSeconds(45), TimeSpan.FromMinutes(1));

    private Timer? _changeTimer;
    /// <summary>Once a day, and not during a game. Off unless the user turned it on.</summary>
    private void WatchChanges() => _changeTimer = new Timer(_ =>
    {
        try
        {
            if (!_s.Settings.Current.WatchChanges || _s.Library.Running.Count > 0 || DateTime.UtcNow - _s.PcChanges.LastCheck < TimeSpan.FromHours(24)) return;
            _s.PcChanges.Compare(_s.Inventory.Read(), DateTime.UtcNow);
        }
        catch (Exception e) { _s.Log.Error("What changed", e); } // nothing may escape a timer
    }, null, TimeSpan.FromMinutes(3), TimeSpan.FromHours(1));

    private Timer? _packTimer;
    /// <summary>Shared mod lists: writes the user's own, and asks every six hours whether a friend's has changed. It does nothing without such a list.</summary>
    private void WatchSharedPacks()
    {
        _packTimer = new Timer(async _ =>
        {
            try
            {
                foreach (var l in await _s.PackSync.RunAsync(null, _stop.Token)) Notify($"{l.Name}: your friend changed the mods", "Tools, Shared modpack shows what is different. Nothing changes until you say so.");
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { _s.Log.Error("Shared modpacks", e); } // nothing may escape a timer
        }, null, TimeSpan.FromSeconds(110), TimeSpan.FromMinutes(10));
        _ = Task.Run(async () => { await Task.Delay(TimeSpan.FromSeconds(8)); try { _s.Sessions.Resume(); } catch (Exception e) { _s.Log.Error("Game session", e); } });
    }

    private Timer? _modTimer;
    /// <summary>Once a week, and only if the user wants it, the mods are compared with what their sites say.</summary>
    private void WatchMods() => _modTimer = new Timer(async _ =>
    {
        try { if (await _s.ModSafety.WeeklyAsync(_stop.Token) is { } bad) Notify(bad, "Tools, Mod safety says more. Nothing was changed."); }
        catch (OperationCanceledException) { }
        catch (Exception e) { _s.Log.Error("Mod safety", e); } // nothing may escape a timer
    }, null, TimeSpan.FromMinutes(6), TimeSpan.FromHours(3));

    private async Task KeepSettingsAsync(Game g)
    {
        try
        {
            await Task.Delay(4000, _stop.Token); // the game writes its settings while closing
            if (await Task.Run(() => _s.PackSettings.Carry(g)) is > 0 and var n) Notify($"Settings from {g.Title} are in {(n == 1 ? "one more modpack" : $"{n} more modpacks")}", "Tools, Same settings everywhere is where you can change that.");
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (SafeIo.IsExpected(e) || e is InvalidDataException) { _s.Log.Error("Same settings", e); }
    }

    private DispatcherTimer? _themeTimer;
    /// <summary>Sleeps until the next change between day and night. It looks every hour at least, since the clock can be changed and the PC can sleep.</summary>
    private AppTheme ByClock(AppSettings s)
    {
        _themeTimer?.Stop();
        if (s.Theme != AppTheme.Time) return s.Theme;
        if (_themeTimer is null) { _themeTimer = new DispatcherTimer(DispatcherPriority.Background); _themeTimer.Tick += (_, _) => ApplySettings(); }
        var next = ThemeClock.Next(DateTime.Now.TimeOfDay, s.LightFrom, s.DarkFrom) + TimeSpan.FromSeconds(1);
        _themeTimer.Interval = next < TimeSpan.FromHours(1) ? next : TimeSpan.FromHours(1);
        _themeTimer.Start();
        return ThemeClock.IsDark((int)DateTime.Now.TimeOfDay.TotalMinutes, s.LightFrom, s.DarkFrom) ? AppTheme.Dark : AppTheme.Light;
    }

    private void Notify(string title, string text) => Dispatcher.InvokeAsync(() =>
    {
        if (_window is { IsActive: true }) _s.Toasts.Show(title, text); else _tray?.Notify(Words.Say(title), Words.Say(text));
    });

    private Timer? _updateTimer;
    private Version? _told;
    /// <summary>Asks once a day whether there is a new version, and says so once per version.</summary>
    private void WatchUpdates() => _updateTimer = new Timer(async _ =>
    {
        try
        {
            if (!_s.Settings.Current.LookForUpdates || await _s.Updates.CheckAsync(AppServices.VersionNumber, _stop.Token) is not { } u) return;
            _s.FoundUpdate = u;
            if (!_s.Settings.Current.NotifyUpdates || u.Version == _told) return;
            _told = u.Version;
            Notify($"SleekHub {u.Version} is available", "Update it under Settings, Updates and data.");
        }
        catch (Exception e) { if (!_stop.IsCancellationRequested) _s.Log.Error("Update check", e); } // nothing may escape a timer
    }, null, TimeSpan.FromSeconds(15), TimeSpan.FromDays(1));

    /// <summary>The new program is already in this one's place. If it does not start, the old one goes back.</summary>
    private void Restart(string? data)
    {
        var exe = SelfUpdate.Real(Environment.ProcessPath!);
        var start = new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! };
        foreach (var a in new[] { "--updated", Environment.ProcessId.ToString() }) start.ArgumentList.Add(a);
        if (data is not null) { start.ArgumentList.Add("--data"); start.ArgumentList.Add(data); }
        try { System.Diagnostics.Process.Start(start)?.Dispose(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            SelfUpdate.SwapBack(exe);
            throw new IOException("Windows did not start the new version, so the old one was put back.", e);
        }
        Quit();
    }

    private void ShowWindow()
    {
        if (_window is null)
        {
            _window = new MainWindow { DataContext = _shell };
            _window.Scale(SystemParameters.HighContrast ? 1 : _s.Settings.Current.Look.Scale / 100.0);
            _window.Back.Source = _s.Looks.Picture;
            _s.Looks.PictureChanged += () => _window.Back.Source = _s.Looks.Picture;
            _window.Closing += (_, e) =>
            {
                if (_s.Settings.Current.CloseToTray) { e.Cancel = true; _window.Hide(); SetOutOfSight(true); }
                else if (_shell.Dialogs.Current is { CanDismiss: false }) { e.Cancel = true; _s.Toasts.Show("Still working", "SleekHub closes once these changes finish."); }
            };
            _window.Closed += (_, _) => Quit();
            _pad = new ControllerInput(_window, _shell);
            _window.StateChanged += (_, _) => SetOutOfSight(_window.WindowState == WindowState.Minimized);
        }
        SetOutOfSight(false); // first, so the page is back before the window shows
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    // ---------- staying out of the way ----------

    private DispatcherTimer? _restTimer;
    private bool _outOfSight;

    /// <summary>
    /// Hidden or minimised. After a short while SleekHub lets go of everything it only needs for drawing. The delay keeps quick switching between windows instant.
    /// </summary>
    private void SetOutOfSight(bool on)
    {
        _s.Monitor.SetHidden(on);
        if (on == _outOfSight) return;
        _outOfSight = on;
        if (_restTimer is null) { _restTimer = new DispatcherTimer(DispatcherPriority.Background); _restTimer.Tick += (_, _) => Rest(); }
        _restTimer.Stop();
        if (on) { _restTimer.Interval = TimeSpan.FromSeconds(_s.Settings.Current.SaveResources ? 5 : 20); _restTimer.Start(); return; }
        Efficiency.Set(false);
        _s.Library.Quiet = false;
        _shell.SetResting(false);
        Paint();
    }

    private void Rest()
    {
        if (_shell.Dialogs.Current is not null) return; // a question or running change is open; the timer asks again
        _restTimer!.Stop();
        _shell.SetResting(true);
        _s.Library.Quiet = true;
        ImageLoader.Forget();
        Paint(); // lets go of the background picture
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        // Once the released controls are really gone, their memory can be handed back.
        Dispatcher.InvokeAsync(async () =>
        {
            await Task.Delay(1500);
            if (!_outOfSight) return;
            await Task.Run(Efficiency.Trim);
            if (_outOfSight) Efficiency.Set(true);
        }, DispatcherPriority.ApplicationIdle);
    }

    private void TrayMenu()
    {
        var m = new ContextMenu();
        void Add(string text, string icon, Action a) { var i = new MenuItem { Header = text }; Ui.SetIcon(i, icon); i.Click += (_, _) => a(); m.Items.Add(i); }
        Add("Open SleekHub", "app-window", ShowWindow);
        foreach (var g in _s.Library.Games.Where(g => g is { Hidden: false, Installed: true, LastPlayedUtc: not null }).OrderByDescending(g => g.LastPlayedUtc).Take(4))
            Add($"Play {g.Title}", "play", () => PlayFromOutside(g.Id));
        if (_s.Sessions.On) Add("End the game session", "circle-check", () => Task.Run(() => _s.Sessions.End(true)));
        else foreach (var p in _s.Setups.All().Take(3)) Add($"Start {p.Name}", "circle-play", () => _ = SetupsViewModel.StartAsync(_shell, p));
        if (_s.Off.On) Add("Do not turn off the PC", "circle-x", _s.Off.Stop);
        Add("Quit", "power", Quit);
        m.IsOpen = true;
        if (PresentationSource.FromVisual(m) is System.Windows.Interop.HwndSource src) TrayIcon.BringForward(src.Handle); // so clicking elsewhere closes it
    }

    private static long? PlayArg(string[] args) => Array.IndexOf(args, "--play") is >= 0 and var i && i + 1 < args.Length && long.TryParse(args[i + 1], out var id) ? id : null;

    /// <summary>Starts a game from the tray or the taskbar. The window only opens if the game's profile has a question to ask first.</summary>
    private void PlayFromOutside(long id)
    {
        if (_s.Library.Games.FirstOrDefault(g => g.Id == id && !g.Hidden) is not { } game) { _s.Log.Info($"Asked to play game {id}, which is not in the library"); ShowWindow(); return; }
        if (!game.Installed || _s.Games.Profile(id).CheckBackgroundApps) ShowWindow();
        _ = _shell.Actions.PlayAsync(game);
    }

    private string _jump = "";
    /// <summary>Recent games on SleekHub's taskbar button.</summary>
    private void UpdateJumpList()
    {
        if (Environment.ProcessPath is not { } exe) return;
        var recent = _s.Library.Games.Where(g => g is { Hidden: false, Installed: true, LastPlayedUtc: not null }).OrderByDescending(g => g.LastPlayedUtc).Take(6).ToList();
        var key = string.Join("|", recent.Select(g => g.Id + g.Title));
        if (key == _jump) return;
        _jump = key;
        var list = new System.Windows.Shell.JumpList();
        foreach (var g in recent)
            list.JumpItems.Add(new System.Windows.Shell.JumpTask { Title = g.Title, Description = Words.Say($"Play {g.Title}"), ApplicationPath = exe, Arguments = $"--play {g.Id}", CustomCategory = Words.Say("Recent games"), IconResourcePath = g.ExePath is { } x && File.Exists(x) ? x : exe });
        try { System.Windows.Shell.JumpList.SetJumpList(this, list); list.Apply(); }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException or UnauthorizedAccessException) { _s.Log.Error("Taskbar list", e); }
    }

    private async Task BackUpWorldsAsync(Game g, TimeSpan played)
    {
        try
        {
            await Task.Delay(5000, _stop.Token); // Minecraft may still be writing as it closes
            if (_s.Library.Running.Any(r => r.Game.Id == g.Id)) return;
            await Task.Run(() =>
            {
                if (_s.Minecraft.Resolve(g) is not { } t) return;
                foreach (var w in WorldBackups.ChangedSince(t.GameDir, DateTime.UtcNow - played - TimeSpan.FromMinutes(1))) _s.Worlds.Create(t.GameDir, w, true, null, _stop.Token);
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (SafeIo.IsExpected(e) || e is InvalidDataException) { _s.Log.Error("Automatic world backup", e); Notify("A world was not backed up", e.Message); }
    }

    private async Task BackUpSavesAsync(Game g, TimeSpan played)
    {
        try
        {
            await Task.Delay(5000, _stop.Token); // games often write a last save while closing
            if (_s.Library.Running.Any(r => r.Game.Id == g.Id)) return;
            await Task.Run(async () =>
            {
                var since = DateTime.UtcNow - played - TimeSpan.FromMinutes(1);
                if (_s.Saves.Folder(g.Id) is null) await _s.SaveAtlas.EnsureAsync(_stop.Token);
                if (_s.Saves.Folder(g.Id) is null)
                {
                    if (_s.Saves.FindChanged(g, _s.Steam.FindSteam(), since, _stop.Token) is not { } dir || _s.Saves.Problem(dir) is not null) return;
                    _s.Saves.SetFolder(g.Id, new SaveFolder(dir, true));
                    _s.Log.Info($"Found the saves of {g.Title} in {dir}");
                    Notify($"The saves of {g.Title} are backed up from now on", $"Found in {dir}. You can change that on its Saves tab.");
                }
                if (_s.Saves.Create(g.Id, true, since, null, _stop.Token) is { } b) _s.CopySaves(g, b);
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (SafeIo.IsExpected(e) || e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException) { _s.Log.Error("Automatic save backup", e); Notify($"The saves of {g.Title} were not backed up", e.Message); }
    }

    /// <summary>A crash right after an update of the mods has a likely reason, and a quick way out.</summary>
    /// <returns>Whether the user was told.</returns>
    private bool LookAtUpdate(Game g, TimeSpan played, DateTime since)
    {
        if (_s.Minecraft.Resolve(g) is not { } t || _s.Mods.Suspect(t.GameDir) is not { } b) return false;
        if (ModHunt.CrashSince(t.GameDir, since) is null && PackTrial.Look(t.GameDir, since) != TrialState.Crashed)
        {
            if (played >= TimeSpan.FromMinutes(10) && b.AtUtc < since) _s.Mods.RanWell(t.GameDir);
            return false;
        }
        if (!_s.Settings.Current.NotifyCrashes) return false;
        var named = UpdateBlame.Named(b, since);
        Notify($"{g.Title} crashed after a mod update", named is [{ Title: { } one }] ? $"The crash names {one}. Put its old version back under Tools, Undo mod updates." : "You can put the old versions back under Tools, Undo mod updates.");
        return true;
    }

    private async Task LookAtCrashAsync(Game g, TimeSpan played)
    {
        try
        {
            await Task.Delay(8000, _stop.Token); // Windows writes its note a little after the crash
            var since = DateTime.UtcNow - played - TimeSpan.FromMinutes(2);
            if (g.Platform is GamePlatform.Prism or GamePlatform.Minecraft && await Task.Run(() => LookAtUpdate(g, played, since))) return;
            if (!_s.Settings.Current.NotifyCrashes) return;
            var note = await Task.Run(() =>
            {
                if (g.Platform is GamePlatform.Prism or GamePlatform.Minecraft) return _s.Minecraft.Resolve(g) is { } t && ModHunt.CrashSince(t.GameDir, since) is not null ? "Minecraft wrote a crash report" : null;
                var last = CrashNotes.Make(WindowsCrashes.Since(DateTime.UtcNow - since), [g]).FirstOrDefault();
                return last is null || DateTime.UtcNow - last.Event.AtUtc > TimeSpan.FromMinutes(3) ? null : last.Reason.Title;
            });
            if (note is not null) Notify($"{g.Title} crashed", $"{note}. Tools, Why did it crash? has more.");
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (SafeIo.IsExpected(e)) { _s.Log.Error("Looking for a crash", e); }
    }
    /// <summary>A game that its launcher was asked to move has turned up somewhere else.</summary>
    private void WatchMoves()
    {
        if (_s.Settings.Current.Moving.Count == 0) return;
        foreach (var g in _s.Library.Games.Where(g => g.Platform != GamePlatform.Manual && g is { Installed: true, InstallDir.Length: > 2 }))
        {
            if (!_s.Settings.Current.Moving.TryGetValue(g.Id, out var old) || g.InstallDir!.TrimEnd('\\').Equals(old.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) || !Directory.Exists(g.InstallDir)) continue;
            _s.Settings.Update(s => s.Moving.Remove(g.Id));
            var there = g.ExePath is null || File.Exists(g.ExePath);
            Dispatcher.InvokeAsync(() => _s.Toasts.Show($"{g.Title} is on {Path.GetPathRoot(g.InstallDir)?.TrimEnd('\\')} now", there ? "Start it once to be sure that it works there." : "Its program is not there yet. Let the launcher finish first.", ToastKind.Success, there ? "Start it" : null, there ? () => _ = _shell.Actions.PlayAsync(g) : null));
        }
    }
    /// <summary>Copies from trying mod updates that could not be removed last time.</summary>
    private void ClearTestCopies()
    {
        try { foreach (var dir in _s.Prism.FindInstalls().SelectMany(PackTrial.Leftovers).Where(d => !TryUpdatesDialog.InUse(d)).ToList()) try { PackTrial.Remove(dir); _s.Log.Info($"Removed the test copy {dir}"); } catch (Exception e) when (SafeIo.IsExpected(e)) { } }
        catch (Exception e) when (SafeIo.IsExpected(e)) { _s.Log.Error("Test copies", e); }
    }

    private readonly HashSet<int> _soundKeys = [];
    private void SetSoundKeys()
    {
        if (_keys is null) return;
        void Key(int id, string? keys, Action run) { if (!_keys.Set(id, keys, run)) _s.Toasts.Show($"{keys} is taken", "Another app already uses that shortcut. Pick a different one on the Soundboard page.", ToastKind.Error); }
        Key(2, _s.Settings.Current.SoundStopKeys, () => _s.Soundboard.Stop());
        var now = new HashSet<int>();
        var all = _s.Sounds.All();
        // First away with the old ones, so two sounds can swap their keys.
        foreach (var x in all) { var id = 100 + (int)(x.Id % 40_000); now.Add(id); }
        foreach (var id in _soundKeys.Except(now)) _keys.Set(id, null, () => { });
        foreach (var x in all.OrderBy(x => x.Keys is null ? 0 : 1)) Key(100 + (int)(x.Id % 40_000), x.Keys, () => { if (_s.Sounds.All().FirstOrDefault(s => s.Id == x.Id) is { } s) _ = _s.Soundboard.ToggleAsync(s); });
        _soundKeys.Clear();
        _soundKeys.UnionWith(now);
    }

    private AppTheme? _applied;
    private void ApplySettings()
    {
        var s = _s.Settings.Current;
        void Key(int id, string? keys, Action run) { if (_keys?.Set(id, keys, run) == false) _s.Toasts.Show($"{keys} is taken", "Another app already uses that shortcut. Pick a different one.", ToastKind.Error); }
        Key(3, s.Clips ? s.ClipKeys : null, () => _s.Clips.Save());
        Key(4, s.Overlay ? s.OverlayKeys : null, () => _overlay?.Toggle());
        Key(1, s.SearchHotkey, () => { ShowWindow(); _ = SearchDialog.ShowAsync(_shell); });
        if (Words.Use(s.Language) && _window is not null) Words.Refresh(_window);
        ImageLoader.KeepBytes = (s.SaveResources ? 4L : 16) << 20;
        Ui.ReduceMotion = s.ReduceMotion || s.SaveResources || !SystemParameters.ClientAreaAnimation;
        var want = s.Theme == AppTheme.System ? SystemIsLight() ? AppTheme.Light : AppTheme.Dark : ByClock(s);
        if (SystemParameters.HighContrast) want = AppTheme.Dark;
        if (want != _applied)
        {
            _applied = want;
            Resources.MergedDictionaries[0] = new ResourceDictionary { Source = new Uri($"Themes/{want}.xaml", UriKind.Relative) };
            _window?.ThemeChanged(want == AppTheme.Dark);
        }
        Paint();
        _window?.Scale(SystemParameters.HighContrast ? 1 : s.Look.Scale / 100.0);
        SetSoundKeys();
    }
    private void Paint() => _s.Looks.Apply(IsDark, SystemParameters.HighContrast, !_shell?.Resting ?? true);
    public bool IsDark => _applied != AppTheme.Light;
    private static bool SystemIsLight() { using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"); return k?.GetValue("AppsUseLightTheme") is 1; }

    private void HookErrors()
    {
        DispatcherUnhandledException += (_, e) =>
        {
            _s.Log.Error("Unexpected error", e.Exception);
            _s.Toasts.Show("Something went wrong", e.Exception.Message + " Details are in the log.", ToastKind.Error);
            e.Handled = e.Exception is not (OutOfMemoryException or StackOverflowException);
        };
        TaskScheduler.UnobservedTaskException += (_, e) => { _s.Log.Error("Background error", e.Exception); e.SetObserved(); };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => _s.Log.Error("Fatal error", e.ExceptionObject as Exception);
    }

    // Opening SleekHub again brings the running one forward.
    private async Task ListenAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await using var p = new NamedPipeServerStream(InstanceName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await p.WaitForConnectionAsync(_stop.Token);
                // One short line: "play 12", or nothing to just come forward.
                using var r = new StreamReader(p);
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                limit.CancelAfter(3000);
                string? line = null;
                try { line = await r.ReadLineAsync(limit.Token); } catch (OperationCanceledException) when (!_stop.IsCancellationRequested) { }
                if (line?.Split(' ') is ["play", var n] && long.TryParse(n, out var game)) PlayFromOutside(game); else ShowWindow();
            }
            catch (OperationCanceledException) { return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _s.Log.Error("Single instance pipe", e); await Task.Delay(5000); } // one bad connection must not stop it for good
        }
    }
    private static void SignalFirst(long? play)
    {
        try { using var p = new NamedPipeClientStream(".", InstanceName, PipeDirection.Out, PipeOptions.CurrentUserOnly); p.Connect(1500); using var w = new StreamWriter(p); if (play is { } id) w.WriteLine($"play {id}"); }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException) { }
    }

    private bool _quitting;
    private async void Quit()
    {
        if (_quitting) return;
        _quitting = true;
        try
        {
            if (_s.ServerRuns.Active.Any())
            {
                // A world is saved before its server goes away.
                _s.Toasts.Show("Stopping your server", "SleekHub closes once the world is saved.");
                await _s.ServerRuns.StopAllAsync(TimeSpan.FromSeconds(45));
            }
            await _stop.CancelAsync();
            _keys?.Dispose();
            _overlay?.Dispose();
            _spaceTimer?.Dispose();
            _toolTimer?.Dispose();
            _animeTimer?.Dispose();
            _changeTimer?.Dispose();
            _packTimer?.Dispose();
            _seriesTimer?.Dispose();
            _offTimer?.Dispose();
            _limitTimer?.Dispose(); _serverTimer?.Dispose(); _nightTimer?.Dispose();
            _freeTimer?.Dispose();
            _updateTimer?.Dispose();
            _tray?.Dispose();
            _s.Log.Info("SleekHub closing");
            await _s.DisposeAsync();
        }
        catch (Exception e) when (e is not OutOfMemoryException) { _s.Log.Error("Closing", e); }
        finally { Shutdown(0); } // Quit does nothing a second time, so it has to end here
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e) { if (_s?.ServerRuns.Active.Any() == true) Task.Run(() => _s.ServerRuns.StopAllAsync(TimeSpan.FromSeconds(4))).Wait(5000); _s?.Library.Dispose(); base.OnSessionEnding(e); }
}
