using System.IO;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SleekHub.App.Services;
using SleekHub.Core;
using SleekHub.Core.Data;
using SleekHub.Core.Recording;
using SleekHub.Platform;
using SleekHub.Platform.Recording;

namespace SleekHub.App.ViewModels;

public sealed record Pick(string Name, int Value);
public sealed partial class HeardApp(string file, string name, bool on, Action<string, bool> save) : ObservableObject
{
    public string File => file;
    public string Name => name;
    [ObservableProperty] public partial bool On { get; set; } = on;
    partial void OnOnChanged(bool value) => save(file, value);
}

public sealed partial class RecorderViewModel : PageViewModel
{
    public override string Title => "Clip recorder";
    public override string Section { get; }
    public IReadOnlyList<Pick> Lengths { get; } = [new("15 seconds", 15), new("30 seconds", 30), new("1 minute", 60), new("2 minutes", 120), new("3 minutes", 180), new("5 minutes", 300), new("10 minutes", 600)];
    public IReadOnlyList<Pick> Heights { get; } = [new("720p", 720), new("1080p", 1080), new("1440p", 1440), new("As in the game", 0)];
    public IReadOnlyList<Pick> Rates { get; } = [new("30 per second", 30), new("60 per second", 60), new("120 per second", 120)];
    public IReadOnlyList<Pick> Qualities { get; } = [new("Small files", 6), new("Good", 12), new("Very good", 25), new("Best", 50)];
    [ObservableProperty] public partial string State { get; private set; } = "";
    [ObservableProperty] public partial string? Detail { get; private set; }
    [ObservableProperty] public partial string? Problem { get; private set; }
    [ObservableProperty] public partial bool CanSave { get; private set; }
    [ObservableProperty] public partial IReadOnlyList<HeardApp> Apps { get; private set; } = [];
    [ObservableProperty] public partial bool NoApps { get; private set; }
    public bool Possible { get; } = Recorder.Possible;
    private readonly DispatcherTimer _timer;

    public RecorderViewModel(ShellViewModel shell) : base(shell)
    {
        Section = shell.Page?.Section ?? "Tools";
        _timer = new(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Show(), Dispatcher.CurrentDispatcher) { IsEnabled = false };
    }
    private AppSettings C => S.Settings.Current;
    private void Set(Action<AppSettings> a, params string[] also) { S.Settings.Update(a); foreach (var p in also) OnPropertyChanged(p); OnPropertyChanged(nameof(Needs)); Show(); }
    public bool On { get => C.Clips; set => Set(x => x.Clips = value, nameof(On)); }
    public int Seconds { get => C.ClipSeconds; set => Set(x => x.ClipSeconds = value); }
    public int Height { get => C.ClipHeight; set => Set(x => x.ClipHeight = value); }
    public int Fps { get => C.ClipFps; set => Set(x => x.ClipFps = value); }
    public int Quality { get => C.ClipMegabits; set => Set(x => x.ClipMegabits = value); }
    public bool Mic { get => C.ClipMicrophone; set => Set(x => x.ClipMicrophone = value); }
    public bool Programs { get => C.ClipPrograms; set => Set(x => x.ClipPrograms = value, nameof(Programs)); }
    public bool Screen { get => C.ClipScreen; set => Set(x => x.ClipScreen = value); }
    public string? Keys { get => C.ClipKeys; set => Set(x => x.ClipKeys = value); }
    /// <summary>What it costs, worked out from the choices.</summary>
    public string Needs
    {
        get
        {
            var mb = (C.ClipMegabits / 8.0 + 0.19 * 3) * (C.ClipSeconds + 2);
            var file = Format.Bytes(C.ClipMegabits / 8.0 * C.ClipSeconds * 1e6);
            return C.ClipSeconds <= ClipService.MemorySeconds ? $"A clip is about {file}. While you play, it needs about {Format.Bytes(mb * 1e6)} of memory." : $"A clip is about {file}. While you play, it uses about {Format.Bytes(mb * 1e6)} on your drive, and little memory.";
        }
    }

    public override void Enter()
    {
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in C.ClipLeaveOut) seen[f] = Path.GetFileNameWithoutExtension(f);
        Apps = [.. seen.Select(App)];
        _ = Task.Run(() => Volumes.Apps().Select(a => (File: Path.GetFileName(a.File), Name: Recorder.NameOf(a.File))).ToList()).ContinueWith(t =>
        {
            foreach (var (f, n) in t.Result) seen[f] = n;
            Apps = [.. seen.OrderBy(x => x.Value).Select(App)];
            NoApps = Apps.Count == 0;
        }, TaskScheduler.FromCurrentSynchronizationContext());
        _timer.Start();
        Show();
    }
    private HeardApp App(KeyValuePair<string, string> x) => new(x.Key, x.Value, !C.ClipLeaveOut.Contains(x.Key), (f, on) => Set(s => { if (on) s.ClipLeaveOut.Remove(f); else s.ClipLeaveOut.Add(f); }));
    public override void Leave() => _timer.Stop();

    private void Show()
    {
        var c = S.Clips;
        var r = c.Recorder;
        Problem = !Possible ? "This version of Windows cannot record windows. It needs Windows 10 version 2004 or newer." : c.Problem;
        CanSave = r is not null && !c.Saving && r.Held.TotalSeconds >= 1;
        State = !C.Clips ? "Off" : r is null ? S.Library.Running.Count > 0 ? "Waiting for the game's window" : "Ready. It starts by itself when you open a game." : $"Holding the last {Math.Min(r.Held.TotalSeconds, C.ClipSeconds):0} seconds of {c.Game?.Game.Title}";
        Detail = r is null || r.Size.Width == 0 ? null : $"{r.Size.Width} × {r.Size.Height}, {(r.OnGraphicsCard ? "encoded by your graphics card" : "encoded by your processor, at 720p and 30 pictures a second to keep the game smooth")}{(r.Sounds.Count > 0 ? ". Sounds: " + string.Join(", ", r.Sounds) : "")}";
    }
    [RelayCommand] private void Save() => S.Clips.Save();
    [RelayCommand] private void OpenClips() => Shell.Open(new ClipsViewModel(Shell));
}

public sealed partial class OverlayItem(string key, string name, bool on, Action save) : ObservableObject
{
    public string Key => key;
    public string Name => name;
    [ObservableProperty] public partial bool On { get; set; } = on;
    partial void OnOnChanged(bool value) => save();
}
public sealed record Corner(string Key, string Name);
public sealed partial class OverlayViewModel : PageViewModel
{
    public override string Title => "Overlay";
    public override string Section { get; }
    public IReadOnlyList<OverlayItem> Items { get; }
    public IReadOnlyList<Corner> Corners { get; } = [new("TopLeft", "Top left"), new("TopRight", "Top right"), new("BottomLeft", "Bottom left"), new("BottomRight", "Bottom right")];
    public StripView Preview { get; } = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly DispatcherTimer _timer;
    private IDisposable? _glance;
    public OverlayViewModel(ShellViewModel shell) : base(shell)
    {
        Section = shell.Page?.Section ?? "Tools";
        Items = [.. StripView.All.Select(a => new OverlayItem(a.Key, a.Name, C.OverlayItems.Contains(a.Key), Keep))];
        _timer = new(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Show(), Dispatcher.CurrentDispatcher) { IsEnabled = false };
    }
    private AppSettings C => S.Settings.Current;
    private void Keep() { S.Settings.Update(x => x.OverlayItems = [.. Items.Where(i => i.On).Select(i => i.Key)]); Show(); }
    public bool On { get => C.Overlay; set { S.Settings.Update(x => x.Overlay = value); OnPropertyChanged(); } }
    public string Place { get => C.OverlayCorner; set { S.Settings.Update(x => x.OverlayCorner = value); OnPropertyChanged(); Show(); } }
    public int Strength { get => C.OverlayStrength; set { S.Settings.Update(x => x.OverlayStrength = value); OnPropertyChanged(); Show(); } }
    public string? Keys { get => C.OverlayKeys; set => S.Settings.Update(x => x.OverlayKeys = value); }
    public HorizontalAlignment Across => C.OverlayCorner.EndsWith("Left") ? HorizontalAlignment.Left : HorizontalAlignment.Right;
    public override void Enter() { _glance = S.Monitor.Glance(); _timer.Start(); Show(); }
    public override void Leave() { _timer.Stop(); _glance?.Dispose(); _glance = null; }
    private void Show()
    {
        Preview.HorizontalAlignment = C.OverlayCorner.EndsWith("Left") ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        Preview.VerticalAlignment = C.OverlayCorner.StartsWith("Top") ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        Preview.Show(C, StripView.Texts(C, S.Monitor.Latest, S.Library.Running.LastOrDefault()?.Played ?? TimeSpan.Zero, S.Clips, DateTime.Now, 144), null, false);
    }
}

/// <summary>One sound of a clip, to switch off or turn down.</summary>
public sealed partial class ClipSoundItem(ClipSound s, Action changed) : ObservableObject
{
    public string Name => s.Name;
    public bool IsMic => s.File is null;
    public string Icon => IsMic ? "mic" : "volume-2";
    [ObservableProperty] public partial bool On { get; set; } = s.Level > 0;
    [ObservableProperty] public partial int Volume { get; set; } = s.Level > 0 ? (int)Math.Round(s.Level * 100) : 100;
    public double Level => On ? Volume / 100.0 : 0;
    partial void OnOnChanged(bool value) => changed();
    partial void OnVolumeChanged(int value) => changed();
}
