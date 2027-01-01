using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SleekHub.App.Controls;
using SleekHub.App.Services;
using SleekHub.Core.Input;
using SleekHub.Platform;

namespace SleekHub.App.ViewModels;

public sealed partial class GearLight(string name, int id) : ObservableObject
{
    public string Name => name;
    public int Id => id;
    [ObservableProperty] public partial bool On { get; set; }
    [ObservableProperty] public partial bool Tried { get; set; }
}

/// <summary>Shows what keyboard, mouse and controller send at this moment. Nothing is kept, and everything stops when the page closes.</summary>
public sealed partial class InputTestViewModel(ShellViewModel shell) : PageViewModel(shell), IGearNews, IUsesController
{
    public override string Title => "Test your gear";
    public override string Section { get; } = shell.Page?.Section ?? "Tools";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(OnKeyboard), nameof(OnMouse), nameof(OnPad))] public partial string Tab { get; set; } = "Keyboard";
    public bool OnKeyboard => Tab == "Keyboard";
    public bool OnMouse => Tab == "Mouse";
    public bool OnPad => Tab == "Controller";
    partial void OnTabChanged(string value) => Follow();
    public override void Enter() { _open = true; Follow(); }
    public override void Leave() { _open = false; Follow(); }
    public override void Rest() => Leave();
    public override void Wake() => Enter();
    private bool _open;

    // ---------- keyboard ----------

    [ObservableProperty] public partial bool Listening { get; private set; }
    [ObservableProperty] public partial int Held { get; private set; }
    [ObservableProperty] public partial int Most { get; private set; }
    [ObservableProperty] public partial int KeysTried { get; private set; }
    [ObservableProperty] public partial string? OtherKeys { get; private set; }
    public void Keys(int held, int most, int tried, string? others) => (Held, Most, KeysTried, OtherKeys) = (held, most, tried, others is null ? null : "Also worked: " + others);
    public void KeyboardInUse(bool on) => Listening = on;

    // ---------- mouse ----------

    public IReadOnlyList<GearLight> MouseButtons { get; } = [new("Left", 0), new("Right", 1), new("Wheel click", 2), new("Back", 3), new("Forward", 4)];
    [ObservableProperty] public partial bool MouseInside { get; private set; }
    [ObservableProperty] public partial string Rate { get; private set; } = "–";
    [ObservableProperty] public partial string BestRate { get; private set; } = "–";
    [ObservableProperty] public partial int WheelUp { get; private set; }
    [ObservableProperty] public partial int WheelDown { get; private set; }
    [ObservableProperty] public partial int Clicks { get; private set; }
    [ObservableProperty] public partial string Doubles { get; private set; } = NoClicks;
    [ObservableProperty] public partial bool Suspicious { get; private set; }
    private const string NoClicks = "Click slowly a few times with each button.";
    public void Mouse(MouseNews n)
    {
        MouseInside = n.Inside;
        foreach (var b in MouseButtons) (b.On, b.Tried) = (n.Held.Contains(b.Id), n.Tried.Contains(b.Id));
        (Rate, BestRate) = (n.Rate is { } r ? $"{r:0}" : "–", n.Best is { } m ? $"{m:0}" : "–");
        (WheelUp, WheelDown, Clicks, Suspicious) = (n.WheelUp, n.WheelDown, n.Clicks, n.Suspicious > 0);
        Doubles = n.Clicks == 0 ? NoClicks
            : n.Suspicious > 0 ? $"{(n.Suspicious == 1 ? "One click" : $"{n.Suspicious} clicks")} came less than {ClickWatch.TooFastMs} ms after letting go, the shortest after {n.ShortestMs:0} ms. Fingers are rarely that fast. If you clicked slowly, the switch is probably worn."
            : "No click followed another too fast to be yours.";
    }

    // ---------- controller ----------

    [ObservableProperty] public partial IReadOnlyList<GearLight> PadButtons { get; private set; } = Lights(PadKind.Xbox);
    [ObservableProperty] public partial string PadName { get; private set; } = "";
    private static IReadOnlyList<GearLight> Lights(PadKind k)
    {
        var names = k switch
        {
            PadKind.PlayStation => new[] { "✕", "○", "□", "△", "L1", "R1", "Share", "Options", "L3", "R3" },
            PadKind.Nintendo => ["A", "B", "X", "Y", "L", "R", "−", "+", "Left stick", "Right stick"],
            _ => ["A", "B", "X", "Y", "LB", "RB", "View", "Menu", "Left stick", "Right stick"],
        };
        int[] bits = [0x1000, 0x2000, 0x4000, 0x8000, 0x100, 0x200, 0x20, 0x10];
        return [.. bits.Select((b, i) => new GearLight(names[i], b)), new("Up", 1), new("Down", 2), new("Left", 4), new("Right", 8), new(names[8], 0x40), new(names[9], 0x80)];
    }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoPad))] public partial bool HasPad { get; private set; }
    public bool NoPad => !HasPad;
    [ObservableProperty] public partial double LeftX { get; private set; }
    [ObservableProperty] public partial double LeftY { get; private set; }
    [ObservableProperty] public partial double RightX { get; private set; }
    [ObservableProperty] public partial double RightY { get; private set; }
    [ObservableProperty] public partial bool LeftIn { get; private set; }
    [ObservableProperty] public partial bool RightIn { get; private set; }
    [ObservableProperty] public partial double LeftTrigger { get; private set; }
    [ObservableProperty] public partial double RightTrigger { get; private set; }
    [ObservableProperty] public partial bool Measuring { get; private set; }
    [ObservableProperty] public partial string? LeftRest { get; private set; }
    [ObservableProperty] public partial string? RightRest { get; private set; }
    private DispatcherTimer? _timer;
    private Pads? _pads;
    private IPad? _pad;
    private long _shakeUntil;
    private List<PadState>? _samples;

    private void Follow()
    {
        if (_open && OnPad)
        {
            if (_timer is not null) return;
            _pads = new();
            _timer = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) };
            _timer.Tick += (_, _) => Tick();
            _timer.Start();
            return;
        }
        _timer?.Stop();
        _timer = null;
        Still();
        _pads?.Dispose();
        (_pads, _pad, HasPad, _samples, Measuring) = (null, null, false, null, false);
    }
    private void Still() { if (_shakeUntil == 0) return; _shakeUntil = 0; if (_pad is { } p) p.Shake(0, 0); }

    private void Tick()
    {
        if (_pads is not { } pads) return;
        // A controller also reaches windows in the back. A game in front keeps it for itself.
        if (System.Windows.Application.Current?.MainWindow is not { IsActive: true }) { Still(); pads.Close(); return; }
        _ = pads.LookAsync(TimeSpan.FromSeconds(2));
        if (pads.Read() is not { } s) { (_pad, HasPad, _samples, Measuring, _shakeUntil) = (null, false, null, false, 0); return; }
        if (!ReferenceEquals(pads.Now, _pad))
        {
            Still();
            (_pad, HasPad, _samples, Measuring, LeftRest, RightRest) = (pads.Now, true, null, false, null, null);
            (PadName, PadButtons) = (_pad!.Name, Lights(_pad.Kind));
        }
        if (_shakeUntil != 0 && Environment.TickCount64 >= _shakeUntil) Still();
        foreach (var b in PadButtons) { b.On = (s.Buttons & b.Id) != 0; b.Tried |= b.On; }
        (LeftX, LeftY, RightX, RightY) = (s.LeftX / 32768.0, s.LeftY / 32768.0, s.RightX / 32768.0, s.RightY / 32768.0);
        (LeftIn, RightIn, LeftTrigger, RightTrigger) = ((s.Buttons & 0x40) != 0, (s.Buttons & 0x80) != 0, s.LeftTrigger / 2.55, s.RightTrigger / 2.55);
        if (_samples is not { } l) return;
        l.Add(s);
        if (l.Count < 90) return;
        LeftRest = StickRest.Say(StickRest.Drift([.. l.Select(x => (x.LeftX, x.LeftY))]));
        RightRest = StickRest.Say(StickRest.Drift([.. l.Select(x => (x.RightX, x.RightY))]));
        (_samples, Measuring) = (null, false);
    }
    [RelayCommand] private void Drift() { if (_pad is null) return; (_samples, Measuring, LeftRest, RightRest) = ([], true, null, null); }
    [RelayCommand] private void ShakeStrong() => Shake(.8, 0);
    [RelayCommand] private void ShakeLight() => Shake(0, .8);
    private void Shake(double strong, double light)
    {
        if (_pad is not { } p) return;
        if (p.Shake(strong, light)) _shakeUntil = Environment.TickCount64 + 700; else S.Toasts.Show("This controller did not vibrate", p.Kind == PadKind.PlayStation ? "PlayStation controllers can only be asked to with a cable." : p.Kind == PadKind.Xbox ? null : "SleekHub can only ask Xbox and PlayStation controllers.", ToastKind.Error);
    }
}
