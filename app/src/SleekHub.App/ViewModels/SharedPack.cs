using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using SleekHub.App.Services;
using SleekHub.Core;
using SleekHub.Core.Minecraft;
using SleekHub.Core.Mods;

namespace SleekHub.App.ViewModels;

/// <summary>One keeps a mod list in a place friends can reach, the others follow its link.</summary>
public sealed partial class SharedPackViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Shared modpack";
    public override string Section { get; } = shell.Page?.Section ?? "Tools";
    [ObservableProperty] public partial IReadOnlyList<MatchInstall> Packs { get; private set; } = [];
    [ObservableProperty] public partial MatchInstall? Pack { get; set; }
    [ObservableProperty] public partial string? Nothing { get; private set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Ready))] public partial string? Busy { get; private set; }
    public bool Ready => Busy is null && Pack is not null;
    [ObservableProperty] public partial string Url { get; set; } = "";
    private PackLink? _link;
    public string? File => _link?.File;
    public bool Sharing => File is not null;
    public string? Following => _link?.Url;
    public bool Follows => Following is not null;
    public bool IsNew => _link is { Url: not null, Told: { } t } && t != _link.Seen;
    public string? Problem => _link?.Problem;
    public string FollowText => _link switch
    {
        null or { Url: null } => "", { CheckedUtc: null } => "Not looked at yet", _ when IsNew => "Your friend's list has changed", _ => $"Nothing new. Looked {Format.Ago(_link.CheckedUtc!.Value)}, and again every six hours.",
    };

    public override void Enter() { if (Packs.Count == 0) _ = LoadAsync(); else Refresh(); }
    private async Task LoadAsync()
    {
        Packs = await Task.Run(() => PackHealthViewModel.Find(S));
        Nothing = Packs.Count == 0 ? "No Minecraft installation with a mod loader was found on this PC." : null;
        var linked = S.PackLinks.All();
        Pack = Packs.FirstOrDefault(p => linked.Any(l => l.GameDir.Equals(p.Target.GameDir, StringComparison.OrdinalIgnoreCase))) ?? Packs.FirstOrDefault();
    }
    partial void OnPackChanged(MatchInstall? value) { Url = ""; Refresh(); }
    private void Refresh() { _link = Pack is { } p ? S.PackLinks.Get(p.Target.GameDir) : null; OnPropertyChanged(string.Empty); }
    private PackLink Link => _link ?? new(Pack!.Target.GameDir, Pack.Game.Title, null, null, null, null, null, null);

    private async Task WorkAsync(string busy, Func<Task> work)
    {
        if (!Ready) return;
        Busy = busy;
        try { await work(); }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is ModException or InvalidDataException || SafeIo.IsExpected(e)) { S.Log.Error("Shared modpack", e); S.Toasts.Error("That did not work", e); }
        finally { Busy = null; }
        Refresh();
    }

    [RelayCommand]
    private async Task Share()
    {
        if (!Ready) return;
        var d = new SaveFileDialog { Title = "Where should SleekHub keep the list?", Filter = "SleekHub mod list|*" + PackMatch.Extension, FileName = string.Concat(Pack!.Game.Title.Split(Path.GetInvalidFileNameChars())) + PackMatch.Extension };
        if (d.ShowDialog() != true) return;
        await WorkAsync("Looking up your mods…", async () =>
        {
            S.PackLinks.Save(Link with { File = d.FileName, Problem = null });
            await S.PackSync.RunAsync(Pack.Target.GameDir, default);
            if (S.PackLinks.Get(Pack.Target.GameDir) is { Problem: null }) S.Toasts.Show("The list is saved", "SleekHub writes it again whenever your mods change. Give friends a link to the file.", ToastKind.Success);
        });
    }
    [RelayCommand] private void StopSharing() { if (_link is { } l) S.PackLinks.Save(l with { File = null }); Refresh(); }
    [RelayCommand] private void ShowFile() { if (File is { } f) Shell.Actions.Try(() => Platform.Shell.ShowInExplorer(f), "The folder did not open"); }

    [RelayCommand]
    private async Task Follow()
    {
        if (!Ready || Url.Trim().Length == 0) return;
        if (PackLinks.Direct(Url) is not { } url) { S.Toasts.Show("That is not a link SleekHub can use", "It has to start with https:// and lead to the list your friend shares.", ToastKind.Error); return; }
        await WorkAsync("Reading your friend's list…", async () =>
        {
            var list = await PackLinks.FetchAsync(S.Http, url, default);
            S.PackLinks.Save(Link with { Url = url, Seen = null, Told = PackLinks.State(list), CheckedUtc = DateTime.UtcNow, Problem = null });
            Url = "";
            S.Toasts.Show("Got it", $"{Format.Count(list.Mods.Count, "mod")} in {list.Name}. Press See what is different to compare.", ToastKind.Success);
        });
    }
    [RelayCommand] private void Unfollow() { if (_link is { } l) S.PackLinks.Save(l with { Url = null, Seen = null, Told = null, CheckedUtc = null, Problem = null }); Refresh(); }
    [RelayCommand] private Task Look() => WorkAsync("Reading your friend's list…", () => S.PackSync.RunAsync(Pack!.Target.GameDir, default));
    [RelayCommand]
    private Task Compare() => WorkAsync("Reading your friend's list…", async () =>
    {
        var list = await PackLinks.FetchAsync(S.Http, Following!, default);
        var state = PackLinks.State(list);
        S.PackLinks.Save(Link with { Seen = state, Told = state, CheckedUtc = DateTime.UtcNow, Problem = null });
        Shell.Open(new MatchPackViewModel(Shell, Pack!.Target.GameDir, list));
    });
}
