namespace SleekHub.Core.Minecraft;

/// <summary>The sums players keep looking up. All are the rules of the game itself, the same since 1.8.</summary>
public static class Sums
{
    /// <summary>One block in the Nether is eight in the Overworld. Rounded down, as the game does it, also below zero.</summary>
    public static int ToNether(int overworld) => (int)Math.Floor(overworld / 8.0);
    public static long ToOverworld(int nether) => nether * 8L;

    public static (long Boxes, long Stacks, int Left) Stacks(long items, int size)
    {
        var stacks = items / size;
        return (stacks / 27, stacks % 27, (int)(items % size));
    }

    /// <summary>All experience points from level 0 up to a level.</summary>
    public static long Points(int level) => level switch
    {
        <= 0 => 0,
        <= 16 => (long)level * level + 6 * level,
        <= 31 => (long)(2.5 * level * level - 40.5 * level + 360),
        _ => (long)(4.5 * level * level - 162.5 * level + 2220),
    };

    /// <summary>Items one piece of fuel smelts.</summary>
    public static IReadOnlyList<(string Name, double Items)> Fuels { get; } =
        [("Coal or charcoal", 8), ("Block of coal", 80), ("Lava bucket", 100), ("Dried kelp block", 20), ("Blaze rod", 12), ("Planks or logs", 1.5)];
    public static long Fuel(long items, double each) => (long)Math.Ceiling(items / each);

    /// <summary>Blocks for a full beacon pyramid of 1 to 4 layers.</summary>
    public static int Beacon(int layers) => Enumerable.Range(1, Math.Clamp(layers, 0, 4)).Sum(l => (2 * l + 1) * (2 * l + 1));
}
