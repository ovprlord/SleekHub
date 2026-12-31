using SleekHub.Core.Data;
using SleekHub.Core.Games;

namespace SleekHub.Core.Tests;

public class MarksTests
{
    [Theory]
    [InlineData("Fabric 1.21.1", "fabric")]
    [InlineData("NeoForge 1.21.1", "neoforge")]
    [InlineData("Forge 1.20.1", "forge")]
    [InlineData("CurseForge, Fabric 1.20.1", "fabric")]
    [InlineData("CurseForge, 1.20.1", "minecraft")]
    [InlineData("quilt-loader-0.2-1.20.1", "quilt")]
    [InlineData(null, "minecraft")]
    public void Finds_the_loader(string? text, string sign) => Assert.Equal(sign, Marks.Loader(text));

    [Theory]
    [InlineData("https://www.netflix.com/browse", "mark:netflix")]
    [InlineData("https://open.spotify.com", "mark:spotify")]
    [InlineData("https://netflix.com.example.org", null)]
    [InlineData("https://notnetflix.com", null)]
    [InlineData("steam://open/games", null)]
    public void Only_the_real_site_gets_its_logo(string address, string? sign) => Assert.Equal(sign, Marks.Site(address));

    [Fact]
    public void An_own_icon_wins()
    {
        Assert.Equal("mark:fabric", new Game { Platform = GamePlatform.Prism, Subtitle = "Fabric 1.21.1" }.Icon);
        Assert.Equal("a.png", new Game { Platform = GamePlatform.Prism, Subtitle = "Fabric 1.21.1", IconPath = "a.png" }.Icon);
        Assert.Null(new Game { Platform = GamePlatform.Steam }.Icon);
        Assert.Equal("mark:netflix", new Pin(1, "Films", new LaunchSpec(LaunchKind.Uri, "https://www.netflix.com"), null).Icon);
    }
}
