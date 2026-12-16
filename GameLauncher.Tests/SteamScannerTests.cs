using GameLauncher.Services.Scanners;

namespace GameLauncher.Tests;

public sealed class SteamScannerTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ScanAsync_ZeigtSpielMitVorhandenemInstallationsordner(bool installDirectoryExists)
    {
        var library = Directory.CreateTempSubdirectory("steam-scanner-");
        try
        {
            const string appId = "87654321";
            const string installDirectory = "Testspiel";
            await File.WriteAllTextAsync(Path.Combine(library.FullName, $"appmanifest_{appId}.acf"), $$"""
                "AppState"
                {
                    "appid" "{{appId}}"
                    "name" "Testspiel"
                    "StateFlags" "4"
                    "installdir" "{{installDirectory}}"
                }
                """);

            if (installDirectoryExists)
                Directory.CreateDirectory(Path.Combine(library.FullName, "common", installDirectory));

            var games = await new SteamScanner([library.FullName]).ScanAsync();

            if (installDirectoryExists)
                Assert.Equal($"steam:{appId}", Assert.Single(games).Id);
            else
                Assert.Empty(games);
        }
        finally
        {
            library.Delete(recursive: true);
        }
    }

    [Fact]
    public void TryReadManifestValue_LiestMaskierteAnführungszeichenVollständig()
    {
        const string manifest = "\"AppState\"\n{\n  \"name\" \"Spiel mit \\\"Zitat\\\"\"\n}";

        string? name = SteamScanner.TryReadManifestValue(manifest, "name");

        Assert.Equal("Spiel mit \"Zitat\"", name);
    }

    [Fact]
    public void TryReadManifestValue_LiestDoppeltePfadtrennerAlsEinzelnenTrenner()
    {
        const string manifest = "\"installdir\" \"Mein\\\\Spiel\"";

        string? installDirectory = SteamScanner.TryReadManifestValue(manifest, "installdir");

        Assert.Equal("Mein\\Spiel", installDirectory);
    }

    [Theory]
    [InlineData(4)]    // vollständig installiert
    [InlineData(6)]    // installiert, Aktualisierung ausstehend
    [InlineData(1028)] // installiert, zusätzliche Statusbits gesetzt
    public void IsFullyInstalled_ErkenntGesetztesInstallationsBit(int stateFlags)
    {
        string manifest = $"\"AppState\"\n{{\n  \"StateFlags\" \"{stateFlags}\"\n}}";

        Assert.True(SteamScanner.IsFullyInstalled(manifest));
    }

    [Theory]
    [InlineData(2)]    // Aktualisierung erforderlich, nicht spielbar
    [InlineData(1026)] // Installation läuft noch
    public void IsFullyInstalled_ErkenntUnvollständigeInstallationen(int stateFlags)
    {
        string manifest = $"\"AppState\"\n{{\n  \"StateFlags\" \"{stateFlags}\"\n}}";

        Assert.False(SteamScanner.IsFullyInstalled(manifest));
    }

    [Theory]
    [InlineData("\"AppState\"\n{\n  \"name\" \"Spiel\"\n}")]
    [InlineData("\"AppState\"\n{\n  \"StateFlags\" \"unbekannt\"\n}")]
    public void IsFullyInstalled_BehältSpieleOhneVerwertbarenStatus(string manifest)
    {
        Assert.True(SteamScanner.IsFullyInstalled(manifest));
    }

    [Fact]
    public void TryResolveLocalHeaderImage_FindetTitelbildImOrdnerJeApp()
    {
        string steamRoot = Directory.CreateTempSubdirectory("GameLauncherSteamCache_").FullName;
        try
        {
            string appFolder = Path.Combine(steamRoot, "appcache", "librarycache", "620");
            Directory.CreateDirectory(appFolder);
            string expected = Path.Combine(appFolder, "header.jpg");
            File.WriteAllText(expected, "bild");

            Assert.Equal(expected, SteamScanner.TryResolveLocalHeaderImage(steamRoot, "620"));
        }
        finally
        {
            Directory.Delete(steamRoot, recursive: true);
        }
    }

    [Fact]
    public void TryResolveLocalHeaderImage_FindetTitelbildUnterAbweichendemDateinamen()
    {
        string steamRoot = Directory.CreateTempSubdirectory("GameLauncherSteamCache_").FullName;
        try
        {
            string appFolder = Path.Combine(steamRoot, "appcache", "librarycache", "620");
            Directory.CreateDirectory(appFolder);
            string expected = Path.Combine(appFolder, "library_header.jpg");
            File.WriteAllText(expected, "bild");

            Assert.Equal(expected, SteamScanner.TryResolveLocalHeaderImage(steamRoot, "620"));
        }
        finally
        {
            Directory.Delete(steamRoot, recursive: true);
        }
    }

    [Fact]
    public void TryResolveLocalHeaderImage_FindetTitelbildImFlachenAltformat()
    {
        string steamRoot = Directory.CreateTempSubdirectory("GameLauncherSteamCache_").FullName;
        try
        {
            string libraryCache = Path.Combine(steamRoot, "appcache", "librarycache");
            Directory.CreateDirectory(libraryCache);
            string expected = Path.Combine(libraryCache, "620_header.jpg");
            File.WriteAllText(expected, "bild");

            Assert.Equal(expected, SteamScanner.TryResolveLocalHeaderImage(steamRoot, "620"));
        }
        finally
        {
            Directory.Delete(steamRoot, recursive: true);
        }
    }

    [Fact]
    public void TryResolveLocalHeaderImage_MeldetOhneZwischenspeicherKeinenPfad()
    {
        string steamRoot = Directory.CreateTempSubdirectory("GameLauncherSteamCache_").FullName;
        try
        {
            Assert.Null(SteamScanner.TryResolveLocalHeaderImage(steamRoot, "620"));
        }
        finally
        {
            Directory.Delete(steamRoot, recursive: true);
        }
    }
}
