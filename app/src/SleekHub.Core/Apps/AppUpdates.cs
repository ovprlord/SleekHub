using System.Text.Json;
using System.Text.RegularExpressions;
using SleekHub.Core.Games;

namespace SleekHub.Core.Apps;

/// <param name="LeftOut">Why SleekHub does not update this one, or null.</param>
public sealed record AppUpdate(string Name, string Id, string Now, string New, string? LeftOut);

/// <summary>Reads what Windows' own package manager, WinGet, says about programs that have a newer version, and decides which of them are left alone.</summary>
public static partial class AppUpdates
{
    /// <summary>Only the public list WinGet comes with. Nothing else is ever asked or installed from.</summary>
    public static IReadOnlyList<string> ListArgs => ["upgrade", "--source", "winget", "--accept-source-agreements", "--disable-interactivity"];
    public static IReadOnlyList<string> ExportArgs(string file) => ["export", "--output", file, "--source", "winget", "--accept-source-agreements", "--disable-interactivity"];
    public static IReadOnlyList<string> UpdateArgs(string id) => IsId(id)
        ? ["upgrade", "--id", id, "--exact", "--source", "winget", "--silent", "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity"]
        : throw new ArgumentException("That is not a program WinGet knows.", nameof(id));

    /// <summary>Also keeps a switch from being read as an id.</summary>
    public static bool IsId(string id) => Id().IsMatch(id) && id.Length <= 128;
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9+_\-]*(\.[A-Za-z0-9+_\-]+)+$")] private static partial Regex Id();
    [GeneratedRegex(@"^-{5,}\s*$")] private static partial Regex Rule();
    [GeneratedRegex(@"\S+")] private static partial Regex Word();

    /// <summary>
    /// WinGet only prints a table, in the language of Windows, and cuts long ids off with "…". The columns start where the words of the heading do.
    /// Cut ids are looked up in the complete list of what is installed.
    /// </summary>
    /// <param name="installed">Full ids, from <see cref="Ids"/>.</param>
    public static IReadOnlyList<AppUpdate> Parse(string text, IReadOnlyCollection<string> installed)
    {
        var list = new List<AppUpdate>();
        // A progress bar before the table is drawn over itself with carriage returns.
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r') is var x && x.LastIndexOf('\r') is >= 0 and var at ? x[(at + 1)..] : x).ToList();
        for (var i = 1; i < lines.Count; i++)
        {
            if (!Rule().IsMatch(lines[i])) continue;
            // Name, Id, Version, Available and, with several sources, Source. In some languages a heading has two words, but never the first three.
            var head = Columns(lines[i - 1]);
            if (head.Count < 4) continue;
            for (i++; i < lines.Count && !string.IsNullOrWhiteSpace(lines[i]); i++)
            {
                if (i + 1 < lines.Count && Rule().IsMatch(lines[i + 1])) break; // the heading of a second table
                var l = Wide(lines[i]);
                if (l.Length <= head[3]) break; // the line that counts them
                string Cell(int n) => Narrow(l[head[n]..(n + 1 < head.Count ? Math.Min(head[n + 1], l.Length) : l.Length)]).Trim();
                var (name, id, now, next) = (Cell(0), Cell(1), Cell(2), Cell(3).Split(' ')[0]);
                if (id.EndsWith('…')) id = installed.Where(x => x.StartsWith(id[..^1], StringComparison.OrdinalIgnoreCase)).ToList() is [var one] ? one : "";
                if (name.Length == 0 || now.Length == 0 || next.Length == 0 || !IsId(id) || list.Any(u => u.Id.Equals(id, StringComparison.OrdinalIgnoreCase))) continue;
                list.Add(new AppUpdate(name.TrimEnd('…').Trim(), id, now, next, WhyNot(id, name)));
            }
        }
        return [.. list.OrderBy(u => u.LeftOut is not null).ThenBy(u => u.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>Where the columns start. Two or more spaces, or a single one before the last columns, stand between headings.</summary>
    private static List<int> Columns(string head) => [.. Word().Matches(Wide(head)).Select(m => m.Index)];
    // Chinese, Japanese and Korean signs take two places in the table. A filler after each keeps the count right.
    private const char Filler = '\u0001';
    private static string Wide(string s) => string.Concat(s.Select(c => c >= 0x1100 && (c <= 0x115f || c is >= (char)0x2e80 and <= (char)0xa4cf or >= (char)0xac00 and <= (char)0xd7a3 or >= (char)0xf900 and <= (char)0xfaff or >= (char)0xfe30 and <= (char)0xfe6f or >= (char)0xff00 and <= (char)0xff60) ? $"{c}{Filler}" : c.ToString()));
    private static string Narrow(string s) => s.Replace(Filler.ToString(), "");

    /// <summary>The ids in the file that "winget export" writes.</summary>
    public static IReadOnlyList<string> Ids(string json)
    {
        var l = new List<string>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("Sources", out var s) && s.ValueKind == JsonValueKind.Array)
                foreach (var p in s.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object && x.TryGetProperty("Packages", out var k) && k.ValueKind == JsonValueKind.Array).SelectMany(x => x.GetProperty("Packages").EnumerateArray()))
                    if (p.Str("PackageIdentifier") is { } id && IsId(id)) l.Add(id);
        }
        catch (JsonException) { }
        return l;
    }

    // ---------- what is left alone ----------

    private static readonly string[] Drivers = ["Nvidia.", "AMD.", "AdvancedMicroDevices.", "Intel.", "Realtek.", "Synaptics.", "Wacom.", "Display.Link", "DisplayLink.", "Wagnardsoft.", "IObit.DriverBooster", "SnappyDriverInstaller", "Lenovo.", "Dell.", "HP.", "Asus.", "Acer.", "MSI.", "Gigabyte.", "ASRock.", "Broadcom.", "Qualcomm.", "VB-Audio."];
    private static readonly string[] Security = ["Malwarebytes.", "Avast.", "AVG.", "Avira.", "Bitdefender.", "ESET.", "Kaspersky.", "McAfee.", "Norton.", "NortonLifeLock.", "Sophos.", "TrendMicro.", "FSecure.", "Webroot.", "Comodo.", "ZoneAlarm.", "CheckPoint.", "Panda", "GDATA.", "SafeNet.", "Microsoft.Defender", "Microsoft.Sysmon", "GlassWire.", "SimpleWall", "Henry++.simplewall", "Safing.Portmaster", "tinywall"];
    private static readonly string[] System = ["Microsoft.Windows", "Microsoft.UI.Xaml", "Microsoft.VCLibs", "Microsoft.AppInstaller", "Microsoft.DesktopAppInstaller", "Microsoft.EdgeWebView2Runtime", "Microsoft.Edge"];

    /// <summary>Drivers, security programs and parts of Windows look after themselves. SleekHub never touches them, and never updates itself this way.</summary>
    public static string? WhyNot(string id, string name)
    {
        bool Is(string[] l) => l.Any(p => id.StartsWith(p, StringComparison.OrdinalIgnoreCase));
        if (id.Contains("SleekHub", StringComparison.OrdinalIgnoreCase)) return "SleekHub updates itself, under Settings.";
        if (Is(Drivers) || DriverName().IsMatch(name) || DriverName().IsMatch(id)) return "It may be a driver or belong to your hardware, so SleekHub leaves it alone.";
        if (Is(Security) || SecurityName().IsMatch(name)) return "Security programs update themselves.";
        return Is(System) ? "Windows keeps this up to date." : null;
    }
    [GeneratedRegex(@"\b(drivers?|chipset|firmware|bios|geforce|radeon|adrenalin)\b", RegexOptions.IgnoreCase)] private static partial Regex DriverName();
    [GeneratedRegex(@"\b(anti-?virus|firewall|antimalware|internet security|total security|endpoint security)\b", RegexOptions.IgnoreCase)] private static partial Regex SecurityName();

    /// <summary>WinGet's answer in plain words. Null is a success.</summary>
    public static string? Failure(int code) => unchecked((uint)code) switch
    {
        0 or 0x8A150109 or 0x8A15010B => null, // the last two are done and want a restart
        0x8A15002B or 0x8A15010D or 0x8A15010E => "There is no newer version than the one you have.",
        0x8A150010 or 0x8A150113 => "There is no version of it that fits this PC.",
        0x8A150011 => "The download was not the file it should be, so it was thrown away.",
        0x8A150060 => "Windows found malware in the download, so nothing was installed.",
        0x8A150008 or 0x8A15006D or 0x8A150107 or 0x8A150040 or 0x8A150045 => "The download did not work. Try again later.",
        0x8A150101 or 0x8A150103 or 0x8A150111 => "The program is open. Close it and try again.",
        0x8A150102 => "Another installation is running. Try again when it is done.",
        0x8A150104 or 0x8A15006B or 0x8A150110 => "It needs another program that could not be installed.",
        0x8A150105 => "The drive is full.",
        0x8A15010A => "Restart your PC first, then try again.",
        0x8A15010C or 0x8A150005 or 0x800704C7 => "You cancelled it.",
        0x8A15003A or 0x8A15010F => "A rule on this PC does not allow it.",
        0x8A150068 => "You told WinGet to keep this version.",
        0x8A150014 or 0x8A150017 => "WinGet no longer finds this program.",
        0x8A150114 => "Its installer cannot update the old version. Uninstall it first, then install the new one.",
        _ => $"Its installer stopped with error {unchecked((uint)code):X}.",
    };
    /// <summary>WinGet also ends with an error when everything is up to date.</summary>
    public static bool NothingNew(int code) => unchecked((uint)code) is 0x8A15002B or 0x8A150014;
    public static bool NeedsRestart(int code) => unchecked((uint)code) is 0x8A150109 or 0x8A15010B;
}
