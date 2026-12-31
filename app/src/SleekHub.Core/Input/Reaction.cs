namespace SleekHub.Core.Input;

/// <summary>Works out what a run of reaction times says. The middle one counts, so one slip does not spoil it.</summary>
public static class Reaction
{
    public const int Rounds = 5;
    /// <summary>Nobody sees and presses faster than this, so an earlier click was a guess.</summary>
    public const int Guess = 100;
    public static int Middle(IReadOnlyCollection<int> ms)
    {
        var l = ms.Order().ToList();
        return l.Count == 0 ? 0 : l.Count % 2 == 1 ? l[l.Count / 2] : (l[l.Count / 2 - 1] + l[l.Count / 2]) / 2;
    }
}
