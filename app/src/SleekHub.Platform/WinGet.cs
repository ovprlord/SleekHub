using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using SleekHub.Core;
using SleekHub.Core.Apps;

namespace SleekHub.Platform;

/// <summary>Runs Windows' own package manager. It comes with the App Installer from the Microsoft Store; SleekHub never installs it.</summary>
public static class WinGet
{
    /// <summary>Only the one Windows put there, never another program of that name from somewhere in the search path.</summary>
    public static string? Find(KnownPaths p) => Path.Combine(p.LocalAppData, "Microsoft", "WindowsApps", "winget.exe") is var f && File.Exists(f) ? f : null;

    public static async Task<IReadOnlyList<AppUpdate>> ListAsync(string exe, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromMinutes(3));
        try
        {
            var (code, text) = await RunAsync(exe, AppUpdates.ListArgs, limit.Token);
            var l = AppUpdates.Parse(text, []);
            // Names that were cut off need the whole list of what is installed, which takes a few seconds more.
            if (text.Contains('…'))
            {
                var file = Path.Combine(Path.GetTempPath(), $"sleekhub-{Guid.NewGuid():N}.json");
                try { await RunAsync(exe, AppUpdates.ExportArgs(file), limit.Token); l = AppUpdates.Parse(text, AppUpdates.Ids(SafeIo.ReadText(file) ?? "")); }
                finally { try { File.Delete(file); } catch (Exception e) when (SafeIo.IsExpected(e)) { } }
            }
            if (l.Count == 0 && code != 0 && !AppUpdates.NothingNew(code)) throw new IOException(AppUpdates.Failure(code));
            return l;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new IOException("WinGet did not answer in time."); }
    }

    /// <summary>Updates one program. It cannot be stopped half way, since a program left half installed is worse than an old one.</summary>
    public static async Task<int> UpdateAsync(string exe, string id) => (await RunAsync(exe, AppUpdates.UpdateArgs(id), CancellationToken.None)).Code;

    private static async Task<(int Code, string Text)> RunAsync(string exe, IReadOnlyList<string> args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = Environment.SystemDirectory };
        foreach (var a in args) psi.ArgumentList.Add(a);
        Process p;
        try { p = Process.Start(psi) ?? throw new IOException("WinGet did not start."); }
        catch (Win32Exception e) { throw new IOException("WinGet did not start. Open the Microsoft Store, look for App Installer and update it.", e); }
        using (p)
            try
            {
                var (o, e) = (p.StandardOutput.ReadToEndAsync(ct), p.StandardError.ReadToEndAsync(ct));
                await Task.WhenAll(o, e, p.WaitForExitAsync(ct));
                return (p.ExitCode, o.Result);
            }
            catch (OperationCanceledException) { try { p.Kill(true); } catch (Exception e) when (e is InvalidOperationException or Win32Exception) { } throw; }
    }
}
