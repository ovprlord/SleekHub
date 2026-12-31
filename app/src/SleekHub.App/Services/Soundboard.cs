using System.IO;
using SleekHub.Core;
using SleekHub.Core.Games;
using Windows.Devices.Enumeration;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace SleekHub.App.Services;

public sealed record SoundDevice(string Id, string Name);

/// <summary>Plays short sounds with Windows' own player, on the speakers or on another output that is already on this PC. It installs nothing and does not touch the microphone.</summary>
public sealed class Soundboard(AppServices s)
{
    private readonly object _lock = new();
    private readonly List<(long Id, MediaPlayer Player)> _now = [];
    public event Action? Changed;
    public bool Playing { get { lock (_lock) return _now.Count > 0; } }
    public bool IsPlaying(long id) { lock (_lock) return _now.Exists(x => x.Id == id); }

    public static async Task<IReadOnlyList<SoundDevice>> DevicesAsync()
    {
        try { return [.. (await DeviceInformation.FindAllAsync(DeviceClass.AudioRender)).Where(d => d.IsEnabled).Select(d => new SoundDevice(d.Id, d.Name))]; }
        catch (Exception e) when (Bad(e)) { return []; }
    }

    /// <summary>Plays a sound, or stops it when it is playing.</summary>
    public async Task ToggleAsync(Sound x)
    {
        if (IsPlaying(x.Id)) { Stop(x.Id); return; }
        if (!File.Exists(x.Path)) { s.Toasts.Show($"{x.Name} is gone", "The file was moved or deleted. Add it again from its new place.", ToastKind.Error); return; }
        var (want, also) = (s.Settings.Current.SoundDevice, s.Settings.Current.SoundAlsoHere);
        try
        {
            DeviceInformation? to = null;
            if (want.Length > 0)
                try { to = await DeviceInformation.CreateFromIdAsync(want); }
                catch (Exception e) when (Bad(e)) { }
            if (want.Length > 0 && to is not { IsEnabled: true }) { s.Toasts.Show("The chosen output is not connected", "Pick another one on the Soundboard page.", ToastKind.Error); return; }
            Start(x, to);
            if (to is not null && also) Start(x, null);
        }
        catch (Exception e) when (Bad(e)) { s.Log.Error("Soundboard", e); s.Toasts.Show($"{x.Name} did not play", "Windows could not play it. Look whether speakers are connected. If they are, use an MP3 or WAV file.", ToastKind.Error); Stop(x.Id); }
    }
    private void Start(Sound x, DeviceInformation? on)
    {
        var p = new MediaPlayer { Volume = Math.Clamp(x.Volume, 0, 100) / 100.0, AudioCategory = MediaPlayerAudioCategory.SoundEffects };
        p.CommandManager.IsEnabled = false; // media keys belong to the music
        if (on is not null) p.AudioDevice = on;
        void Done() { bool was; lock (_lock) was = _now.RemoveAll(n => n.Player == p) > 0; if (!was) return; p.Dispose(); Changed?.Invoke(); }
        // The player must not be taken away from inside its own message.
        p.MediaEnded += (_, _) => Task.Run(Done);
        p.MediaFailed += (_, e) => Task.Run(() => { s.Log.Info($"Soundboard: {e.Error} {e.ErrorMessage}"); if (on is null || !s.Settings.Current.SoundAlsoHere) s.Toasts.Show($"{x.Name} did not play", "Windows could not play it. Look whether speakers are connected. If they are, use an MP3 or WAV file.", ToastKind.Error); Done(); });
        lock (_lock) _now.Add((x.Id, p));
        p.Source = MediaSource.CreateFromUri(new Uri(x.Path));
        p.Play();
        Changed?.Invoke();
    }
    public void Stop(long? id = null)
    {
        List<MediaPlayer> l;
        lock (_lock) { l = [.. _now.Where(n => id is null || n.Id == id).Select(n => n.Player)]; _now.RemoveAll(n => l.Contains(n.Player)); }
        foreach (var p in l) try { p.Pause(); p.Dispose(); } catch (Exception e) when (Bad(e)) { }
        if (l.Count > 0) Changed?.Invoke();
    }
    // Windows N has no media parts, and a device can be pulled out at any moment.
    private static bool Bad(Exception e) => SafeIo.IsExpected(e) || e is System.Runtime.InteropServices.COMException or InvalidOperationException or ArgumentException or TypeLoadException or InvalidCastException;
}
