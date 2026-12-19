using System;
using System.IO;
using System.Threading.Tasks;
using GameLauncher.Models;
using GameLauncher.Services.GameManagement;

namespace GameLauncher.Tests
{
    public class GameManagerTests
    {
        [Theory]
        [InlineData("", @"C:\Spiele\Spiel\bin")]
        [InlineData(@"C:\Spiele\Spiel", @"C:\Spiele\Spiel")]
        public void StartInfoVerwendetExplizitesArbeitsverzeichnisOderBisherigenRückfall(string workingDirectory, string expected)
        {
            var game = new Game { Path = @"C:\Spiele\Spiel\bin\spiel.exe", Args = "-data data", WorkingDirectory = workingDirectory };
            var startInfo = GameManager.CreateStartInfo(game);
            Assert.Equal(expected, startInfo.WorkingDirectory);
            Assert.Equal(game.Path, startInfo.FileName);
            Assert.Equal(game.Args, startInfo.Arguments);
        }

        [Fact]
        public void ArbeitsverzeichnisBleibtNachSpeichernLadenUndBearbeitenErhalten()
        {
            string root = Directory.CreateTempSubdirectory("GameLauncherWorkingDirectory_").FullName;
            string configPath = Path.Combine(root, "config.json");
            try
            {
                using (var manager = new GameManager(configPath))
                {
                    var game = manager.AddManualGame("Spiel", Path.Combine(root, "bin", "spiel.exe"),
                        notifyUI: false, workingDirectory: root);
                    Assert.Equal(root, game.WorkingDirectory);
                    manager.UpdateManualGame(game, "Neuer Titel", game.Path, "-fullscreen");
                }
                using var reloaded = new GameManager(configPath);
                var runtime = GameManager.CreateManualRuntimeGame(Assert.Single(reloaded.Config.ManualGames));
                Assert.Equal(root, runtime.WorkingDirectory);
                Assert.Equal(root, GameManager.CreateStartInfo(runtime).WorkingDirectory);
            }
            finally { Directory.Delete(root, true); }
        }

        [Fact]
        public void Constructor_CreatesMissingProfileDatabaseImmediately()
        {
            var tempRoot = Path.Combine(Path.GetTempPath(), "GameLauncherTests", Guid.NewGuid().ToString("N"));
            var configPath = Path.Combine(tempRoot, "game_launcher_config.json");

            try
            {
                Assert.False(File.Exists(configPath));

                var manager = new GameManager(configPath);

                Assert.True(File.Exists(manager.ConfigService.DatabasePath));
                Assert.NotNull(manager.Config);

                var json = new Services.SqliteProfile(manager.ConfigService.DatabasePath).Read();
                Assert.Contains("\"ui_settings\"", json);
            }
            finally
            {
                try
                {
                    if (Directory.Exists(tempRoot))
                    {
                        Directory.Delete(tempRoot, recursive: true);
                    }
                }
                catch
                {
                }
            }
        }

        [Fact]
        public void RemoveManualGame_RemovesAllAssociatedStateAndManagedImage()
        {
            var tempRoot = CreateTempRoot();
            var configPath = Path.Combine(tempRoot, "game_launcher_config.json");
            var imagesDirectory = Path.Combine(tempRoot, "images");
            var imagePath = Path.Combine(imagesDirectory, "cover.jpg");

            try
            {
                Directory.CreateDirectory(imagesDirectory);
                File.WriteAllText(imagePath, "Bild");

                using var manager = new GameManager(configPath);
                var game = new Game
                {
                    Id = "manual_cleanup",
                    Name = "Aufräumtest",
                    IsManual = true,
                    ImageUrl = imagePath
                };

                manager.Config.ManualGames.Add(game);
                manager.Config.Favorites.Add(game.Id);
                manager.Config.LastPlayed[game.Id] = DateTime.Now;
                manager.Config.PlayTime[game.Id] = new PlayTimeEntry { Name = game.Name, Seconds = 120 };
                manager.Config.HiddenGames.Add(game.Id);
                manager.Config.GameTags[game.Id] = new() { "Test" };
                manager.Config.ImageOverrides[game.Id] = imagePath;

                manager.RemoveManualGame(game, notifyUI: false);

                Assert.DoesNotContain(manager.Config.ManualGames, entry => entry.Id == game.Id);
                Assert.DoesNotContain(game.Id, manager.Config.Favorites);
                Assert.False(manager.Config.LastPlayed.ContainsKey(game.Id));
                Assert.False(manager.Config.PlayTime.ContainsKey(game.Id));
                Assert.DoesNotContain(game.Id, manager.Config.HiddenGames);
                Assert.False(manager.Config.GameTags.ContainsKey(game.Id));
                Assert.False(manager.Config.ImageOverrides.ContainsKey(game.Id));
                Assert.False(File.Exists(imagePath));
            }
            finally
            {
                CleanupTempRoot(tempRoot);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void RemoveManualGame_BereinigtGespeicherteErsatzbilder(bool coverIsShared)
        {
            var tempRoot = CreateTempRoot();
            var imagesDirectory = Path.Combine(tempRoot, "images");
            var originalPath = Path.Combine(imagesDirectory, "original.png");
            var coverPath = Path.Combine(imagesDirectory, "cover.jpg");

            try
            {
                Directory.CreateDirectory(imagesDirectory);
                File.WriteAllText(originalPath, "Ursprüngliches Bild");
                File.WriteAllText(coverPath, "Gewähltes Cover");

                using var manager = new GameManager(Path.Combine(tempRoot, "config.json"));
                var storedGame = new Game { Id = "manual_cleanup", IsManual = true, ImageUrl = originalPath };
                manager.Config.ManualGames.Add(storedGame);
                manager.Config.ImageOverrides[storedGame.Id] = coverPath;
                if (coverIsShared)
                {
                    manager.Config.ManualGames.Add(new Game { Id = "manual_shared", IsManual = true, ImageUrl = coverPath });
                }

                var runtimeGame = GameManager.CreateManualRuntimeGame(storedGame);
                runtimeGame.ImageUrl = coverPath;
                manager.RemoveManualGame(runtimeGame, notifyUI: false);

                Assert.False(File.Exists(originalPath));
                Assert.Equal(coverIsShared, File.Exists(coverPath));
            }
            finally
            {
                CleanupTempRoot(tempRoot);
            }
        }

        [Fact]
        public void RemoveManualGame_DoesNotDeleteImageFromSiblingDirectory()
        {
            var tempRoot = CreateTempRoot();
            var configPath = Path.Combine(tempRoot, "game_launcher_config.json");
            var siblingDirectory = Path.Combine(tempRoot, "images-backup");
            var imagePath = Path.Combine(siblingDirectory, "cover.jpg");

            try
            {
                Directory.CreateDirectory(siblingDirectory);
                File.WriteAllText(imagePath, "Bild");

                using var manager = new GameManager(configPath);
                var game = new Game
                {
                    Id = "manual_external_image",
                    Name = "Externer Bildtest",
                    IsManual = true,
                    ImageUrl = imagePath
                };
                manager.Config.ManualGames.Add(game);

                manager.RemoveManualGame(game, notifyUI: false);

                Assert.True(File.Exists(imagePath));
            }
            finally
            {
                CleanupTempRoot(tempRoot);
            }
        }

        /// <summary>
        /// Der Zeitpunkt des Spielstarts muss auf der Platte landen, auch wenn danach
        /// nichts anderes mehr gespeichert wird.
        /// </summary>
        [Fact]
        public void UpdateLastPlayed_BleibtNachNeustartErhalten()
        {
            var tempRoot = CreateTempRoot();
            var configPath = Path.Combine(tempRoot, "game_launcher_config.json");
            var lastPlayed = new DateTime(2026, 9, 26, 1, 33, 9);

            try
            {
                using (var manager = new GameManager(configPath))
                {
                    manager.UpdateLastPlayed("manual_start", lastPlayed);
                }

                using var reloaded = new GameManager(configPath);
                Assert.Equal(lastPlayed, reloaded.Config.LastPlayed["manual_start"]);
            }
            finally
            {
                CleanupTempRoot(tempRoot);
            }
        }

        private static string CreateTempRoot() =>
            Path.Combine(Path.GetTempPath(), "GameLauncherTests", Guid.NewGuid().ToString("N"));

        private static void CleanupTempRoot(string tempRoot)
        {
            try
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
            }
            catch
            {
            }
        }

        [Theory]
        [InlineData(2, true)]      // Datei nicht gefunden
        [InlineData(3, true)]      // Pfad nicht gefunden
        [InlineData(5, false)]     // Zugriff verweigert
        [InlineData(1223, false)]  // UAC-Abfrage abgelehnt
        public void IsMissingFileError_MeldetNurFehlendeDateiOderOrdner(int nativeErrorCode, bool expected)
        {
            var ex = new System.ComponentModel.Win32Exception(nativeErrorCode);

            Assert.Equal(expected, GameManager.IsMissingFileError(ex));
        }

        [Fact]
        public void IsMissingFileError_WertetAndereAusnahmenNichtAlsFehlendeDatei()
        {
            var ex = new InvalidOperationException("Could not find anything");

            Assert.False(GameManager.IsMissingFileError(ex));
        }

        [Fact]
        public async Task UpdateManualGame_UebernimmtEingabenUndBehaeltIdSowieSpielzeit()
        {
            var tempRoot = CreateTempRoot();
            var configPath = Path.Combine(tempRoot, "game_launcher_config.json");
            string newPath = Path.Combine(tempRoot, "Spiele", "Neu", "neu.exe");
            string coverPath = Path.Combine(tempRoot, "cover.png");

            try
            {
                string gameId;
                string savedCover;
                Directory.CreateDirectory(tempRoot);
                File.WriteAllText(coverPath, "Cover");
                using (var manager = new GameManager(configPath))
                {
                    // URI und eigenes Bild, damit kein Symbol ins Benutzerprofil extrahiert wird.
                    var game = manager.AddManualGame("Alt", "steam://rungameid/1", notifyUI: false);
                    Assert.True(await manager.SetGameImageAsync(game, coverPath, notifyUI: false));
                    savedCover = game.ImageUrl;
                    gameId = game.Id;
                    manager.Config.PlayTime[gameId] = new PlayTimeEntry { Name = "Alt", Seconds = 3600 };
                    manager.Config.Favorites.Add(gameId);
                    int updateEvents = 0;
                    manager.GamesUpdated += (_, _) => updateEvents++;

                    manager.UpdateManualGame(game, "Neu", newPath, "-windowed");

                    Assert.Equal(gameId, game.Id);
                    Assert.Equal("Neu", game.Name);
                    Assert.Equal(newPath, game.Path);
                    Assert.Equal("-windowed", game.Args);
                    Assert.Equal("exe", game.LaunchType);
                    Assert.Equal(Path.GetDirectoryName(newPath), game.InstallDirectory);
                    Assert.Equal(1, updateEvents);
                }

                // Nach dem Neuladen muss die Änderung gespeichert sein, Spielzeit und Favorit unverändert.
                using var reloaded = new GameManager(configPath);
                var stored = Assert.Single(reloaded.Config.ManualGames, entry => entry.Id == gameId);
                Assert.Equal("Neu", stored.Name);
                Assert.Equal(newPath, stored.Path);
                Assert.Equal("-windowed", stored.Args);
                Assert.Equal(savedCover, stored.ImageUrl);
                Assert.Equal(3600, reloaded.Config.PlayTime[gameId].Seconds);
                Assert.Contains(gameId, reloaded.Config.Favorites);
            }
            finally
            {
                CleanupTempRoot(tempRoot);
            }
        }

        [Fact]
        public async Task SetGameImage_ZweimalGleicherNameBehaeltDasBild()
        {
            var tempRoot = CreateTempRoot();
            var configPath = Path.Combine(tempRoot, "game_launcher_config.json");
            var firstSource = Path.Combine(tempRoot, "quelle", "erstes.png");
            var secondSource = Path.Combine(tempRoot, "quelle", "zweites.png");

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(firstSource)!);
                File.WriteAllText(firstSource, "Erstes Bild");
                File.WriteAllText(secondSource, "Zweites Bild");

                using var manager = new GameManager(configPath);
                var game = new Game { Id = "manual_bild", Name = "Bildtest", IsManual = true };
                manager.Config.ManualGames.Add(game);

                Assert.True(await manager.SetGameImageAsync(game, firstSource, notifyUI: false));
                Assert.True(await manager.SetGameImageAsync(game, secondSource, notifyUI: false));

                // Beide Male heißt das Ziel images\manual_bild.png; das zweite Bild darf
                // nicht als "altes, nicht mehr verwendetes" Bild gelöscht werden.
                Assert.True(File.Exists(game.ImageUrl));
                Assert.Equal("Zweites Bild", File.ReadAllText(game.ImageUrl));
                Assert.Equal(game.ImageUrl, manager.Config.ImageOverrides[game.Id]);
            }
            finally
            {
                CleanupTempRoot(tempRoot);
            }
        }

        [Fact]
        public async Task SetGameImage_GleichnamigeSpieleBehaltenIhrEigenesBild()
        {
            var tempRoot = CreateTempRoot();
            var configPath = Path.Combine(tempRoot, "game_launcher_config.json");
            var steamSource = Path.Combine(tempRoot, "quelle", "steam.png");
            var gogSource = Path.Combine(tempRoot, "quelle", "gog.png");

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(steamSource)!);
                File.WriteAllText(steamSource, "Steam-Bild");
                File.WriteAllText(gogSource, "GOG-Bild");

                using var manager = new GameManager(configPath);
                var steamGame = new Game { Id = "steam_1091500", Name = "Cyberpunk 2077" };
                var gogGame = new Game { Id = "gog_1423049311", Name = "Cyberpunk 2077" };

                Assert.True(await manager.SetGameImageAsync(steamGame, steamSource, notifyUI: false));
                Assert.True(await manager.SetGameImageAsync(gogGame, gogSource, notifyUI: false));

                Assert.Equal("Steam-Bild", File.ReadAllText(steamGame.ImageUrl));
                Assert.Equal("GOG-Bild", File.ReadAllText(gogGame.ImageUrl));
            }
            finally
            {
                CleanupTempRoot(tempRoot);
            }
        }

        [Fact]
        public async Task SetGameImage_ImportiertCoverUndBereinigtAltesBild()
        {
            var tempRoot = CreateTempRoot();
            var configPath = Path.Combine(tempRoot, "game_launcher_config.json");
            var oldImage = Path.Combine(tempRoot, "images", "alt.png");
            var downloadedCover = Path.Combine(tempRoot, "download", "neu.png");

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(oldImage)!);
                Directory.CreateDirectory(Path.GetDirectoryName(downloadedCover)!);
                File.WriteAllText(oldImage, "Altes Bild");
                File.WriteAllText(downloadedCover, "Neues Cover");

                using var manager = new GameManager(configPath);
                var game = new Game { Id = "manual_cover", Name = "Covertest", IsManual = true, ImageUrl = oldImage };
                manager.Config.ManualGames.Add(game);

                Assert.True(await manager.SetGameImageAsync(game, downloadedCover));

                Assert.Equal(Path.Combine(tempRoot, "images", "manual_cover.png"), game.ImageUrl);
                Assert.Equal(game.ImageUrl, manager.Config.ImageOverrides[game.Id]);
                Assert.Equal("Neues Cover", File.ReadAllText(game.ImageUrl));
                Assert.True(File.Exists(downloadedCover));
                Assert.False(File.Exists(oldImage));
                Assert.Single(Directory.GetFiles(Path.GetDirectoryName(oldImage)!));
            }
            finally
            {
                CleanupTempRoot(tempRoot);
            }
        }

        [Fact]
        public async Task SetGameImage_HinterlaesstKeinCoverFuerGeloeschtesSpiel()
        {
            var tempRoot = CreateTempRoot();
            var configPath = Path.Combine(tempRoot, "game_launcher_config.json");
            var source = Path.Combine(tempRoot, "cover.png");

            try
            {
                Directory.CreateDirectory(tempRoot);
                File.WriteAllText(source, "Cover");
                using var manager = new GameManager(configPath);
                var game = manager.AddManualGame("Covertest", "https://example.invalid", notifyUI: false);
                manager.RemoveManualGame(game, notifyUI: false);

                Assert.False(await manager.SetGameImageAsync(game, source, notifyUI: false));
                Assert.Empty(manager.Config.ManualGames);
                Assert.DoesNotContain(game.Id, manager.Config.ImageOverrides.Keys);
                Assert.False(File.Exists(Path.Combine(tempRoot, "images", game.Id + ".png")));
            }
            finally
            {
                CleanupTempRoot(tempRoot);
            }
        }

        [Fact]
        public async Task SetGameImage_EigeneDateiBleibtErhalten()
        {
            var tempRoot = CreateTempRoot();
            var configPath = Path.Combine(tempRoot, "game_launcher_config.json");
            var cover = Path.Combine(tempRoot, "images", "manual_gleich.png");

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(cover)!);
                File.WriteAllText(cover, "Cover");

                using var manager = new GameManager(configPath);
                var game = new Game { Id = "manual_gleich", Name = "Gleiches Cover", IsManual = true, ImageUrl = cover };
                manager.Config.ManualGames.Add(game);

                Assert.True(await manager.SetGameImageAsync(game, cover));

                Assert.True(File.Exists(cover));
                Assert.Equal(cover, manager.Config.ImageOverrides[game.Id]);
            }
            finally
            {
                CleanupTempRoot(tempRoot);
            }
        }

        [Fact]
        public void UpdateManualGame_IgnoriertUnbekanntesSpiel()
        {
            var tempRoot = CreateTempRoot();
            var configPath = Path.Combine(tempRoot, "game_launcher_config.json");

            try
            {
                using var manager = new GameManager(configPath);
                var game = new Game { Id = "manual_unbekannt", Name = "Alt", Path = "steam://rungameid/1", IsManual = true };
                int updateEvents = 0;
                manager.GamesUpdated += (_, _) => updateEvents++;

                manager.UpdateManualGame(game, "Neu", "steam://rungameid/2", "");

                Assert.Equal("Alt", game.Name);
                Assert.Empty(manager.Config.ManualGames);
                Assert.Equal(0, updateEvents);
            }
            finally
            {
                CleanupTempRoot(tempRoot);
            }
        }

        [Theory]
        [InlineData("steam://rungameid/1", "Manuell", "uri")]
        [InlineData("com.epicgames.launcher://apps/abc?action=launch", "Epic Games", "uri")]
        [InlineData("battlenet://Pro", "Battle.net", "uri")]
        public void ApplyManualGameInput_StuftUriNachPlattformEin(string path, string expectedPlatform, string expectedLaunchType)
        {
            var game = new Game();

            GameManager.ApplyManualGameInput(game, "Spiel", path, "");

            Assert.Equal(path, game.Path);
            Assert.Equal(expectedPlatform, game.Platform);
            Assert.Equal(expectedLaunchType, game.LaunchType);
        }

        [Fact]
        public void ApplyManualGameInput_LoestUmgebungsvariableVorPfadnormalisierungAuf()
        {
            string variableName = $"GAMELAUNCHER_TEST_PATH_{Guid.NewGuid():N}";
            string root = Path.Combine(Path.GetTempPath(), "GameLauncher-Pfadtest");
            Environment.SetEnvironmentVariable(variableName, root);
            try
            {
                var game = new Game();
                GameManager.ApplyManualGameInput(
                    game, "Spiel", $"%{variableName}%\\Ordner\\..\\Spiel\\spiel.exe", "-console");

                Assert.Equal(Path.Combine(root, "Spiel", "spiel.exe"), game.Path);
                Assert.Equal(Path.Combine(root, "Spiel"), game.InstallDirectory);
                Assert.Equal("exe", game.LaunchType);
                Assert.Equal("-console", game.Args);
            }
            finally
            {
                Environment.SetEnvironmentVariable(variableName, null);
            }
        }

        [Fact]
        public void ApplyManualGameInput_NormalisiertProgrammpfad()
        {
            var game = new Game();

            GameManager.ApplyManualGameInput(game, "Spiel", @"C:\Spiele\\Ordner\..\Spiel\spiel.exe", "");

            Assert.Equal(@"C:\Spiele\Spiel\spiel.exe", game.Path);
            Assert.Equal("Manuell", game.Platform);
            Assert.Equal("exe", game.LaunchType);
            Assert.Equal(@"C:\Spiele\Spiel", game.InstallDirectory);
        }
    }
}
