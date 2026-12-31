using System.Diagnostics.Eventing.Reader;
using SleekHub.Core.Games;

namespace SleekHub.App.Services;

/// <summary>Reads what Windows itself writes down when a program crashes. Reading it needs no special rights and changes nothing.</summary>
public static class WindowsCrashes
{
    public static IReadOnlyList<CrashEvent> Since(TimeSpan back, int most = 400)
    {
        var q = $"*[System[(EventID=1000 or EventID=1002) and Provider[@Name='Application Error' or @Name='Application Hang'] and TimeCreated[timediff(@SystemTime) <= {(long)back.TotalMilliseconds}]]]";
        var l = new List<CrashEvent>();
        try
        {
            using var r = new EventLogReader(new EventLogQuery("Application", PathType.LogName, q) { ReverseDirection = true });
            while (l.Count < most && r.ReadEvent() is { } e)
                using (e)
                {
                    if (e.TimeCreated is not { } at) continue;
                    IReadOnlyList<string> v = [.. e.Properties.Select(p => p.Value?.ToString() ?? "")];
                    if ((e.Id == 1000 ? CrashNotes.FromError(at.ToUniversalTime(), v) : CrashNotes.FromHang(at.ToUniversalTime(), v)) is { } c) l.Add(c);
                }
        }
        catch (Exception e) when (e is EventLogException or UnauthorizedAccessException or InvalidOperationException) { throw new System.IO.IOException("Windows did not let SleekHub read its list of crashes.", e); }
        return l;
    }
}
