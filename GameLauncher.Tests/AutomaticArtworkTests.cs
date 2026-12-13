using GameLauncher.Models;
using GameLauncher.Services;

namespace GameLauncher.Tests;

public sealed class AutomaticArtworkTests
{
    [Theory]
    [InlineData("""{"data":[{"id":11,"name":"Frostpunk 2"},{"id":7,"name":"Frostpunk™"}]}""", 7)]
    [InlineData("""{"data":[{"id":7,"name":"Frostpunk 2"}]}""", null)]
    [InlineData("""{"data":[{"id":7,"name":"Frostpunk"},{"id":8,"name":"Frostpunk"}]}""", null)]
    [InlineData("""{"data":[{"id":7,"name":"Frostpunk"},{"id":7,"name":"Frostpunk"}]}""", 7)]
    public void AutomaticMatchRequiresOneExactGameIdentity(string json, int? expected)
    {
        Assert.Equal(expected, MetadataService.FindUniqueExactAppId(json, "data", "Frostpunk"));
    }

    [Fact]
    public void StoreMatchToleratesTitleSeparatorsButKeepsTheEdition()
    {
        const string results = """
            {"items":[{"id":11,"name":"Call of Duty: Black Ops Cold War"},
                      {"id":22,"name":"Call of Duty: Black Ops Cold War Deluxe Edition"}]}
            """;

        Assert.Equal(11, MetadataService.FindUniqueExactAppId(results, "items", "Call of Duty Black Ops Cold War"));
        Assert.Equal(22, MetadataService.FindUniqueExactAppId(results, "items", "Call of Duty Black Ops Cold War - Deluxe Edition"));
        Assert.Null(MetadataService.FindUniqueExactAppId(results, "items", "Call of Duty Black Ops"));
    }

    [Fact]
    public void AutomaticSearchKeepsAnExistingCoverAndCanUpgradeGeneratedIcons()
    {
        var root = Directory.CreateTempSubdirectory("launcher-cover-test-");
        try
        {
            using var config = new ConfigService(Path.Combine(root.FullName, "config.json"));
            string icons = Path.Combine(root.FullName, "icons");
            var game = new Game
            {
                Id = "gog:1", Name = "Frostpunk", Platform = Constants.Platforms.GOG,
                ImageUrl = Path.Combine(icons, "frostpunk.png")
            };
            Assert.True(AutomaticArtworkService.NeedsArtwork(game, config, icons));

            config.UpdateConfig(value => value.ImageOverrides[game.Id] = Path.Combine(root.FullName, "custom.png"));
            Assert.False(AutomaticArtworkService.NeedsArtwork(game, config, icons));

            game.Id = "manual:1";
            game.IsManual = true;
            game.ImageUrl = Path.Combine(root.FullName, "custom.png");
            Assert.False(AutomaticArtworkService.NeedsArtwork(game, config, icons));

            game.ImageUrl = Path.Combine(icons, "frostpunk.png");
            Assert.True(AutomaticArtworkService.NeedsArtwork(game, config, icons));

            game.Platform = Constants.Platforms.Steam;
            Assert.False(AutomaticArtworkService.NeedsArtwork(game, config, icons));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
