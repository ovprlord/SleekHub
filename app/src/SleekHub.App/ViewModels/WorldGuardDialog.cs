using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SleekHub.App.Services;
using SleekHub.Core;
using SleekHub.Core.Minecraft;

namespace SleekHub.App.ViewModels;

/// <summary>Shown while worlds are copied before a change. True means the change may go on.</summary>
public sealed partial class WorldGuardDialog(WorldGuard guard, IReadOnlyList<WorldDue> due, string why) : DialogBase
{
    /// <summary>From here on it takes long and fills the drive, so the user is asked first.</summary>
    private const long Large = 3L << 30;
    private readonly CancellationTokenSource _stop = new();
    private long _since;
    /// <summary>The second half of a double click on “Back up” must not stop the backup it has just started.</summary>
    private bool Early => Step == "Working" && Environment.TickCount64 - _since < 700;

    public override string Title => Step switch { "Ask" => "Back up your worlds first?", "Failed" => "Not every world was backed up", _ => "Backing up your worlds first" };
    public string Why => why;
    public string Size { get; } = $"{Format.Count(due.Count, "world")}, {Format.Bytes(due.Sum(w => w.SizeBytes))}. The next time only worlds you played since are copied.";
    public override double Width => 640;
    public bool Several => due.Count > 1;
    /// <summary>Ask, Working, Failed</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Title))] public partial string Step { get; private set; } = due.Sum(w => w.SizeBytes) > Large ? "Ask" : "Working";
    [ObservableProperty] public partial string World { get; private set; } = due[0].Name;
    [ObservableProperty] public partial string? Count { get; private set; }
    [ObservableProperty] public partial double Percent { get; private set; }
    [ObservableProperty] public partial IReadOnlyList<string> Failures { get; private set; } = [];
    public int Made { get; private set; }

    public void Start()
    {
        _ = Result.ContinueWith(_ => _stop.Cancel(), TaskScheduler.Default); // whichever way it was answered, also with Esc
        if (Step == "Working") _ = RunAsync(due);
    }

    private async Task RunAsync(IReadOnlyList<WorldDue> l)
    {
        (Step, _since) = ("Working", Environment.TickCount64);
        try
        {
            var bad = await guard.BackUpAsync(l, new Progress<(WorldDue World, int Number, string Text)>(p =>
            {
                (World, Count) = (p.World.Name, l.Count > 1 ? $"World {p.Number} of {l.Count}" : null);
                Percent = int.TryParse(string.Concat(p.Text.Where(char.IsAsciiDigit)), out var n) ? n : 0;
            }), _stop.Token);
            Made = l.Count - bad.Count;
            if (bad.Count == 0) { Finish(true); return; }
            (Failures, Step) = (bad, "Failed");
        }
        catch (OperationCanceledException) { } // the button that stopped it has answered already
    }
    [RelayCommand] private Task All() => RunAsync(due);
    [RelayCommand] private Task Only() => RunAsync([due[0]]);
    [RelayCommand] private void Skip() { if (!Early) Finish(true); }
    [RelayCommand] private void GiveUp() { if (!Early) Finish(false); }
}
