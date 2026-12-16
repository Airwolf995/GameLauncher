using System.IO;
using System.Text.Json;
using GameLauncher.Services.Scanners;

namespace GameLauncher.Tests;

/// <summary>
/// Die Kategorien stammen aus echten .item-Manifesten einer Epic-Installation.
/// </summary>
public sealed class EpicScannerTests
{
    [Fact]
    public async Task ScanWithStatusAsync_MeldetLesefehlerUndBehältSpieleAusAnderenVerzeichnissen()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            string manifest = Path.Combine(directory.FullName, "game.item");
            File.WriteAllText(manifest, """{"DisplayName":"Testspiel","AppName":"test"}""");
            var scanner = new EpicScanner(["Fehler", directory.FullName], null);

            var (games, hasDirectoryErrors) = await scanner.ScanWithStatusAsync(
                CancellationToken.None,
                path => path == directory.FullName ? Directory.GetFiles(path, "*.item") : throw new IOException());

            Assert.True(hasDirectoryErrors);
            Assert.Equal("epic:test", Assert.Single(games).Id);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ScanAsync_ErkenntNeueInstallationenAuchMitAltenManifestenOhneDuplikate(bool includeLegacy)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            string dataPath = directory.CreateSubdirectory("eglv2").FullName;
            string manifests = directory.CreateSubdirectory("Manifests").FullName;
            string installPath = directory.CreateSubdirectory("Spiel").FullName;
            File.WriteAllBytes(Path.Combine(installPath, "Spiel.exe"), []);
            if (includeLegacy)
            {
                File.WriteAllText(Path.Combine(manifests, "overlap.item"),
                    """{"DisplayName":"Alter Name","AppName":"ARTIFACT"}""");
                File.WriteAllText(Path.Combine(manifests, "old.item"),
                    """{"DisplayName":"Altes Spiel","AppName":"old"}""");
                File.WriteAllText(Path.Combine(manifests, "removed.item"),
                    """{"DisplayName":"Entferntes Spiel","AppName":"removed"}""");
            }

            string Entry(string artifactId, bool complete, string appNamespace) => JsonSerializer.Serialize(new
            {
                installationId = artifactId,
                complete,
                dir = installPath,
                platform = "Windows",
                @namespace = appNamespace,
                itemId = "item",
                artifactId,
                launchExecutable = "Spiel.exe"
            });

            File.WriteAllLines(Path.Combine(dataPath, "installations.jsonl"),
                ["""{"version":1,"entries":8}""", Entry("artifact", true, "store"),
                    Entry("artifact", true, "store"), Entry("incomplete", false, "store"),
                    Entry("UE_5.8", true, "ue"), Entry("removed", true, "store"),
                    """{"installationId":"removed","deleted":true}""", Entry("removed", false, "store"),
                    Entry("artifact", false, "store")]);
            string catalog = Directory.CreateDirectory(Path.Combine(dataPath, "cache", "prod")).FullName;
            File.WriteAllText(Path.Combine(catalog, "catalog-cache.json"),
                """{"items":{"item":{"item":{"title":"Neuer Titel"}}}}""");

            var games = await new EpicScanner([manifests], dataPath).ScanAsync();

            Assert.Equal(includeLegacy ? ["epic:artifact", "epic:old"] : new[] { "epic:artifact" },
                games.Select(game => game.Id));
            Assert.Equal("Neuer Titel", games[0].Name);
            Assert.Equal(installPath, games[0].InstallDirectory);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("games", "applications")]
    [InlineData("games")]
    public void IsGameManifest_BehaeltSpiele(params string[] categories)
    {
        Assert.True(IsGameManifest(categories));
    }

    /// <summary>
    /// Engine und Plugins zeigen in MainGameAppName auf dieselbe Engine. Da der
    /// Scanner dieses Feld bevorzugt, bekamen alle drei Eintraege die Id
    /// "epic:UE_5.8" - und teilten sich damit Favoriten und Spielzeit.
    /// </summary>
    [Theory]
    [InlineData("engines/ue5", "engines")]
    [InlineData("plugins/engine", "plugins")]
    [InlineData("engines")]
    [InlineData("plugins")]
    public void IsGameManifest_SortiertEngineUndPluginsAus(params string[] categories)
    {
        Assert.False(IsGameManifest(categories));
    }

    /// <summary>
    /// Ohne Kategorien bleibt der Eintrag erhalten: faellt das Feld in einer
    /// kuenftigen Fassung weg, soll lieber kein Spiel verschwinden.
    /// </summary>
    [Fact]
    public void IsGameManifest_BehaeltManifestOhneKategorien()
    {
        using var document = JsonDocument.Parse("""{"DisplayName":"Spiel","AppName":"abc"}""");

        Assert.True(EpicScanner.IsGameManifest(document.RootElement));
    }

    [Fact]
    public void IsGameManifest_BehaeltManifestMitUnerwartetemKategorienfeld()
    {
        using var document = JsonDocument.Parse("""{"AppCategories":"games"}""");

        Assert.True(EpicScanner.IsGameManifest(document.RootElement));
    }

    /// <summary>
    /// Ein Eintrag, der kein Text ist, darf die Auswertung nicht abbrechen:
    /// die Ausnahme wuerde den ganzen Eintrag in die Fehlerbehandlung des
    /// Scanners schieben und das Spiel damit aus der Bibliothek entfernen.
    /// </summary>
    [Theory]
    [InlineData("""{"AppCategories":[1,2]}""")]
    [InlineData("""{"AppCategories":[{"name":"games"}]}""")]
    [InlineData("""{"AppCategories":[null]}""")]
    public void IsGameManifest_BehaeltManifestMitUnerwartetenKategorieneintraegen(string json)
    {
        using var document = JsonDocument.Parse(json);

        Assert.True(EpicScanner.IsGameManifest(document.RootElement));
    }

    /// <summary>
    /// Auch neben einem unbrauchbaren Eintrag muss die erkennbare Kategorie
    /// weiterhin greifen.
    /// </summary>
    [Fact]
    public void IsGameManifest_ErkenntPluginNebenUnbrauchbaremEintrag()
    {
        using var document = JsonDocument.Parse("""{"AppCategories":[42,"plugins"]}""");

        Assert.False(EpicScanner.IsGameManifest(document.RootElement));
    }

    private static bool IsGameManifest(string[] categories)
    {
        string json = JsonSerializer.Serialize(new { AppCategories = categories });
        using var document = JsonDocument.Parse(json);
        return EpicScanner.IsGameManifest(document.RootElement);
    }
}
