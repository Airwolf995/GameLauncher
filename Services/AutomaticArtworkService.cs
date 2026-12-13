using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GameLauncher.Models;

namespace GameLauncher.Services
{
    internal static class AutomaticArtworkService
    {
        private static readonly SemaphoreSlim LookupLimiter = new(2);
        private static readonly TimeSpan MatchLifetime = TimeSpan.FromDays(14);
        private static readonly TimeSpan MissLifetime = TimeSpan.FromDays(1);

        internal static async Task RefreshAsync(
            IReadOnlyList<Game> games, ConfigService config, CancellationToken ct)
        {
            string apiKey = config.ReadConfig(current => current.UISettings.SteamGridDbApiKey);
            var metadata = new MetadataService(apiKey);
            string cacheDirectory = Path.Combine(AppPaths.GetRemoteArtworkCacheDirectory(), "Matches");
            string iconDirectory = AppPaths.GetExtractedIconsDirectory();
            var lookups = games.Where(game => NeedsArtwork(game, config, iconDirectory))
                .Select(game => RefreshGameAsync(game)).ToArray();
            await Task.WhenAll(lookups);

            async Task RefreshGameAsync(Game game)
            {
                string originalImage = game.ImageUrl;
                string name = game.Name;
                string key = Convert.ToHexString(SHA256.HashData(
                    Encoding.UTF8.GetBytes($"{game.Id}\n{name}\n{!string.IsNullOrWhiteSpace(apiKey)}")));
                string cachePath = Path.Combine(cacheDirectory, key + ".json");
                await LookupLimiter.WaitAsync(ct);
                try
                {
                    if (!CanApply())
                    {
                        return;
                    }

                    Match? match = await ReadMatchAsync(cachePath, ct);
                    if (match?.Url is { } cachedUrl)
                    {
                        var cached = await GameImageBitmapCache.LoadAsync(cachedUrl, ct);
                        if (!CanApply())
                        {
                            return;
                        }
                        if (cached.Bitmap != null)
                        {
                            game.ImageUrl = cachedUrl;
                            originalImage = cachedUrl;
                        }
                        else if (cached.Status == GameImageLoadStatus.NotFound)
                        {
                            match = null;
                        }
                    }

                    if (match != null && DateTime.UtcNow - match.CheckedAtUtc <
                        (match.Url == null ? MissLifetime : MatchLifetime))
                    {
                        return;
                    }

                    string? url = await metadata.FindAutomaticBannerAsync(name, ct);
                    ct.ThrowIfCancellationRequested();
                    if (url != null && CanApply())
                    {
                        game.ImageUrl = url;
                        Logger.Log($"Automatisches Querbanner gefunden: {game.Platform} – {name}");
                    }

                    // Ein zeitweilig fehlender Treffer ersetzt keine bisher brauchbare Zuordnung.
                    byte[] data = JsonSerializer.SerializeToUtf8Bytes(new Match(url ?? match?.Url, DateTime.UtcNow));
                    await Task.Run(() => RemoteArtworkCache.WriteAtomically(cachePath, data), ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    Logger.Error($"Automatische Coversuche für {name} fehlgeschlagen", ex);
                }
                finally
                {
                    LookupLimiter.Release();
                }

                bool CanApply() => !ct.IsCancellationRequested && game.Name == name &&
                    game.ImageUrl == originalImage && !HasOverride(game, config);
            }
        }

        internal static bool NeedsArtwork(Game game, ConfigService config, string iconDirectory) =>
            !string.Equals(game.Platform, Constants.Platforms.Steam, StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(game.Name) && !HasOverride(game, config) &&
            (!game.IsManual || string.IsNullOrWhiteSpace(game.ImageUrl) ||
             (Path.IsPathFullyQualified(game.ImageUrl) &&
              string.Equals(Path.GetDirectoryName(game.ImageUrl), iconDirectory, StringComparison.OrdinalIgnoreCase)));

        private static bool HasOverride(Game game, ConfigService config) =>
            config.ReadConfig(current => current.ImageOverrides.ContainsKey(game.Id));

        private static async Task<Match?> ReadMatchAsync(string path, CancellationToken ct)
        {
            try
            {
                await using FileStream stream = File.OpenRead(path);
                return await JsonSerializer.DeserializeAsync<Match>(stream, cancellationToken: ct);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                return null;
            }
        }

        private sealed record Match(string? Url, DateTime CheckedAtUtc);
    }
}
