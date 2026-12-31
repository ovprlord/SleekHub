using System.IO;
using System.Windows;
using SleekHub.Core;
using SleekHub.Core.Data;
using SleekHub.Core.Games;
using SleekHub.Platform.Recording;

namespace SleekHub.App.Services;

/// <summary>Holds the last seconds of the game that runs, and saves them when asked. Without a game, or switched off, it does nothing at all.</summary>
public sealed class ClipService : IDisposable
{
    private readonly SettingsStore _settings;
    private readonly LibraryService _library;
    private readonly IAppLog _log;
    private readonly string _folder;
    private readonly Lock _gate = new();
    private readonly Timer _timer;
    private Recorder? _now;
    private nint _window;
    private int _elsewhere, _failed;
    private bool _saving, _gone;
    private string? _with;

    /// <summary>What it is doing changed. On any thread.</summary>
    public event Action? Changed;
    public event Action<string>? Saved;
    public event Action<string>? Failed;
    public Recorder? Recorder => _now;
    public RunningGame? Game { get; private set; }
    public string? Problem { get; private set; }
    public bool Saving => _saving;
    public bool Recording => _now is not null;

    /// <summary>Longer than this would take too much memory, so it is kept on disk.</summary>
    public const int MemorySeconds = 60;

    public ClipService(SettingsStore settings, LibraryService library, IAppLog log, string dataDir)
    {
        (_settings, _library, _log) = (settings, library, log);
        _folder = Path.Combine(dataDir, "clip-parts");
        _timer = new(_ => { try { Look(); } catch (Exception e) { _log.Error("Clips", e); } }); // nothing may escape a timer
        library.RunningChanged += Follow;
        settings.Changed += Follow;
        // What a crash or a power cut left behind.
        _ = Task.Run(() => { try { if (Directory.Exists(_folder)) foreach (var f in Directory.GetFiles(_folder, "*.part")) File.Delete(f); } catch (Exception e) when (SafeIo.IsExpected(e)) { } });
    }

    private static string Of(AppSettings c) => $"{c.ClipSeconds} {c.ClipHeight} {c.ClipFps} {c.ClipMegabits} {c.ClipMicrophone} {c.ClipPrograms} {c.ClipScreen} {string.Join('|', c.ClipLeaveOut.Order())}";
    private void Follow()
    {
        var c = _settings.Current;
        var on = c.Clips && _library.Running.Count > 0;
        if (_with is { } w && w != Of(c)) (Problem, _failed) = (null, 0);
        if (on || _now is not null) _timer.Change(0, on ? 3000 : Timeout.Infinite); else _timer.Change(Timeout.Infinite, Timeout.Infinite);
    }

    private void Look()
    {
        if (!_gate.TryEnter()) return;
        try
        {
            if (_gone) return;
            var c = _settings.Current;
            var game = _library.Running.LastOrDefault();
            if (!c.Clips || game is null) { if (_now is not null || Game is not null) Stop(); (Problem, _failed) = (null, 0); return; }
            if (_now is not null)
            {
                if (_saving) return;
                // A launcher can open the real game in another window, and settings can change during a game.
                var front = c.ClipScreen ? 0 : GameWindow.InFront(game.Pids);
                _elsewhere = front != 0 && front != _window ? _elsewhere + 1 : 0;
                if (_now.Problem is null && _with == Of(c) && _elsewhere < 2) return;
                Stop();
            }
            if (_failed >= 3) return;
            var window = GameWindow.Find(game.Pids);
            if (window == 0) return;
            _with = Of(c);
            var o = new ClipOptions(TimeSpan.FromSeconds(Math.Clamp(c.ClipSeconds, 10, 600)), c.ClipHeight, c.ClipFps, Math.Clamp(c.ClipMegabits, 3, 80), c.ClipMicrophone, c.ClipPrograms, c.ClipLeaveOut.ToArray(), c.ClipSeconds > MemorySeconds ? _folder : null);
            try
            {
                var pids = game.Pids;
                var r = new Recorder(c.ClipScreen ? GameWindow.ScreenOf(window) : window, c.ClipScreen, o, _log, p => pids.Contains(p) ? game.Game.Title : null);
                r.Ended += () => Task.Run(() => { lock (_gate) if (_now == r) { if (r.Problem is { } p) { Problem = p; _failed = 3; } Stop(); } });
                (_now, _window, _elsewhere, Game) = (r, window, 0, game);
                _log.Info($"Clips: holding the last {o.Length.TotalSeconds:0} seconds of {game.Game.Title}");
            }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException or InvalidOperationException or DllNotFoundException or ArgumentException or InvalidCastException)
            {
                _log.Error("Clips", e);
                if (++_failed >= 3) Problem = "Windows did not let SleekHub record this game.";
            }
            Changed?.Invoke();
        }
        finally { _gate.Exit(); }
    }
    private void Stop() { _now?.Dispose(); (_now, Game, _window) = (null, null, 0); Changed?.Invoke(); }

    public void Save()
    {
        if (_now is not { } r) { Failed?.Invoke(_settings.Current.Clips ? "No game is being recorded" : "Clips are switched off"); return; }
        if (_saving) return;
        _saving = true;
        Changed?.Invoke();
        var game = Game?.Game.Title ?? "Game";
        var length = TimeSpan.FromSeconds(_settings.Current.ClipSeconds);
        _ = Task.Run(() =>
        {
            try
            {
                var path = Clips.NewFile(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), game, DateTime.Now);
                r.Save(path, length);
                _log.Info($"Clip saved: {path}");
                Saved?.Invoke(path);
            }
            catch (Exception e) when (SafeIo.IsExpected(e) || e is ObjectDisposedException) { _log.Error("Saving a clip", e); Failed?.Invoke(e is ObjectDisposedException ? "The game was closed" : e.Message); }
            catch (Exception e) { _log.Error("Saving a clip", e); Failed?.Invoke("The clip was not saved"); }
            finally { _saving = false; Changed?.Invoke(); }
        });
    }

    public void Dispose() { _timer.Dispose(); lock (_gate) { _gone = true; _now?.Dispose(); _now = null; } }
}
