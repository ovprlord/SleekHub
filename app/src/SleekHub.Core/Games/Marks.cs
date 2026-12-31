namespace SleekHub.Core.Games;

/// <summary>Names of the signs the app draws itself: launchers, mod loaders and well-known websites. "mark:steam" stands where a picture's path would.</summary>
public static class Marks
{
    public const string Prefix = "mark:";
    public static bool Is(string? s) => s is not null && s.StartsWith(Prefix, StringComparison.Ordinal);

    public static string? Name(GamePlatform p) => p switch
    {
        GamePlatform.Steam => "steam", GamePlatform.Epic => "epic", GamePlatform.Gog => "gog", GamePlatform.Ea => "ea", GamePlatform.Ubisoft => "ubisoft", GamePlatform.BattleNet => "battlenet",
        GamePlatform.Riot => "riot", GamePlatform.Rockstar => "rockstar", GamePlatform.Itch => "itch", GamePlatform.Roblox => "roblox", GamePlatform.Prism => "prism", GamePlatform.Minecraft => "minecraft", _ => null,
    };

    /// <summary>The mod loader named in a text such as "CurseForge, Fabric 1.21.1".</summary>
    public static string Loader(string? text)
    {
        var t = (text ?? "").Replace("CurseForge", "", StringComparison.OrdinalIgnoreCase).ToLowerInvariant();
        return t.Contains("neoforge") ? "neoforge" : t.Contains("forge") ? "forge" : t.Contains("fabric") ? "fabric" : t.Contains("quilt") ? "quilt" : "minecraft";
    }

    private static readonly (string Host, string Name)[] Sites =
    [
        ("netflix.com", "netflix"), ("crunchyroll.com", "crunchyroll"), ("youtube.com", "youtube"), ("youtu.be", "youtube"), ("twitch.tv", "twitch"), ("spotify.com", "spotify"), ("discord.com", "discord"), ("reddit.com", "reddit"),
        ("github.com", "github"), ("kick.com", "kick"), ("hbomax.com", "hbomax"), ("plex.tv", "plex"), ("steampowered.com", "steam"), ("steamcommunity.com", "steam"), ("epicgames.com", "epic"), ("gog.com", "gog"), ("itch.io", "itch"),
        ("roblox.com", "roblox"), ("modrinth.com", "modrinth"), ("curseforge.com", "curseforge"), ("minecraft.net", "minecraft"), ("fabricmc.net", "fabric"), ("quiltmc.org", "quilt"), ("neoforged.net", "neoforge"), ("minecraftforge.net", "forge"), ("prismlauncher.org", "prism"),
    ];
    /// <summary>Only the site itself or a part of it: "netflix.com.example.org" is somebody else.</summary>
    public static string? Site(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var u) && Sites.FirstOrDefault(s => u.Host.Equals(s.Host, StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith("." + s.Host, StringComparison.OrdinalIgnoreCase)).Name is { } n ? Prefix + n : null;
}
