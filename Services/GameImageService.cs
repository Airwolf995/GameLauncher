using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GameLauncher.Models;

namespace GameLauncher.Services
{
    /// <summary>
    /// Handles game cover image management.
    /// Extracted from GameManager to follow Single Responsibility Principle.
    /// </summary>
    public class GameImageService
    {
        private readonly ConfigService _configService;

        public GameImageService(ConfigService configService)
        {
            _configService = configService;
        }

        public async Task<bool> SetGameImageAsync(Game game, string source)
        {
            try
            {
                string configDir = Path.GetDirectoryName(_configService.ConfigPath) ?? AppDomain.CurrentDomain.BaseDirectory;
                string imagesDir = Path.Combine(configDir, "images");
                string safeId = string.Join("_", game.Id.Split(Path.GetInvalidFileNameChars()));
                bool isOnline = Uri.TryCreate(source, UriKind.Absolute, out var uri) &&
                    (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
                string extension = isOnline ? ".png" : Path.GetExtension(source);
                string destination = Path.Combine(imagesDir, safeId + extension);

                if (!IsSameFile(source, destination) || !File.Exists(destination))
                {
                    byte[] bytes = isOnline
                        ? (await GameImageBitmapCache.LoadRemoteArtworkAsync(uri!, default)).Bytes
                        : await File.ReadAllBytesAsync(source);
                    await Task.Run(() => RemoteArtworkCache.WriteAtomically(destination, bytes));
                    GameImageBitmapCache.Invalidate(destination);
                }

                return ApplyImage(game, destination);
            }
            catch (Exception ex)
            {
                Logger.Error($"Cover für '{game.Name}' konnte nicht gespeichert werden", ex);
                return false;
            }
        }

        private bool ApplyImage(Game game, string imagePath)
        {
            string oldImageUrl = game.ImageUrl;
            bool applied = false;

            // Spiel und Override bilden einen gemeinsamen persistierten Zustand.
            _configService.UpdateConfig(config =>
            {
                var storedGame = config.ManualGames.FirstOrDefault(candidate => candidate.Id == game.Id);
                if (game.IsManual && storedGame == null)
                {
                    return;
                }

                game.ImageUrl = imagePath;
                if (storedGame != null)
                {
                    storedGame.ImageUrl = imagePath;
                }
                config.ImageOverrides[game.Id] = imagePath;
                applied = true;
            });

            if (!applied)
            {
                CleanupImageIfUnused(game.Id, imagePath);
                return false;
            }

            GameImageBitmapCache.Invalidate(oldImageUrl);
            _configService.SaveConfig();

            Logger.Log($"Set custom image for '{game.Name}': {imagePath}");

            // Ist das neue Bild dieselbe Datei wie das alte (gleiche Endung bei
            // "Bild ändern", gleiches Cover bei der Suche), löschte die
            // Bereinigung sonst das gerade gesetzte Bild.
            if (!IsSameFile(oldImageUrl, imagePath))
            {
                CleanupImageIfUnused(game.Id, oldImageUrl);
            }
            return true;
        }

        private static bool IsSameFile(string first, string second) =>
            Path.IsPathFullyQualified(first) &&
            string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase);

        public void CleanupImageIfUnused(string gameId, string imagePath)
        {
            if (string.IsNullOrEmpty(imagePath) || !File.Exists(imagePath)) return;

            try
            {
                bool isShared = _configService.ReadConfig(config =>
                    config.ManualGames.Any(g => g.Id != gameId && string.Equals(g.ImageUrl, imagePath, StringComparison.OrdinalIgnoreCase)) ||
                    config.ImageOverrides.Any(kvp => kvp.Key != gameId && string.Equals(kvp.Value, imagePath, StringComparison.OrdinalIgnoreCase)));

                if (!isShared && IsManagedImagePath(imagePath))
                {
                    GameImageBitmapCache.Invalidate(imagePath);
                    File.Delete(imagePath);
                    Logger.Log($"Nicht mehr verwendetes Bild gelöscht: {imagePath}");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"Nicht mehr verwendetes Bild konnte nicht bereinigt werden: {imagePath}", ex);
            }
        }

        private bool IsManagedImagePath(string imagePath)
        {
            string configDir = Path.GetDirectoryName(_configService.ConfigPath) ?? AppDomain.CurrentDomain.BaseDirectory;
            string[] managedDirectories =
            {
                AppPaths.GetDownloadedCoversDirectory(),
                AppPaths.GetExtractedIconsDirectory(),
                Path.Combine(configDir, "images")
            };

            return managedDirectories.Any(directory => IsPathInsideDirectory(imagePath, directory));
        }

        private static bool IsPathInsideDirectory(string filePath, string directoryPath)
        {
            string fullFilePath = Path.GetFullPath(filePath);
            string fullDirectoryPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directoryPath));
            string relativePath = Path.GetRelativePath(fullDirectoryPath, fullFilePath);

            return !Path.IsPathRooted(relativePath) &&
                   !string.Equals(relativePath, "..", StringComparison.Ordinal) &&
                   !relativePath.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
                   !relativePath.StartsWith($"..{Path.AltDirectorySeparatorChar}", StringComparison.Ordinal);
        }
    }
}
