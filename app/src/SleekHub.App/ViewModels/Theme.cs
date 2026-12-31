using System.IO;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using SleekHub.App.Services;
using SleekHub.Core;
using SleekHub.Core.Data;

namespace SleekHub.App.ViewModels;

public sealed record ThemeSwatch(string Name, string Value, Brush? Fill, IRelayCommand Pick);
public sealed record ThemePreset(string Name, AppTheme Theme, string Accent, string Tint, int Strength, Brush Back, Brush Card, Brush Line, Brush Spot, IRelayCommand Use);

/// <summary>One colour to choose: from a few good ones, along the rainbow, or by its code.</summary>
public sealed partial class ColorChoice : ObservableObject
{
    private readonly Func<string> _get;
    private readonly Action<string> _set;
    public string None { get; }
    public IReadOnlyList<ThemeSwatch> Swatches { get; }

    public ColorChoice(string none, (string Name, string Value)[] some, Func<string> get, Action<string> set)
    {
        (None, _get, _set) = (none, get, set);
        Swatches = [new(none, "", null, new RelayCommand(() => Value = "")), .. some.Select(c => new ThemeSwatch(c.Name, c.Value, ThemeViewModel.B(Rgb.Parse(c.Value)!.Value), new RelayCommand(() => Value = c.Value)))];
    }
    public string Value { get => _get(); set { _set(value); Refresh(); } }
    public string Code { get => Value; set { if (string.IsNullOrWhiteSpace(value)) Value = ""; else if (Rgb.Parse(value) is { } c) Value = c.ToString(); else OnPropertyChanged(); } }
    public double Hue { get => Rgb.Parse(Value)?.Hue ?? 0; set { if (Math.Abs(value - Hue) > 0.6) Value = Rgb.FromHue(value).ToString(); } }
    public Brush? Fill => Rgb.Parse(Value) is { } c ? ThemeViewModel.B(c) : null;
    public void Refresh() { OnPropertyChanged(nameof(Value)); OnPropertyChanged(nameof(Code)); OnPropertyChanged(nameof(Hue)); OnPropertyChanged(nameof(Fill)); }
}

public sealed partial class ThemeViewModel : PageViewModel
{
    public override string Title => "Themes";
    public override string Section => "Settings";
    private Look L => S.Settings.Current.Look;
    public IReadOnlyList<ThemePreset> Presets { get; }
    public ColorChoice Accent { get; }
    public ColorChoice Tint { get; }
    public IReadOnlyList<string> Fonts { get; } = [Usual, .. System.Windows.Media.Fonts.SystemFontFamilies.Select(f => f.Source).Where(f => f.Length > 0 && Look.IsFontName(f) && !f.StartsWith("Global", StringComparison.Ordinal)).Order(StringComparer.CurrentCultureIgnoreCase)];
    private const string Usual = "Segoe UI (usual)";
    public static IReadOnlyList<KeyValuePair<string, int>> Scales { get; } = [new("Small", 90), new("Normal", 100), new("Large", 112), new("Very large", 125)];

    internal static Brush B(Rgb c) { var b = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)); b.Freeze(); return b; }

    public ThemeViewModel(ShellViewModel shell) : base(shell)
    {
        ThemePreset P(string name, AppTheme t, string accent, string tint, int strength)
        {
            var basis = S.Looks.Basis(t == AppTheme.Dark);
            var c = LookColors.Make(new Look { Accent = accent, Tint = tint, TintStrength = strength }, t == AppTheme.Dark, basis);
            Brush K(string k) => B(c.TryGetValue(k, out var x) ? x : basis[k]);
            return new(name, t, accent, tint, strength, K("Bg"), K("Surface"), K("BorderStrong"), K("Accent"), new RelayCommand(() => { S.Settings.Update(s => { s.Theme = t; s.Look.GameColors = false; (s.Look.Accent, s.Look.Tint, s.Look.TintStrength) = (accent, tint, strength); }); Refresh(); }));
        }
        Presets =
        [
            P("SleekHub", AppTheme.Dark, "", "", 50), P("Midnight", AppTheme.Dark, "#6EA8FF", "#1D3B8B", 80), P("Violet", AppTheme.Dark, "#B48CFF", "#5B2EA6", 75), P("Ember", AppTheme.Dark, "#FF8A4C", "#8A3A12", 65),
            P("Rose", AppTheme.Dark, "#FF7EA8", "#8C2148", 60), P("Lagoon", AppTheme.Dark, "#3FD6D0", "#0B5C66", 75), P("Graphite", AppTheme.Dark, "#C9CED6", "#6B7280", 60), P("Gold", AppTheme.Dark, "#F2C14E", "#6B5210", 55),
            P("Daylight", AppTheme.Light, "", "", 50), P("Paper", AppTheme.Light, "#A8541A", "#C98A4B", 70), P("Sky", AppTheme.Light, "#1F6FD1", "#5AA0F2", 70), P("Blossom", AppTheme.Light, "#C2336B", "#F08DB4", 70),
        ];
        Accent = new("SleekHub's own", [("Blue", "#4F9BFF"), ("Violet", "#A77BFF"), ("Pink", "#FF6FA5"), ("Red", "#FF6158"), ("Orange", "#FF9142"), ("Yellow", "#F4C542"), ("Lime", "#A6D93B"), ("Teal", "#2FD3C3"), ("White", "#E8ECEA")], () => L.Accent, v => Set(l => l.Accent = v));
        Tint = new("Neutral", [("Blue", "#1D3B8B"), ("Violet", "#5B2EA6"), ("Wine", "#8C2148"), ("Brown", "#8A3A12"), ("Olive", "#5E6B14"), ("Green", "#14693C"), ("Teal", "#0B5C66"), ("Slate", "#4A5B70")], () => L.Tint, v => { Set(l => l.Tint = v); OnPropertyChanged(nameof(HasTint)); });
    }

    private void Set(Action<Look> change) => S.Settings.Update(s => change(s.Look));
    private bool _quiet;
    private void Refresh() { _quiet = true; Accent.Refresh(); Tint.Refresh(); foreach (var p in new[] { nameof(Theme), nameof(ByClock), nameof(GameColors), nameof(OwnColors), nameof(Strength), nameof(HasTint), nameof(Kind), nameof(HasPicture), nameof(ByFile), nameof(Blur), nameof(Cover), nameof(Glass), nameof(Font), nameof(Scale), nameof(Preview), nameof(CoverNote) }) OnPropertyChanged(p); _quiet = false; }

    public override void Enter() { S.Looks.PictureChanged += Shown; Refresh(); }
    public override void Leave() { S.Looks.PictureChanged -= Shown; S.Looks.Tidy(); }
    private void Shown() { OnPropertyChanged(nameof(CoverNote)); OnPropertyChanged(nameof(Preview)); }

    public AppTheme Theme { get => S.Settings.Current.Theme; set { S.Settings.Update(s => s.Theme = value); OnPropertyChanged(); OnPropertyChanged(nameof(ByClock)); } }
    public bool ByClock => Theme == AppTheme.Time;
    public IReadOnlyList<string> Times { get; } = [.. Enumerable.Range(0, 48).Select(i => $"{i / 2:00}:{i % 2 * 30:00}")];
    private static string Clock(int m) => $"{m / 60:00}:{m % 60:00}";
    private static int Minutes(string s) => int.Parse(s[..2], System.Globalization.CultureInfo.InvariantCulture) * 60 + int.Parse(s[3..], System.Globalization.CultureInfo.InvariantCulture);
    public string LightFrom { get => Clock(S.Settings.Current.LightFrom); set { if (value is null || _quiet) return; S.Settings.Update(s => s.LightFrom = Minutes(value)); OnPropertyChanged(); } }
    public string DarkFrom { get => Clock(S.Settings.Current.DarkFrom); set { if (value is null || _quiet) return; S.Settings.Update(s => s.DarkFrom = Minutes(value)); OnPropertyChanged(); } }
    /// <summary>Buttons and backgrounds follow the cover of the game played last.</summary>
    public bool GameColors { get => L.GameColors; set { if (_quiet) return; Set(l => l.GameColors = value); OnPropertyChanged(); OnPropertyChanged(nameof(OwnColors)); } }
    public bool OwnColors => !L.GameColors;
    [RelayCommand] private void More() => Shell.Open(new ThemeShopViewModel(Shell));
    public bool HasTint => L.Tint.Length > 0;
    public double Strength { get => L.TintStrength; set => Set(l => l.TintStrength = (int)value); }
    public string Kind
    {
        get => L.Picture;
        set
        {
            if (_quiet || value == L.Picture) return;
            if (value == "File" && (L.File is null || !File.Exists(Path.Combine(S.Looks.Folder, L.File)))) { Choose(); Refresh(); return; }
            Set(l => l.Picture = value);
            Refresh();
        }
    }
    public bool HasPicture => L.Picture != "None";
    public bool ByFile => L.Picture == "File";
    public double Blur { get => L.Blur; set => Set(l => l.Blur = (int)value); }
    public double Cover { get => L.Cover; set => Set(l => l.Cover = (int)value); }
    public double Glass { get => L.Glass; set => Set(l => l.Glass = (int)value); }
    public ImageSource? Preview => S.Looks.Picture;
    public string? CoverNote => !HasPicture ? null : S.Looks.Problem ?? (S.Looks.Source(L) is null ? "It appears once you have played a game that has a cover." : S.Looks.Cover > L.Cover ? $"Faded to {S.Looks.Cover}% here, so that text stays readable on this picture." : null);
    public string Font { get => L.Font.Length == 0 ? Usual : L.Font; set { if (_quiet || value is null) return; Set(l => l.Font = value == Usual ? "" : value); OnPropertyChanged(); } }
    public int Scale { get => L.Scale; set { if (_quiet) return; Set(l => l.Scale = value); OnPropertyChanged(); } }

    [RelayCommand]
    private void Choose()
    {
        var d = new OpenFileDialog { Title = "Choose a background picture", Filter = "Pictures|*.jpg;*.jpeg;*.png;*.webp;*.bmp;*.heic;*.avif;*.gif;*.tif;*.tiff", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) };
        if (d.ShowDialog() == true) Use(d.FileName);
    }
    public void Use(string file)
    {
        try { var name = S.Looks.Keep(file); Set(l => (l.Picture, l.File) = ("File", name)); }
        catch (Exception e) when (SafeIo.IsExpected(e) || e is InvalidDataException) { S.Toasts.Error("The picture was not used", e); }
        Refresh();
    }
    [RelayCommand]
    private async Task ColorsFromPicture()
    {
        if (S.Looks.Source(L) is not { } f) return;
        if (await Task.Run(() => Looks.AccentOf(f)) is not { } c) { S.Toasts.Show("This picture has no strong colour", "Pick one yourself below."); return; }
        Set(l => (l.Accent, l.Tint, l.TintStrength) = (c.ToString(), c.ToString(), 45));
        Refresh();
    }
    [RelayCommand]
    private void Export()
    {
        var d = new SaveFileDialog { Title = "Save this theme", Filter = "SleekHub theme|*" + LookFile.Extension, FileName = "My theme" + LookFile.Extension };
        if (d.ShowDialog() != true) return;
        try { LookFile.Save(d.FileName, L, L.File is { } f ? Path.Combine(S.Looks.Folder, f) : null, S.Looks.Dark ? "Dark" : "Light"); S.Toasts.Show("Theme saved", "Send the file to a friend. It holds your colours and your picture.", ToastKind.Success); }
        catch (Exception e) when (SafeIo.IsExpected(e)) { S.Toasts.Error("The theme was not saved", e); }
    }
    [RelayCommand]
    private void Import()
    {
        var d = new OpenFileDialog { Title = "Open a theme", Filter = "SleekHub theme|*" + LookFile.Extension };
        if (d.ShowDialog() == true) Open(d.FileName);
    }
    public void Open(string file)
    {
        try { var l = LookFile.Open(file, S.Looks.Folder); S.Settings.Update(s => { s.Look = l; if (l.Mode is { } m && s.Theme != AppTheme.Time) s.Theme = m == "Light" ? AppTheme.Light : AppTheme.Dark; }); S.Toasts.Show("Theme applied", null, ToastKind.Success); }
        catch (Exception e) when (SafeIo.IsExpected(e) || e is InvalidDataException) { S.Toasts.Error("The theme was not opened", e); }
        Refresh();
    }
    [RelayCommand]
    private async Task Reset()
    {
        if (!await S.Dialogs.ConfirmAsync("Go back to the plain look?", "Your colours, picture and font are taken away. Save the theme first if you want it back later.", "Go back")) return;
        S.Settings.Update(s => (s.Look, s.Theme) = (new Look(), AppTheme.Dark));
        Refresh();
    }
}
