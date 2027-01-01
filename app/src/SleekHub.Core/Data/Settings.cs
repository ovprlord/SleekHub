using System.Text.Json;

namespace SleekHub.Core.Data;

public enum AppTheme { Dark, Light, System, Time }

public sealed class AppSettings
{
    public AppTheme Theme { get; set; } = AppTheme.Dark;
    public Look Look { get; set; } = new();
    /// <summary>With <see cref="AppTheme.Time"/>: when it turns light and when dark, in minutes after midnight.</summary>
    public int LightFrom { get; set; } = 7 * 60;
    public int DarkFrom { get; set; } = 19 * 60;
    /// <summary>A code such as "pt". Empty follows Windows.</summary>
    public string Language { get; set; } = "";
    /// <summary>The Anime page. Null, before anyone chose: only there for someone who already follows a show in it.</summary>
    public bool? ShowAnime { get; set; }
    public bool SidebarCollapsed { get; set; }
    /// <summary>Whether the pages under "This PC" are listed in the sidebar.</summary>
    public bool SidebarPcOpen { get; set; }
    public bool ReduceMotion { get; set; }
    /// <summary>Slower readings, no animation and a smaller picture cache.</summary>
    public bool SaveResources { get; set; }
    public bool StartMinimized { get; set; }
    public bool CloseToTray { get; set; }
    public string StartPage { get; set; } = "Home";

    public int MonitorIntervalMs { get; set; } = 1000;
    public bool PauseMonitoringWhenHidden { get; set; } = true;
    public HashSet<string> DashboardMetrics { get; set; } = [.. AllMetrics];
    /// <summary>Optional LibreHardwareMonitor web server; the only unprivileged way to get a CPU temperature.</summary>
    public bool ReadLibreHardwareMonitor { get; set; } = true;
    public int LibreHardwareMonitorPort { get; set; } = 8085;

    public bool NotifyGameSessions { get; set; } = true;
    public bool NotifyNewGames { get; set; } = true;
    public bool NotifyUpdates { get; set; } = true;

    /// <summary>The picture behind a game's name on the Home page, where the user chose one: the game's number and the file.</summary>
    public Dictionary<long, string> Backdrops { get; set; } = [];
    /// <summary>That picture moves a little with the mouse.</summary>
    public bool BannerMoves { get; set; } = true;
    /// <summary>Opens as the full-screen view, and plays small sounds in it.</summary>
    public bool BigAtStart { get; set; }
    public bool BigSounds { get; set; } = true;
    /// <summary>Shows pictures of the user's games after a few minutes without a press.</summary>
    public bool BigRests { get; set; } = true;

    /// <summary>Off until the user turns it on: says that it is late while a game runs. In minutes after midnight.</summary>
    public bool QuietHours { get; set; }
    public int QuietFrom { get; set; } = 23 * 60;
    public int QuietTo { get; set; } = 6 * 60;

    /// <summary>Minutes of play between reminders. 0 is off.</summary>
    public int BreakReminderMinutes { get; set; }

    /// <summary>A system-wide shortcut such as "Ctrl+Alt+S". Null is off.</summary>
    public string? SearchHotkey { get; set; }

    /// <summary>Degrees that count as too hot while a game runs. 0 is off.</summary>
    public int WarnAboveDegrees { get; set; }
    public bool NotifyLowSpace { get; set; } = true;

    /// <summary>Off until the user turns it on: it asks Epic and Steam twice a day while SleekHub runs.</summary>
    public bool NotifyFreeGames { get; set; }
    /// <summary>Offers already announced, and offers the user has taken or does not want.</summary>
    public HashSet<string> FreeGamesTold { get; set; } = [];
    public HashSet<string> FreeGamesDone { get; set; } = [];
    /// <summary>Off until the user turns it on: it asks Steam for prices twice a day while SleekHub runs.</summary>
    public bool NotifyWishlist { get; set; }

    /// <summary>Off until the user turns it on: tells when an episode of a followed show airs.</summary>
    public bool NotifyAnime { get; set; }
    /// <summary>The same for series.</summary>
    public bool NotifySeries { get; set; }
    /// <summary>Off until the user turns it on: keeps a list of what is installed on this PC, on this PC only, to show what changed.</summary>
    public bool WatchChanges { get; set; }

    /// <summary>Opens the chosen launchers at a set time so they can update their games.</summary>
    public bool UpdateNight { get; set; }
    public int UpdateNightMinutes { get; set; } = 20 * 60;
    public HashSet<DayOfWeek> UpdateNightDays { get; set; } = [DayOfWeek.Friday];
    public HashSet<string> UpdateNightLaunchers { get; set; } = ["Steam"];
    public DateTime? UpdateNightLast { get; set; }

    /// <summary>The user's quickest reaction in the reaction test, in milliseconds. 0 is none yet.</summary>
    public int BestReaction { get; set; }

    public bool UseController { get; set; } = true;
    public bool ControllerTold { get; set; }

    public bool ScanOnStartup { get; set; } = true;
    public bool WatchLibraries { get; set; } = true;
    public bool TrackPlaytime { get; set; } = true;
    public bool DownloadArtwork { get; set; } = true;
    public HashSet<string> DisabledPlatforms { get; set; } = [];
    public string? PrismPath { get; set; }
    /// <summary>The user's CurseForge API key, encrypted for this Windows account.</summary>
    public string? CurseForgeKeyProtected { get; set; }
    public bool AllowBetaMods { get; set; }
    public bool BackUpWorldsAfterPlaying { get; set; }
    /// <summary>Before mods are added, updated or removed, and before a newer Minecraft version opens a world.</summary>
    public bool BackUpWorldsBeforeChanges { get; set; } = true;
    /// <summary>Besides the last five automatic backups of a world, one for each of the last seven days and one for each of the last eight weeks.</summary>
    public bool KeepOlderWorlds { get; set; }
    /// <summary>Off until the user turns it on: finds the save folder of every game that is played and backs it up afterwards.</summary>
    public bool BackUpAllSaves { get; set; }
    /// <summary>A folder that another program keeps online, where save backups are copied as well. Null is off.</summary>
    public string? SaveCopyFolder { get; set; }
    /// <summary>Off until the user turns it on: compares the mods with their sites once a week.</summary>
    public bool CheckMods { get; set; }
    public DateTime? ModsCheckedUtc { get; set; }
    /// <summary>Mods the user was already warned about, by what was wrong and the file.</summary>
    public HashSet<string> ModsTold { get; set; } = [];
    /// <summary>Off until the user turns it on: settings changed while playing one modpack go to the others afterwards.</summary>
    public bool SameSettings { get; set; }
    public int SameSettingsParts { get; set; } = 63;
    /// <summary>The installation new ones take their settings from, and those that keep their own.</summary>
    public string? SameSettingsFrom { get; set; }
    public HashSet<string> SameSettingsNot { get; set; } = [];
    /// <summary>Programs the user does not want to hear about in the list of updates, by their WinGet id.</summary>
    public HashSet<string> AppsLeftAlone { get; set; } = [];
    /// <summary>Off until the user turns it on: a word about last month when a new one begins.</summary>
    public bool NotifyMonth { get; set; }
    public string? MonthTold { get; set; }
    /// <summary>Where the soundboard plays. Empty is the usual speakers.</summary>
    public string SoundDevice { get; set; } = "";
    /// <summary>With another device chosen: whether the usual speakers play along.</summary>
    public bool SoundAlsoHere { get; set; } = true;
    public string? SoundStopKeys { get; set; }
    /// <summary>Says so when a game crashed and Windows wrote down why.</summary>
    public bool NotifyCrashes { get; set; } = true;
    /// <summary>Games the user is moving with their launcher: the game's number and the folder it was in.</summary>
    public Dictionary<long, string> Moving { get; set; } = [];
    /// <summary>Puts the Sleek Host mod into every modpack, once each. A pack it was taken out of stays without it.</summary>
    public bool SleekHostInPacks { get; set; } = true;
    /// <summary>Folders of the packs already seen to, and the mod's version at that time.</summary>
    public Dictionary<string, string> SleekHostPacks { get; set; } = [];

    /// <summary>The name the user gives to friends in small files, such as a month to compare.</summary>
    public string? FriendName { get; set; }
    /// <summary>What a game session changed and still has to put back, so that a crash cannot leave the PC loud or quiet.</summary>
    public Games.SessionTrace? SessionToEnd { get; set; }

    /// <summary>Off until the user turns it on: always holds the last seconds of the game that runs, ready to be saved with a key.</summary>
    public bool Clips { get; set; }
    public int ClipSeconds { get; set; } = 30;
    /// <summary>Lines of the picture. 0 keeps the size of the game.</summary>
    public int ClipHeight { get; set; } = 1080;
    public int ClipFps { get; set; } = 60;
    public int ClipMegabits { get; set; } = 12;
    public bool ClipMicrophone { get; set; } = true;
    public bool ClipPrograms { get; set; } = true;
    /// <summary>The whole screen instead of the game's window.</summary>
    public bool ClipScreen { get; set; }
    /// <summary>Files of programs whose sound is never recorded.</summary>
    public HashSet<string> ClipLeaveOut { get; set; } = [];
    public string? ClipKeys { get; set; } = "Alt+F8";

    /// <summary>Off until the user turns it on: a small strip in a corner while a game is in front.</summary>
    public bool Overlay { get; set; }
    public HashSet<string> OverlayItems { get; set; } = ["Fps", "Cpu", "Gpu", "Clips"];
    /// <summary>TopLeft, TopRight, BottomLeft or BottomRight.</summary>
    public string OverlayCorner { get; set; } = "TopRight";
    /// <summary>How solid it is, in percent.</summary>
    public int OverlayStrength { get; set; } = 75;
    public string? OverlayKeys { get; set; } = "Alt+F7";

    public bool CreateRestorePoints { get; set; } = true;
    public bool LookForUpdates { get; set; } = true;

    /// <summary>Set while a game profile has switched the power plan, so a crash cannot leave the PC on the wrong plan.</summary>
    public Guid? PowerSchemeToRestore { get; set; }

    public static readonly string[] AllMetrics = ["Cpu", "Gpu", "Ram", "CpuTemp", "GpuTemp", "Storage", "Network"];
}

public sealed class SettingsStore
{
    private readonly Database _db;
    private readonly Lock _gate = new();
    public AppSettings Current { get; }
    public event Action? Changed;

    public SettingsStore(Database db)
    {
        _db = db;
        using var c = db.Open();
        AppSettings? s = null;
        if (Database.Scalar(c, "SELECT value FROM settings WHERE key='app'") is string json)
        {
            try { s = JsonSerializer.Deserialize(json, Json.Default.AppSettings); } catch (JsonException) { /* fall back to defaults */ }
        }
        Current = s ?? new AppSettings();
        Current.Look.Tidy();
        Current.MonitorIntervalMs = Math.Clamp(Current.MonitorIntervalMs, 500, 10000);
    }

    /// <summary>Reads everything again after a restored backup. The object stays the same, because the whole app holds on to it.</summary>
    public void Reload()
    {
        lock (_gate)
        {
            using var c = _db.Open();
            if (Database.Scalar(c, "SELECT value FROM settings WHERE key='app'") is not string json) return;
            AppSettings? s;
            try { s = JsonSerializer.Deserialize(json, Json.Default.AppSettings); } catch (JsonException) { return; }
            if (s is null) return;
            s.Look.Tidy();
            s.MonitorIntervalMs = Math.Clamp(s.MonitorIntervalMs, 500, 10000);
            foreach (var p in typeof(AppSettings).GetProperties().Where(p => p is { CanRead: true, CanWrite: true })) p.SetValue(Current, p.GetValue(s));
        }
        Changed?.Invoke();
    }

    public void Update(Action<AppSettings> change)
    {
        lock (_gate)
        {
            change(Current);
            using var c = _db.Open();
            Database.Exec(c, "INSERT OR REPLACE INTO settings(key, value) VALUES('app', $v)", null, ("$v", JsonSerializer.Serialize(Current, Json.Default.AppSettings)));
        }
        Changed?.Invoke();
    }
}
