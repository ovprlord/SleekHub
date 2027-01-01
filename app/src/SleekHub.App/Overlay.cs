using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using SleekHub.App.Controls;
using SleekHub.App.Services;
using SleekHub.Core;
using SleekHub.Core.Data;
using SleekHub.Core.Monitoring;
using SleekHub.Platform.Recording;

namespace SleekHub.App;

/// <summary>
/// A small strip in a corner above the game. It is an ordinary window of SleekHub that clicks go through: nothing is put into the game.
/// It exists only while a game is in front, and draws at most once a second.
/// </summary>
public sealed partial class Overlay : IDisposable
{
    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static partial nint GetLong64(nint h, int i);
    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW")] private static partial int GetLong32(nint h, int i);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static partial nint SetLong64(nint h, int i, nint v);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongW")] private static partial int SetLong32(nint h, int i, int v);
    private static nint GetLong(nint h, int i) => nint.Size == 8 ? GetLong64(h, i) : GetLong32(h, i);
    private static nint SetLong(nint h, int i, nint v) => nint.Size == 8 ? SetLong64(h, i, v) : SetLong32(h, i, (int)v);
    [LibraryImport("user32.dll")] private static partial int SetWindowPos(nint h, nint after, int x, int y, int w, int hh, uint flags);
    [LibraryImport("user32.dll")] private static partial int SetWindowDisplayAffinity(nint h, uint how);
    [LibraryImport("user32.dll")] private static partial uint GetDpiForWindow(nint h);

    private readonly AppServices _s;
    private readonly DispatcherTimer _timer;
    private Window? _w;
    private StripView? _strip;
    private nint _h;
    private string? _note;
    private bool _noteBad, _hidden;
    private DateTime _noteUntil;
    private (int, int, int, int) _at;
    private FrameCounter? _frames;
    private nint _noFrames;
    private object? _countOf;
    private long _shown, _since;

    public Overlay(AppServices s)
    {
        _s = s;
        _timer = new(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Tick(), Dispatcher.CurrentDispatcher) { IsEnabled = false };
        void Later() => Dispatcher.CurrentDispatcher.InvokeAsync(Follow);
        var d = Dispatcher.CurrentDispatcher;
        s.Library.RunningChanged += () => d.InvokeAsync(Follow);
        s.Settings.Changed += () => d.InvokeAsync(Follow);
        s.Clips.Saved += p => d.InvokeAsync(() => Say("Clip saved", false));
        s.FpsRun.Said += (m, bad) => d.InvokeAsync(() => Say(m, bad));
        s.Clips.Failed += m => d.InvokeAsync(() => Say(m, true));
        Later();
    }

    /// <summary>Shows or hides it until the next game.</summary>
    public void Toggle()
    {
        if (!_s.Settings.Current.Overlay) { _s.Settings.Update(x => x.Overlay = true); _hidden = false; return; }
        _hidden = !_hidden;
        Tick();
    }

    /// <summary>A few words for a moment, also with the strip switched off: the answer to a key that was pressed.</summary>
    public void Say(string text, bool bad)
    {
        if (_s.Library.Running.Count == 0) { _s.Toasts.Show(text, null, bad ? ToastKind.Error : ToastKind.Success); return; }
        (_note, _noteBad, _noteUntil) = (text, bad, DateTime.UtcNow.AddSeconds(Math.Max(3, text.Length / 12)));
        _timer.Start();
        Tick();
    }

    private void Follow()
    {
        var game = _s.Library.Running.Count > 0;
        if (!game) _hidden = false;
        var on = game && (_s.Settings.Current.Overlay || _note is not null);
        _s.Monitor.ForOverlay(game && _s.Settings.Current.Overlay && _s.Settings.Current.OverlayItems.Overlaps(StripView.Readings));
        if (on) { _timer.Start(); Tick(); } else { _timer.Stop(); Close(); }
    }

    private void Tick()
    {
        var c = _s.Settings.Current;
        if (_note is not null && DateTime.UtcNow > _noteUntil) _note = null;
        var strip = c.Overlay && !_hidden;
        if (_s.Library.Running.LastOrDefault() is not { } game || !strip && _note is null) { Hide(); if (!c.Overlay && _note is null) _timer.Stop(); return; }
        var front = GameWindow.InFront(_s.Library.Running.SelectMany(r => r.Pids).ToHashSet());
        if (front == 0 || GameWindow.Place(front) is not { } place) { Hide(); return; }
        if (_w is null) Open();
        _strip!.Show(c, strip ? StripView.Texts(c, _s.Monitor.Latest, game.Played, _s.Clips, DateTime.Now, c.OverlayItems.Contains("Fps") ? Rate(front, c) : null) : [], _note, _noteBad);
        _w!.UpdateLayout();
        if (!_w.IsVisible) _w.Show();
        Put(place, c.OverlayCorner);
    }

    /// <summary>Frames per second since the last look. The clip recorder already gets every picture; without it, they are only counted.</summary>
    private double? Rate(nint window, AppSettings c)
    {
        var rec = c.ClipScreen ? null : _s.Clips.Recorder;
        if (rec is not null || _frames is { } f && f.Window != window) { _frames?.Dispose(); _frames = null; }
        if (rec is null && _frames is null && _noFrames != window && (_frames = FrameCounter.Of(window)) is null) _noFrames = window;
        object? of = (object?)rec ?? _frames;
        if (of is null) return null;
        var (n, now) = (rec?.Shown ?? _frames!.Shown, System.Diagnostics.Stopwatch.GetTimestamp());
        double? rate = of == _countOf ? (n - _shown) / System.Diagnostics.Stopwatch.GetElapsedTime(_since, now).TotalSeconds : null;
        (_countOf, _shown, _since) = (of, n, now);
        return rate;
    }

    private void Open()
    {
        _strip = new StripView();
        _w = new Window
        {
            Title = "SleekHub overlay", WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = true,
            Focusable = false, IsHitTestVisible = false, SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = WindowStartupLocation.Manual, Left = -9999, Top = -9999, Content = _strip,
        };
        _h = new WindowInteropHelper(_w).EnsureHandle();
        // Clicks go through, it never takes the focus, and it is not among the windows of Alt+Tab.
        SetLong(_h, -20, GetLong(_h, -20) | 0x20 | 0x08000000 | 0x80);
        if (Environment.GetEnvironmentVariable("SLEEKHUB_SEE_OVERLAY") is null) _ = SetWindowDisplayAffinity(_h, 0x11); // not in recordings and screenshots, except in the check that looks at it
        _at = default;
    }
    private void Put((int X, int Y, int Width, int Height) g, string corner)
    {
        var scale = GetDpiForWindow(_h) / 96.0;
        var (w, h) = ((int)Math.Ceiling(_w!.ActualWidth * scale), (int)Math.Ceiling(_w.ActualHeight * scale));
        var gap = (int)(10 * scale);
        var at = (corner.EndsWith("Left") ? g.X + gap : g.X + g.Width - w - gap, corner.StartsWith("Top") ? g.Y + gap : g.Y + g.Height - h - gap, w, h);
        if (at == _at && _w.IsVisible) return;
        _at = at;
        _ = SetWindowPos(_h, -1, at.Item1, at.Item2, 0, 0, 0x1 | 0x10); // only moves, and stays on top
    }
    private void Hide() { _frames?.Dispose(); (_frames, _countOf) = (null, null); if (_w is { IsVisible: true }) _w.Hide(); _at = default; }
    private void Close() { Hide(); _w?.Close(); (_w, _strip, _h) = (null, null, 0); }
    public void Dispose() { _timer.Stop(); Close(); }
}

/// <summary>The strip itself, also shown as a preview on its page.</summary>
public sealed class StripView : Border
{
    public static readonly IReadOnlyList<(string Key, string Name)> All = [("Fps", "Frames per second"), ("Clock", "Clock"), ("Session", "Time played"), ("Cpu", "Processor"), ("Gpu", "Graphics"), ("GpuTemp", "GPU temperature"), ("Ram", "Memory"), ("Clips", "Clip recorder")];
    public static readonly string[] Readings = ["Cpu", "Gpu", "GpuTemp", "Ram"];
    private readonly StackPanel _row = new() { Orientation = Orientation.Horizontal };
    private string _shown = "";

    public StripView()
    {
        // No box: only the text, with a thin dark edge so that it can be read above anything.
        Padding = new Thickness(5);
        Effect = new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth = 0, BlurRadius = 4, Color = Colors.Black, Opacity = 1 };
        SnapsToDevicePixels = true;
        Child = _row;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
    }

    public static IReadOnlyList<(string? Icon, string? Label, string Text)> Texts(AppSettings c, MetricsSnapshot? m, TimeSpan played, ClipService clips, DateTime now, double? fps)
    {
        var l = new List<(string?, string?, string)>();
        foreach (var (key, _) in All.Where(a => c.OverlayItems.Contains(a.Key)))
            if (key switch
                {
                    "Fps" => fps is { } v ? (null, "FPS", $"{v:0}") : null,
                    "Clock" => (null, null, now.ToString("t")),
                    "Session" => ("gamepad-2", null, $"{(int)played.TotalHours}:{played.Minutes:00}"),
                    "Cpu" => m?.CpuPercent is { } v ? (null, "CPU", $"{v:0}%") : null,
                    "Gpu" => m?.GpuPercent is { } v ? (null, "GPU", $"{v:0}%") : null,
                    "GpuTemp" => m?.GpuTemp is { } v ? ("thermometer", null, $"{v:0}°") : null,
                    "Ram" => m?.RamPercent is { } v ? (null, "RAM", $"{v:0}%") : null,
                    "Clips" => clips.Recording ? ("clapperboard", null, $"{Math.Min(clips.Recorder?.Held.TotalSeconds ?? 0, c.ClipSeconds):0} s") : null,
                    _ => ((string?, string?, string)?)null,
                } is { } t) l.Add(t);
        return l;
    }

    public void Show(AppSettings c, IReadOnlyList<(string? Icon, string? Label, string Text)> items, string? note, bool bad)
    {
        Opacity = note is null ? Math.Clamp(c.OverlayStrength, 20, 100) / 100.0 : 1;
        var all = $"{string.Join("|", items)}|{note}|{bad}|{TryFindResource("Accent")}";
        if (all == _shown) return; // nothing new, nothing to draw
        _shown = all;
        _row.Children.Clear();
        var accent = (Brush)FindResource("Accent");
        TextBlock T(string s, Brush b, bool strong) => new() { Text = s, FontFamily = (FontFamily)FindResource("Font"), FontSize = 12.5, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, Foreground = b, VerticalAlignment = VerticalAlignment.Center };
        var (white, grey) = (new SolidColorBrush(Color.FromRgb(240, 244, 242)), new SolidColorBrush(Color.FromRgb(205, 212, 208)));
        void Icon(string k, Brush b) => _row.Children.Add(new Icon { Kind = k, Width = 13, Height = 13, Foreground = b, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) });
        foreach (var (icon, label, text) in items)
        {
            if (_row.Children.Count > 0) _row.Children.Add(new Border { Width = 1, Height = 11, Background = new SolidColorBrush(Color.FromArgb(110, 255, 255, 255)), Margin = new Thickness(9, 1, 9, 0) });
            if (icon is not null) Icon(icon, icon == "clapperboard" ? accent : grey);
            if (label is not null) { var t = T(label, grey, false); t.Margin = new Thickness(0, 0, 5, 0); _row.Children.Add(t); }
            _row.Children.Add(T(text, white, true));
        }
        if (note is null) return;
        if (_row.Children.Count > 0) _row.Children.Add(new Border { Width = 12 });
        Icon(bad ? "circle-x" : "circle-check", bad ? (Brush)FindResource("Danger") : accent);
        _row.Children.Add(T(Words.Say(note), white, true));
    }
}
