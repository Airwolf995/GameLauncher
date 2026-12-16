using System.Security.Cryptography;
using System.Text;
using GameLauncher.Models;
using GameLauncher.Services;

namespace GameLauncher.Tests;

public sealed class AutomaticArtworkTests
{
    [Theory]
    [InlineData(true, "https://example.test/updated.png")]
    [InlineData(true, null)]
    [InlineData(false, "https://example.test/updated.png")]
    public async Task UpgradeUsesExistingBannerUntilNewSearchWritesItsResult(bool hadBanner, string? newBanner)
    {
        var root = Directory.CreateTempSubdirectory("launcher-cover-upgrade-");
        try
        {
            var game = new Game { Id = "ea_1011164", Name = "Die Sims 4", ArtworkTitleAlias = "The Sims 4" };
            const string oldBanner = "https://example.test/old.png";
            string oldHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("ea_1011164\nDie Sims 4\nTrue")));
            string oldPath = Path.Combine(root.FullName, oldHash + ".json");
            string oldEntry = System.Text.Json.JsonSerializer.Serialize(
                new AutomaticArtworkService.Match(hadBanner ? oldBanner : null, DateTime.UtcNow));
            await File.WriteAllTextAsync(oldPath, oldEntry);

            var lookup = new AutomaticArtworkService.MatchLookup();
            var fallback = await lookup.ReadForGameAsync(root.FullName, game, hasApiKey: true, default);
            Assert.Equal(hadBanner ? new AutomaticArtworkService.Match(oldBanner, DateTime.MinValue) : null, fallback);
            Assert.Single(root.GetFiles());

            var updated = new AutomaticArtworkService.Match(newBanner, DateTime.UtcNow);
            await lookup.SaveAsync(updated, default);

            Assert.Equal(updated, await new AutomaticArtworkService.MatchLookup()
                .ReadForGameAsync(root.FullName, game, hasApiKey: true, default));
            Assert.Equal(oldEntry, await File.ReadAllTextAsync(oldPath));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StartupAndRefreshReuseTheSameMatchUntilItIsUpdated(bool fileExists)
    {
        var root = Directory.CreateTempSubdirectory("launcher-match-test-");
        try
        {
            string path = Path.Combine(root.FullName, "cover.json");
            const string original = "https://example.test/first.png";
            if (fileExists)
            {
                await File.WriteAllTextAsync(path, $$"""{"Url":"{{original}}","CheckedAtUtc":"2026-01-01T00:00:00Z"}""");
            }

            var lookup = new AutomaticArtworkService.MatchLookup();
            Assert.Equal(fileExists ? original : null, (await lookup.ReadAsync(path, default))?.Url);
            const string replacement = "https://example.test/replacement.png";
            await File.WriteAllTextAsync(path, $$"""{"Url":"{{replacement}}","CheckedAtUtc":"2026-01-01T00:00:00Z"}""");
            Assert.Equal(fileExists ? original : null, (await lookup.ReadAsync(path, default))?.Url);

            var updated = new AutomaticArtworkService.Match(replacement, DateTime.UtcNow);
            await lookup.SaveAsync(updated, default);
            Assert.Equal(updated, await lookup.ReadAsync(path, default));
            Assert.Equal(updated, await new AutomaticArtworkService.MatchLookup().ReadAsync(path, default));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void AutomaticBannerDoesNotReplacePersistedArtwork()
    {
        var game = new Game { Name = "Frostpunk", ImageUrl = "https://example.test/original.png" };
        game.AutomaticImageUrl = "https://example.test/automatic.png";

        string json = System.Text.Json.JsonSerializer.Serialize(game);
        Assert.Contains("original.png", json);
        Assert.DoesNotContain("automatic.png", json);

        game.ImageUrl = "https://example.test/selected.png";
        Assert.Empty(game.AutomaticImageUrl);
    }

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

    [Theory]
    [InlineData(Constants.Platforms.Xbox, "xbox_123", "Minecraft for Windows", null, "game/5269174", "Minecraft: Bedrock Edition")]
    [InlineData(Constants.Platforms.Xbox, "xbox_456", "Minecraft: Java Edition", null, null, "Minecraft: Java Edition")]
    [InlineData(Constants.Platforms.Xbox, "xbox_789", "SnowRunner - Windows10", null, null, "SnowRunner")]
    [InlineData(Constants.Platforms.EAApp, "ea_1011164", "Die Sims 4", "The Sims 4", "origin/1011164", "The Sims 4")]
    [InlineData(Constants.Platforms.Epic, "epic:TestArtifact", "Testspiel", null, "egs/TestArtifact", "Testspiel")]
    [InlineData(Constants.Platforms.UbisoftConnect, "ubi_16232", "Anno 1404", null, "uplay/16232", "Anno 1404")]
    [InlineData(Constants.Platforms.BattleNet, "bnet_zeus", "Black Ops Cold War", null, "bnet/zeus", "Black Ops Cold War")]
    [InlineData(Constants.Platforms.GOG, "gog_123", "Frostpunk", null, null, "Frostpunk")]
    public void AutomaticLookupUsesSupportedIdsAndKeepsEditionsDistinct(
        string platform, string id, string name, string? alias, string? expectedPath, string expectedTitle)
    {
        var (gridPath, titles) = MetadataService.GetAutomaticArtworkLookup(new Game
        {
            Platform = platform, Id = id, Name = name, ArtworkTitleAlias = alias
        });

        Assert.Equal(expectedPath, gridPath);
        Assert.Equal(expectedTitle, titles[0]);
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
