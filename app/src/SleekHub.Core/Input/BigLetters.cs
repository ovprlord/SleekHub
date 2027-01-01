namespace SleekHub.Core.Input;

/// <summary>Jumps through a list in order of names, a first letter at a time.</summary>
public static class BigLetters
{
    public static char Of(string s) { foreach (var c in s) if (char.IsLetterOrDigit(c)) return char.IsDigit(c) ? '#' : char.ToUpperInvariant(c.ToString().Normalize(System.Text.NormalizationForm.FormD)[0]); return '#'; }

    /// <summary>The first title of the next letter. Backwards, the start of this letter first and then the one before.</summary>
    public static int Jump(IReadOnlyList<string> titles, int at, int way)
    {
        if (titles.Count == 0) return 0;
        var now = Of(titles[at]);
        if (way > 0) { for (var i = at + 1; i < titles.Count; i++) if (Of(titles[i]) != now) return i; return titles.Count - 1; }
        if (at > 0 && Of(titles[at - 1]) != now) { at--; now = Of(titles[at]); }
        while (at > 0 && Of(titles[at - 1]) == now) at--;
        return at;
    }
}
