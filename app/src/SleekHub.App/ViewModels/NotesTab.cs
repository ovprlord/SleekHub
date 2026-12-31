using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SleekHub.App.Services;
using SleekHub.Core.Games;

namespace SleekHub.App.ViewModels;

public sealed partial class GameNoteItem(GameNote n, NotesViewModel owner) : ObservableObject
{
    public GameNote Note { get; private set; } = n;
    public bool Done { get => Note.Done; set { if (value == Note.Done) return; Save(Note with { Done = value }); OnPropertyChanged(); } }
    public string Title { get => Note.Title; set { if (value.Trim().Length == 0 || value == Note.Title) { OnPropertyChanged(); return; } Save(Note with { Title = value.Trim() }); OnPropertyChanged(); } }
    public string Text { get => Note.Text; set { if (value == Note.Text) return; Save(Note with { Text = value }); OnPropertyChanged(); OnPropertyChanged(nameof(Nether)); } }
    /// <summary>Where the same place is in the Nether.</summary>
    public string? Nether => owner.IsMinecraft && GameNotes.Place(Note.Text) is var (x, _, z) ? $"{Math.Floor(x / 8.0):0} / {Math.Floor(z / 8.0):0} in the Nether" : null;
    private void Save(GameNote n) { Note = n; owner.Save(n); }
    [RelayCommand] private void Copy() => owner.Copy(Note.Text);
    [RelayCommand] private void Remove() => owner.Remove(this);
}

/// <summary>To do, places and notes for one game. Typing is saved when the box is left.</summary>
public sealed partial class NotesViewModel(ShellViewModel shell, Game game) : ObservableObject
{
    private AppServices S => shell.S;
    public bool IsMinecraft => game.Platform is GamePlatform.Prism or GamePlatform.Minecraft;
    [ObservableProperty] public partial IReadOnlyList<GameNoteItem> Todos { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<GameNoteItem> Places { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<GameNoteItem> Notes { get; private set; } = [];
    [ObservableProperty] public partial string NewTodo { get; set; } = "";
    [ObservableProperty] public partial string NewPlace { get; set; } = "";
    [ObservableProperty] public partial string NewWhere { get; set; } = "";

    public void Load()
    {
        var l = S.Notes.Of(game.Id);
        IReadOnlyList<GameNoteItem> Of(NoteKind k) => [.. l.Where(n => n.Kind == k).Select(n => new GameNoteItem(n, this))];
        (Todos, Places, Notes) = (Of(NoteKind.Todo), Of(NoteKind.Place), Of(NoteKind.Note));
    }
    private void Add(NoteKind k, string title, string text) { S.Notes.Add(game.Id, k, title, text, DateTime.UtcNow); Load(); }
    [RelayCommand] private void AddTodo() { if (NewTodo.Trim() is not { Length: > 0 } t) return; NewTodo = ""; Add(NoteKind.Todo, t, ""); }
    [RelayCommand]
    private void AddPlace()
    {
        if (NewWhere.Trim().Length + NewPlace.Trim().Length == 0) return;
        var (t, w) = (NewPlace.Trim(), NewWhere.Trim());
        (NewPlace, NewWhere) = ("", "");
        Add(NoteKind.Place, t.Length > 0 ? t : "Place", w);
    }
    [RelayCommand] private void AddNote() => Add(NoteKind.Note, "New note", "");
    public void Save(GameNote n) => S.Notes.Save(n);
    public void Copy(string text) => shell.Actions.Try(() => { System.Windows.Clipboard.SetText(text); S.Toasts.Show("Copied", null, ToastKind.Success); }, "Nothing was copied");
    public void Remove(GameNoteItem i)
    {
        S.Notes.Remove(i.Note.Id);
        Load();
        S.Toasts.Show("Note deleted", null, ToastKind.Info, "Undo", () => { var n = S.Notes.Add(game.Id, i.Note.Kind, i.Note.Title, i.Note.Text, i.Note.AddedUtc); if (i.Note.Done) S.Notes.Save(n with { Done = true }); Load(); });
    }
}
