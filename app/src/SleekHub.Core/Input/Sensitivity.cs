namespace SleekHub.Core.Input;

/// <param name="Yaw">Degrees the view turns for one step of the mouse at sensitivity 1.</param>
/// <param name="Decimals">How exactly the game lets it be typed in.</param>
public sealed record AimGame(string Name, double Yaw, int Decimals);

/// <summary>The same hand movement turns the same way in every game when DPI × sensitivity × yaw is the same.</summary>
public static class Sensitivity
{
    public static IReadOnlyList<AimGame> Games { get; } =
    [
        new("Counter-Strike 2", 0.022, 3), new("VALORANT", 0.07, 3), new("Apex Legends", 0.022, 2), new("Overwatch 2", 0.0066, 2), new("Call of Duty", 0.0066, 2), new("Fortnite", 0.005555, 1),
        new("Team Fortress 2", 0.022, 3), new("Left 4 Dead 2", 0.022, 3), new("Garry's Mod", 0.022, 3), new("Quake Champions", 0.022, 3), new("Destiny 2", 0.0066, 0), new("Marvel Rivals", 0.0175, 2),
    ];
    /// <summary>How far the mouse moves for one full turn, in centimetres.</summary>
    public static double Turn(AimGame g, double sens, double dpi) => 360 / (dpi * sens * g.Yaw) * 2.54;
    public static double Convert(AimGame from, double sens, double dpi, AimGame to, double toDpi) => sens * from.Yaw * dpi / (to.Yaw * toDpi);
    public static bool Sensible(double sens, double dpi) => sens is > 0 and <= 1000 && dpi is >= 50 and <= 64000;
}
