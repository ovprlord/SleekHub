using System.Text.RegularExpressions;
using SleekHub.Core.Monitoring;

namespace SleekHub.Core.Games;

/// <summary>Something that arrived, left or changed on this PC.</summary>
public sealed record WorseFact(DateTime AtUtc, PcKind Kind, string Name, string Text, bool Gone);
/// <summary>An update of mods in one installation.</summary>
public sealed record WorseMods(DateTime AtUtc, IReadOnlyList<string> Names);

public sealed record WorseInput
{
    public IReadOnlyList<WorseFact> Facts { get; init; } = [];
    public IReadOnlyList<WorseMods> Updated { get; init; } = [];
    /// <summary>Mod files that were put into the folder by hand or installed.</summary>
    public IReadOnlyList<(DateTime AtUtc, string Name)> Added { get; init; } = [];
    /// <summary>When the game's own files changed last.</summary>
    public DateTime? GameUpdated { get; init; }
    public bool Minecraft { get; init; }
}
public enum WorseFix { None, UndoMods, Mods, News, Startup, Apps }
/// <param name="Weight">2 is a likely reason, 1 a possible one, 0 rarely matters.</param>
public sealed record WorseReason(DateTime AtUtc, int Weight, string Title, string Text, WorseFix Fix = WorseFix.None);

/// <summary>Puts what changed since a game last ran well in the order in which it is worth looking at. It can only say what came first, not what is to blame.</summary>
public static partial class WorseCheck
{
    /// <summary>Programs that draw over games, record them, look into them, or work all the time.</summary>
    [GeneratedRegex(@"\b(overlay|afterburner|rivatuner|rtss|riva|obs studio|streamlabs|medal|outplayed|overwolf|discord|xsplit|bandicam|fraps|shadowplay|nvidia app|geforce experience|adrenalin|razer|synapse|cortex|icue|armoury crate|aura|msi center|dragon center|gaming center|signalrgb|openrgb|logitech g|steelseries|nahimic|sonic studio|voicemod|voicemeeter|wallpaper engine|rainmeter|lively|avast|avg|norton|mcafee|bitdefender|kaspersky|eset|malwarebytes|avira|sophos|vpn|nordvpn|expressvpn|onedrive|dropbox|google drive|docker|vmware|virtualbox|hyper-v|vanguard|faceit)\b", RegexOptions.IgnoreCase)] private static partial Regex Busy();
    [GeneratedRegex(@"Security Intelligence|Definition|KB2267602|Malicious Software Removal|Antimalware Platform", RegexOptions.IgnoreCase)] private static partial Regex Routine();

    /// <param name="goodDay">The last day, by the clock on the wall, on which it ran well. What came on that day counts as well.</param>
    public static IReadOnlyList<WorseReason> Explain(WorseInput i, DateTime goodDay)
    {
        bool In(DateTime utc) => utc.ToLocalTime().Date >= goodDay.Date;
        var l = new List<WorseReason>();
        foreach (var u in i.Updated.Where(u => In(u.AtUtc) && u.Names.Count > 0)) l.Add(new(u.AtUtc, 2, u.Names.Count == 1 ? $"{u.Names[0]} was updated" : $"{u.Names.Count} mods were updated", $"{List(u.Names)}. A new version of a mod can cost speed, and it is quick to undo.", WorseFix.UndoMods));
        foreach (var g in i.Added.Where(a => In(a.AtUtc)).GroupBy(a => a.AtUtc.ToLocalTime().Date))
            l.Add(new(g.Max(a => a.AtUtc), g.Count() >= 5 ? 2 : 1, g.Count() == 1 ? $"{g.First().Name} was added" : $"{g.Count()} mods were added", $"{List([.. g.Select(a => a.Name)])}. Turn them off for a try.", WorseFix.Mods));
        if (i.GameUpdated is { } at && In(at) && !i.Minecraft) l.Add(new(at, 2, "The game was updated", "Updates can be heavier, and they often reset the graphics settings. Look at those first. The notes of the update may say more.", WorseFix.News));
        foreach (var f in i.Facts.Where(f => In(f.AtUtc)))
            switch (f.Kind)
            {
                case PcKind.Driver: l.Add(new(f.AtUtc, 2, "The graphics driver changed", $"{f.Name}. {Dot(f.Text)} The first start after that can stutter, which passes. If it stays, the maker of your graphics card offers older versions. SleekHub does not touch drivers.")); break;
                case PcKind.Startup when !f.Gone: l.Add(new(f.AtUtc, 1, f.Name, $"{Dot(f.Text)} Programs that start with Windows keep running while you play.", WorseFix.Startup)); break;
                case PcKind.Windows when !Routine().IsMatch(f.Name): l.Add(new(f.AtUtc, 1, f.Name, $"{Dot(f.Text)} After a big update Windows has work to do in the background for a day or two.")); break;
                case PcKind.Program or PcKind.StoreApp when !f.Gone:
                    var busy = Busy().IsMatch(f.Name);
                    l.Add(new(f.AtUtc, busy ? 1 : 0, f.Name, busy ? $"{Dot(f.Text)} It is the kind of program that works while you play. Close it for a try." : f.Text, busy ? WorseFix.Apps : WorseFix.None));
                    break;
            }
        return [.. l.OrderByDescending(r => r.Weight).ThenByDescending(r => r.AtUtc)];
    }
    private static string Dot(string s) => s.TrimEnd('.') + ".";
    private static string List(IReadOnlyList<string> names) => names.Count <= 6 ? string.Join(", ", names) : string.Join(", ", names.Take(5)) + $" and {names.Count - 5} more";

    /// <summary>The newest pair of FPS tests between which a game clearly lost speed.</summary>
    public static (FpsTest Good, FpsTest Bad)? Drop(IEnumerable<FpsTest> tests)
    {
        var l = tests.OrderBy(t => t.AtUtc).ToList();
        for (var i = l.Count - 1; i > 0; i--) if (l[i].Average < l[i - 1].Average && !FpsTest.Same(l[i].Average, l[i - 1].Average)) return (l[i - 1], l[i]);
        return null;
    }
}
