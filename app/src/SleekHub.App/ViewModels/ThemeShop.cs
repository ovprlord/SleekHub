using System.IO;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SleekHub.App.Services;
using SleekHub.Core;
using SleekHub.Core.Data;
using SleekHub.Platform;

namespace SleekHub.App.ViewModels;

public sealed record ShopTheme(GalleryTheme Theme, string? Picture, Brush Back, Brush Card, Brush Line, Brush Spot, IAsyncRelayCommand Use)
{
    public string Name => Theme.Name;
    public string By => Theme.By.Length > 0 ? $"By {Theme.By}" : "";
    public string Kind => Theme.Dark ? "Dark" : "Light";
}

/// <summary>Themes from SleekHub's own website. A theme is only colours, a font name and a picture, so nothing in one can run.</summary>
public sealed partial class ThemeShopViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "More themes";
    public override string Section => "Settings";
    [ObservableProperty] public partial IReadOnlyList<ShopTheme> Items { get; private set; } = [];
    [ObservableProperty] public partial bool Busy { get; private set; }
    [ObservableProperty] public partial string? Problem { get; private set; }
    public override void Enter() { if (Items.Count == 0) _ = LoadAsync(); }

    [RelayCommand]
    private async Task LoadAsync()
    {
        if (Busy) return;
        (Busy, Problem) = (true, null);
        try { Items = [.. (await ThemeGallery.ListAsync(S.Http, default)).Select(Make)]; }
        catch (Exception e) when (e is IOException or InvalidDataException) { S.Log.Error("Themes", e); Problem = e.Message; }
        finally { Busy = false; }
    }
    private ShopTheme Make(GalleryTheme t)
    {
        var basis = S.Looks.Basis(t.Dark);
        var c = LookColors.Make(new Look { Accent = t.Accent, Tint = t.Tint, TintStrength = t.Strength }, t.Dark, basis);
        Brush K(string k) => ThemeViewModel.B(c.TryGetValue(k, out var x) ? x : basis[k]);
        return new(t, t.Picture ? ThemeGallery.PreviewOf(t.Id) : null, K("Bg"), K("Surface"), K("BorderStrong"), K("Accent"), new AsyncRelayCommand(() => UseAsync(t)));
    }

    private async Task UseAsync(GalleryTheme t)
    {
        if (Busy) return;
        Busy = true;
        try
        {
            var look = await ThemeGallery.FetchAsync(S.Http, t, S.Looks.Folder, default);
            var (before, theme) = (S.Settings.Current.Look, S.Settings.Current.Theme);
            look.Scale = before.Scale;
            S.Settings.Update(s => { s.Look = look; if (s.Theme != AppTheme.Time) s.Theme = look.Mode == "Light" ? AppTheme.Light : AppTheme.Dark; });
            S.Toasts.Show($"{t.Name} is on", null, ToastKind.Success, "Put mine back", () => S.Settings.Update(s => (s.Look, s.Theme) = (before, theme)));
        }
        catch (Exception e) when (SafeIo.IsExpected(e) || e is InvalidDataException) { S.Log.Error("Theme", e); S.Toasts.Error("The theme was not applied", e); }
        finally { Busy = false; }
    }

    [RelayCommand]
    private async Task SendIn()
    {
        if (!await S.Dialogs.ConfirmAsync("Send in your theme?", "Save your theme as a file first. Then your browser opens GitHub, where you put the file into a message. Everybody can see it there, and you need a GitHub account.", "Open GitHub",
            note: "Only send pictures you made yourself or may share.")) return;
        Shell.Actions.Try(() => GameLauncher.OpenUri(ThemeGallery.SendIn + Uri.EscapeDataString("Name of the theme:\nShown as made by:\n\nI made the picture myself or may share it: yes / no\n\nPut the .sleektheme file into a .zip and drop it here.")), "The page did not open");
    }
}
