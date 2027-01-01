using System.Diagnostics;
using System.IO;
using System.Text;
using SleekHub.Core;
using SleekHub.Core.Minecraft;

namespace SleekHub.App.Services;

/// <summary>Starts Sleek Host's window, and asks it now and then who is online. Only for people who turned friends on in it.</summary>
public sealed class FriendsNow(AppServices s)
{
    private static readonly TimeSpan Every = TimeSpan.FromMinutes(4);
    private DateTime _asked;
    private int _busy;
    public IReadOnlyList<HostFriend> All { get; private set; } = [];
    public event Action? Changed;
    public bool On => File.Exists(Path.Combine(s.Paths.RoamingAppData, "SleekHost", "friends.on"));

    /// <summary>Looks again when the last look is a few minutes old. It costs a small program for a few seconds, so only a page that shows it asks.</summary>
    public async Task LookAsync()
    {
        if (!On) { Set([]); return; }
        if (DateTime.UtcNow - _asked < Every || Interlocked.Exchange(ref _busy, 1) != 0) return;
        _asked = DateTime.UtcNow;
        try
        {
            using var ct = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            Set(await Task.Run(async () =>
            {
                if (Command(false, "friends") is not { } psi) return [];
                (psi.RedirectStandardOutput, psi.StandardOutputEncoding) = (true, Encoding.UTF8);
                using var p = Process.Start(psi);
                if (p is null) return [];
                try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                try { var text = await p.StandardOutput.ReadToEndAsync(ct.Token); await p.WaitForExitAsync(ct.Token); return SleekHost.Friends(text); }
                finally { if (!p.HasExited) p.Kill(); }
            }));
        }
        catch (Exception e) when (SafeIo.IsExpected(e) || e is OperationCanceledException or System.ComponentModel.Win32Exception or InvalidDataException or InvalidOperationException) { s.Log.Error("Friends", e); }
        finally { _busy = 0; }
    }
    private void Set(IReadOnlyList<HostFriend> l) { if (l.SequenceEqual(All)) return; All = l; Changed?.Invoke(); }

    private ProcessStartInfo? Command(bool window, params string[] args)
    {
        if (SleekHost.Java(s.Javas()) is not { } java) return null;
        var quiet = Path.Combine(Path.GetDirectoryName(java.Exe)!, "javaw.exe");
        var psi = new ProcessStartInfo(window && File.Exists(quiet) ? quiet : java.Exe) { UseShellExecute = false, CreateNoWindow = true };
        if (!window) foreach (var a in new[] { "-Xmx96m", "-XX:+UseSerialGC", "-XX:TieredStopAtLevel=1" }) psi.ArgumentList.Add(a);
        psi.ArgumentList.Add("-jar");
        psi.ArgumentList.Add(s.SleekHost.Copy());
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment.Remove("JAVA_TOOL_OPTIONS");
        psi.Environment.Remove("_JAVA_OPTIONS");
        return psi;
    }

    /// <summary>The window is a program of its own and stays open when SleekHub closes, so nobody loses the connection.</summary>
    public Task OpenAsync(params string[] args) => Task.Run(() => { using var p = Process.Start(Command(true, args) ?? throw new IOException("Sleek Host needs Java 17 or newer, and none was found on this PC.")); });
}
