using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using SleekHub.App.Services;
using SleekHub.Core;
using SleekHub.Core.Data;
using SleekHub.Core.Games;
using SleekHub.Platform;

namespace SleekHub.App.ViewModels;

// ---------- game sessions ----------

public sealed partial class SetupItem(PlaySetup p, Game? game, SetupsViewModel owner)
{
    public PlaySetup Setup => p;
    public string Name => p.Name;
    public string? Cover => game?.EffectiveCover;
    public string? Icon => game?.IconPath;
    public string Details => string.Join("  ·  ", new[] { game?.Title, p.Apps.Count > 0 ? string.Join(", ", p.Apps.Select(a => a.Name)) : null, p.Master is { } m ? $"Volume {m}%" : null }.OfType<string>());
    [RelayCommand] private Task Start() => SetupsViewModel.StartAsync(owner.Shell, p);
    [RelayCommand] private void Edit() => owner.Shell.Open(new SetupEditViewModel(owner.Shell, p));
    [RelayCommand] private Task Delete() => owner.DeleteAsync(p);
}

public sealed partial class SetupsViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Game sessions";
    public override string Section { get; } = shell.Page?.Section ?? "Tools";
    [ObservableProperty] public partial IReadOnlyList<SetupItem> Items { get; private set; } = [];
    [ObservableProperty] public partial bool Nothing { get; private set; }
    [ObservableProperty] public partial string? Now { get; private set; }

    public override void Enter() { S.Sessions.Changed += Queue; S.Setups.Changed += Queue; Refresh(); }
    public override void Leave() { S.Sessions.Changed -= Queue; S.Setups.Changed -= Queue; }
    private void Queue() => OnUi(Refresh);
    private void Refresh()
    {
        Items = [.. S.Setups.All().Select(p => new SetupItem(p, S.Library.Games.FirstOrDefault(g => g.Id == p.Game), this))];
        Nothing = Items.Count == 0;
        Now = S.Sessions.On ? $"{S.Sessions.Current!.Name} is on" : null;
    }

    public static async Task StartAsync(ShellViewModel shell, PlaySetup p)
    {
        var bad = await Task.Run(() => shell.S.Sessions.Begin(p));
        if (bad.Count > 0) shell.S.Toasts.Show("Not everything opened", string.Join(" ", bad), ToastKind.Error);
        else if (p.Game is null) shell.S.Toasts.Show($"{p.Name} is on", "End it here when you are done.", ToastKind.Success);
        if (p.Game is { } id && shell.S.Library.Games.FirstOrDefault(g => g.Id == id) is { } g) await shell.Actions.PlayAsync(g);
    }
    [RelayCommand] private Task End() => Task.Run(() => S.Sessions.End(true));
    [RelayCommand] private void New() => Shell.Open(new SetupEditViewModel(Shell, new(0, "", null, null, [])));
    public async Task DeleteAsync(PlaySetup p)
    {
        if (await S.Dialogs.ConfirmAsync($"Delete {p.Name}?", "The game and the programs stay as they are. Only this session goes.", "Delete")) S.Setups.Remove(p.Id);
    }
}

public sealed partial class SetupAppItem(SetupApp a, SetupEditViewModel owner) : ObservableObject
{
    public string Name => a.Name;
    public bool IsApp => a.Launch.Kind == LaunchKind.Executable;
    public string? Icon => IsApp ? a.Launch.Target : null;
    public string Details => a.Launch.Target;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasVolume))] public partial bool SetsVolume { get; set; } = a.Volume is not null;
    public bool HasVolume => SetsVolume;
    [ObservableProperty] public partial double Volume { get; set; } = a.Volume ?? 50;
    [ObservableProperty] public partial bool CloseAfter { get; set; } = a.CloseAfter;
    public SetupApp Result => a with { Volume = IsApp && SetsVolume ? (int)Math.Round(Volume) : null, CloseAfter = IsApp && CloseAfter };
    [RelayCommand] private void Remove() => owner.Remove(this);
}

public sealed partial class SetupEditViewModel : PageViewModel
{
    public override string Title => _id == 0 ? "New game session" : "Change the session";
    public override string Section { get; }
    private readonly long _id;
    public IReadOnlyList<Game> Games { get; }
    public IReadOnlyList<Pin> Pins { get; }
    public bool HasPins => Pins.Count > 0;
    [ObservableProperty] public partial string Name { get; set; }
    [ObservableProperty] public partial Game? Game { get; set; }
    [ObservableProperty] public partial bool SetsMaster { get; set; }
    [ObservableProperty] public partial double Master { get; set; }
    [ObservableProperty] public partial IReadOnlyList<SetupAppItem> Apps { get; private set; }
    [ObservableProperty] public partial Pin? Pin { get; set; }
    [ObservableProperty] public partial string Link { get; set; } = "";

    public SetupEditViewModel(ShellViewModel shell, PlaySetup p) : base(shell)
    {
        Section = shell.Page?.Section ?? "Tools";
        (_id, Name) = (p.Id, p.Name);
        Games = [.. S.Library.Games.Where(g => g is { Hidden: false, Installed: true } || g.Id == p.Game).OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase)];
        Game = Games.FirstOrDefault(g => g.Id == p.Game);
        (SetsMaster, Master) = (p.Master is not null, p.Master ?? 60);
        Pins = S.Pins.All();
        Apps = [.. p.Apps.Select(a => new SetupAppItem(a, this))];
    }
    [RelayCommand] private void NoGame() => Game = null;
    private void Add(SetupApp a) => Apps = [.. Apps, new SetupAppItem(a, this)];
    public void Remove(SetupAppItem i) => Apps = [.. Apps.Where(a => a != i)];
    partial void OnPinChanged(Pin? value)
    {
        if (value is null) return;
        Add(new(value.Title, value.Launch));
        System.Windows.Application.Current.Dispatcher.InvokeAsync(() => Pin = null); // the list is for adding, so it goes back to empty
    }
    [RelayCommand]
    private void AddProgram()
    {
        var d = new OpenFileDialog { Title = "Choose a program", Filter = "Programs and shortcuts|*.exe;*.lnk", DereferenceLinks = true, InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms) };
        if (d.ShowDialog() != true) return;
        if (!d.FileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) { S.Toasts.Show("That is not a program", "Choose a file that ends in .exe, or a shortcut to one.", ToastKind.Error); return; }
        string? name = null;
        try { name = System.Diagnostics.FileVersionInfo.GetVersionInfo(d.FileName).FileDescription; } catch (Exception e) when (SafeIo.IsExpected(e)) { }
        Add(new(string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(d.FileName) : name.Trim(), new(LaunchKind.Executable, d.FileName)));
    }
    [RelayCommand]
    private void AddLink()
    {
        var t = Link.Trim();
        if (t.Length == 0) return;
        if (!t.Contains("://", StringComparison.Ordinal)) t = "https://" + t;
        if (!Uri.TryCreate(t, UriKind.Absolute, out var u) || u.Scheme is not ("https" or "http") || !u.Host.Contains('.')) { S.Toasts.Show("That is not a web address", null, ToastKind.Error); return; }
        Add(new(u.Host.StartsWith("www.", StringComparison.Ordinal) ? u.Host[4..] : u.Host, new(LaunchKind.Uri, u.AbsoluteUri)));
        Link = "";
    }
    [RelayCommand]
    private void Save()
    {
        if (Game is null && Apps.Count == 0) { S.Toasts.Show("Choose a game or add a program", "The session has nothing to open yet.", ToastKind.Error); return; }
        S.Setups.Save(new(_id, Name.Trim() is { Length: > 0 } n ? n : Game?.Title ?? "Session", Game?.Id, SetsMaster ? (int)Math.Round(Master) : null, [.. Apps.Select(a => a.Result)]));
        Shell.GoBack();
    }
}

// ---------- how loud each program is ----------

public sealed partial class VolumeItem(string file, string name, VolumesViewModel owner) : ObservableObject
{
    public string App => AppVolumes.Key(file);
    public string Name => name;
    public string? Icon => file.Contains('\\') ? file : null;
    public IReadOnlyList<int> Pids { get; set; } = [];
    private double _percent;
    /// <summary>The user moves the slider.</summary>
    public double Percent { get => _percent; set { if (Math.Abs(value - _percent) < 0.5) return; _percent = value; OnPropertyChanged(); OnPropertyChanged(nameof(Text)); owner.Set(this, (int)Math.Round(value)); } }
    private bool _keep;
    public bool Keep { get => _keep; set { if (value == _keep) return; _keep = value; OnPropertyChanged(); owner.Keep(this, value); } }
    public string Text => $"{Percent:0}%";
    public bool Open => Pids.Count > 0;
    public string Note => Pids.Count == 0 ? "Not open now" : Silent ? "Muted in Windows" : "";
    public bool Silent { get; set; }
    /// <summary>What Windows says, without setting it again.</summary>
    public void Show(double percent, bool keep) { (_percent, _keep) = (percent, keep); OnPropertyChanged(string.Empty); }
}

public sealed partial class VolumesViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "App volume";
    public override string Section { get; } = shell.Page?.Section ?? "Tools";
    [ObservableProperty] public partial IReadOnlyList<VolumeItem> Items { get; private set; } = [];
    [ObservableProperty] public partial bool Nothing { get; private set; }
    [ObservableProperty] public partial bool HasMaster { get; private set; }
    private double _master;
    public double Master { get => _master; set { if (Math.Abs(value - _master) < 0.5) return; _master = value; _moved = Environment.TickCount64; OnPropertyChanged(); OnPropertyChanged(nameof(MasterText)); var p = (int)Math.Round(value); _ = Task.Run(() => Volumes.SetMaster(p)); } }
    public string MasterText => $"{Master:0}%";
    private DispatcherTimer? _timer;
    private long _moved;
    private bool _busy;

    public override void Enter() => Wake();
    public override void Leave() => Rest();
    public override void Rest() { _timer?.Stop(); _timer = null; }
    public override void Wake()
    {
        _ = RefreshAsync();
        if (_timer is not null) return;
        _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += (_, _) => _ = RefreshAsync();
        _timer.Start();
    }

    private async Task RefreshAsync()
    {
        // A slider that is being moved must not jump back.
        if (_busy || Environment.TickCount64 - _moved < 1500) return;
        _busy = true;
        try
        {
            var (apps, master, kept) = await Task.Run(() => (Volumes.Apps(), Volumes.Master(), S.AppVolumes.All()));
            if (Environment.TickCount64 - _moved < 1500) return;
            (HasMaster, _master) = (master is not null, master ?? 0);
            OnPropertyChanged(nameof(Master)); OnPropertyChanged(nameof(MasterText));
            var old = Items.ToDictionary(i => i.App);
            var l = new List<VolumeItem>();
            foreach (var g in apps.GroupBy(a => AppVolumes.Key(a.File)))
            {
                var first = g.First();
                var i = old.GetValueOrDefault(g.Key) is { Icon: not null } o ? o : new VolumeItem(first.File, NameOf(first.File), this);
                (i.Pids, i.Silent) = ([.. g.Select(a => a.Pid)], g.All(a => a.Muted));
                i.Show(first.Percent, kept.Any(k => k.App == g.Key));
                l.Add(i);
            }
            foreach (var k in kept.Where(k => l.All(i => i.App != k.App)))
            {
                var i = old.GetValueOrDefault(k.App) ?? new VolumeItem(k.App, k.Name, this);
                i.Pids = [];
                i.Show(k.Percent, true);
                l.Add(i);
            }
            l = [.. l.OrderByDescending(i => i.Open).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)];
            if (!l.SequenceEqual(Items)) Items = l;
            Nothing = l.Count == 0;
        }
        finally { _busy = false; }
    }
    private string NameOf(string file)
    {
        if (S.Library.Games.FirstOrDefault(g => g.InstallDir is { Length: > 3 } d && SafeIo.IsInside(file, d)) is { } game) return game.Title;
        try { return System.Diagnostics.FileVersionInfo.GetVersionInfo(file).FileDescription is { Length: > 0 } d ? d.Trim() : Path.GetFileNameWithoutExtension(file); }
        catch (Exception e) when (SafeIo.IsExpected(e)) { return Path.GetFileNameWithoutExtension(file); }
    }

    public void Set(VolumeItem i, int percent)
    {
        _moved = Environment.TickCount64;
        var pids = i.Pids;
        _ = Task.Run(() => { foreach (var p in pids) Volumes.Set(p, percent); });
        if (i.Keep) S.AppVolumes.Set(new(i.App, i.Name, percent));
    }
    public void Keep(VolumeItem i, bool on)
    {
        if (on) S.AppVolumes.Set(new(i.App, i.Name, (int)Math.Round(i.Percent))); else S.AppVolumes.Remove(i.App);
        if (!i.Open) _ = RefreshAsync();
    }
    [RelayCommand] private void OpenMixer() => Shell.Actions.Try(() => GameLauncher.OpenUri("ms-settings:apps-volume"), "Windows' volume mixer did not open");
}
