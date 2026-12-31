using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using SleekHub.Core.Text;

namespace SleekHub.App.Controls;

/// <summary>Text that is shown in the chosen language. Whoever sets or binds <c>Text</c> goes on working with the English one.</summary>
public sealed class Words : TextBlock
{
    private static Phrases? _now;
    private static readonly CultureInfo OfWindows = CultureInfo.CurrentCulture;
    private static readonly CoerceValueCallback? Usual = TextProperty.GetMetadata(typeof(TextBlock)).CoerceValueCallback;

    static Words()
    {
        TextProperty.OverrideMetadata(typeof(Words), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, null,
            (o, v) => { var t = _now is { } n && v is string s ? n.Show(s) : v; if (_check is { } l && v is string e) foreach (var p in l) p.Show(e); return Usual is null ? t : Usual(o, t); }));
        // Names for screen readers are fixed texts on buttons, so they are looked up once, when the button appears.
        EventManager.RegisterClassHandler(typeof(Control), LoadedEvent, new RoutedEventHandler((o, _) =>
        {
            if (_now is { } n && o is Control c && c.ReadLocalValue(AutomationProperties.NameProperty) is string { Length: > 0 } name && n.Show(name) is var to && to != name) AutomationProperties.SetName(c, to);
        }));
    }

    /// <summary>For text that is drawn, or handed to Windows.</summary>
    public static string Say(string s) { if (_check is { } l) foreach (var p in l) p.Show(s); return _now?.Show(s) ?? s; }
    public static string Code => _now?.Code ?? "en";

    private static List<Phrases>? _check;
    /// <summary>For finding forgotten texts: everything shown is looked up in every language, whichever one is on.</summary>
    public static void Check(Action<string, string> missing)
    {
        _check = [.. Phrases.All.Where(l => l.Whole).Select(l => Phrases.Load(l.Code, "en")).OfType<Phrases>()];
        foreach (var p in _check) p.Missing = s => missing(p.Code, s);
    }

    /// <summary>Changes the language of everything on screen. Returns whether it was another one before.</summary>
    public static bool Use(string setting)
    {
        var windows = CultureInfo.CurrentUICulture.Name;
        if (Phrases.Pick(setting, windows) == Code) return false;
        _now = Phrases.Load(setting, windows);
        // Months and days come from Windows, which may speak another language than the one chosen here.
        var culture = _now is null || OfWindows.TwoLetterISOLanguageName == Code ? OfWindows : CultureInfo.GetCultureInfo(Phrases.All.First(l => l.Code == Code).Culture);
        CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = culture;
        return true;
    }

    /// <summary>Looks up all text under an element again.</summary>
    public static void Refresh(DependencyObject o)
    {
        if (o is Words w) w.CoerceValue(TextProperty);
        else if (o is TextBlock t) foreach (var p in t.Inlines.OfType<Part>().ToList()) p.CoerceValue(Run.TextProperty);
        else if (o is HotkeyBox h) h.ShowKeys();
        else if (o is UIElement e and FrameworkElement { DataContext: not null } and (LineChart or MapView or KeyboardView)) e.InvalidateVisual();
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) Refresh(VisualTreeHelper.GetChild(o, i));
    }
}

/// <summary>The same for a piece inside a line.</summary>
public sealed class Part : Run
{
    static Part() => TextProperty.OverrideMetadata(typeof(Part), new FrameworkPropertyMetadata("", null, (_, v) => Words.Say((string?)v ?? "")));
}
