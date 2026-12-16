using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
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
        private static readonly ConditionalWeakTable<Game, MatchLookup> GameLookups = new();
        private static readonly TimeSpan MatchLifetime = TimeSpan.FromDays(14);
        private static readonly TimeSpan MissLifetime = TimeSpan.FromDays(1);

        internal static async Task ApplyCachedMatchesAsync(
            IReadOnlyList<Game> games, ConfigService config, CancellationToken ct)
        {
            bool hasApiKey = !string.IsNullOrWhiteSpace(config.ReadConfig(current => current.UISettings.SteamGridDbApiKey));
            string cacheDirectory = GetMatchDirectory();
            if (!Directory.Exists(cacheDirectory))
            {
                return;
            }

            string iconDirectory = AppPaths.GetExtractedIconsDirectory();
            foreach (Game game in games)
            {
                ct.ThrowIfCancellationRequested();
                if (!NeedsArtwork(game, config, iconDirectory))
                {
                    continue;
                }

                // Diese Spielobjekte sind noch nicht in der Oberfläche eingebunden.
                var lookup = GameLookups.GetValue(game, _ => new MatchLookup());
                Match? match = await lookup.ReadForGameAsync(cacheDirectory, game, hasApiKey, ct);
                if (match?.Url is { } url && !HasOverride(game, config))
                {
                    game.AutomaticImageUrl = url;
                }
            }
        }

        internal static async Task RefreshAsync(
            IReadOnlyList<Game> games, ConfigService config, CancellationToken ct, string? missingUrl = null)
        {
            string apiKey = config.ReadConfig(current => current.UISettings.SteamGridDbApiKey);
            var metadata = new MetadataService(apiKey);
            string cacheDirectory = GetMatchDirectory();
            string iconDirectory = AppPaths.GetExtractedIconsDirectory();
            var lookups = games.Where(game => NeedsArtwork(game, config, iconDirectory))
                .Select(game => RefreshGameAsync(game)).ToArray();
            await Task.WhenAll(lookups);

            async Task RefreshGameAsync(Game game)
            {
                string originalImage = game.ImageUrl;
                string name = game.Name;
                var lookup = GameLookups.GetValue(game, _ => new MatchLookup());
                await lookup.Gate.WaitAsync(ct);
                try
                {
                    if (!CanApply() || (missingUrl != null && game.AutomaticImageUrl != missingUrl))
                    {
                        return;
                    }

                    Match? match = await lookup.ReadForGameAsync(cacheDirectory, game, !string.IsNullOrWhiteSpace(apiKey), ct);
                    if (!CanApply())
                    {
                        return;
                    }
                    string? cachedUrl = match?.Url;
                    bool knownMissing = cachedUrl != null &&
                        (cachedUrl == missingUrl || GameImageBitmapCache.IsKnownMissing(cachedUrl));
                    if (knownMissing)
                    {
                        match = null;
                        game.AutomaticImageUrl = "";
                        Logger.Log($"Automatisches Banner fehlt (HTTP 404), suche Ersatz für {name}.");
                    }
                    else if (cachedUrl != null)
                    {
                        game.AutomaticImageUrl = cachedUrl;
                    }

                    if (match != null && DateTime.UtcNow - match.CheckedAtUtc <
                        (match.Url == null ? MissLifetime : MatchLifetime))
                    {
                        return;
                    }

                    await LookupLimiter.WaitAsync(ct);
                    string? url;
                    try
                    {
                        url = await metadata.FindAutomaticBannerAsync(game, ct);
                    }
                    finally
                    {
                        LookupLimiter.Release();
                    }
                    ct.ThrowIfCancellationRequested();
                    if (url != null && CanApply())
                    {
                        game.AutomaticImageUrl = url;
                        Logger.Log($"Automatisches Querbanner gefunden: {game.Platform} – {name}");
                    }

                    string? previousUrl = match?.Url;
                    if (previousUrl != null && GameImageBitmapCache.IsKnownMissing(previousUrl))
                    {
                        previousUrl = null;
                        if (url == null && CanApply())
                        {
                            game.AutomaticImageUrl = "";
                        }
                    }

                    // Eine weiterhin abrufbare Zuordnung bleibt bei einer erfolglosen Suche erhalten.
                    await lookup.SaveAsync(new Match(url ?? previousUrl, DateTime.UtcNow), ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    Logger.Error($"Automatische Coversuche für {name} fehlgeschlagen", ex);
                }
                finally
                {
                    lookup.Gate.Release();
                }

                bool CanApply() => !ct.IsCancellationRequested && game.Name == name &&
                    game.ImageUrl == originalImage && !HasOverride(game, config);
            }
        }

        private static string GetMatchDirectory() =>
            Path.Combine(AppPaths.GetRemoteArtworkCacheDirectory(), "Matches");

        private static string GetMatchPath(string directory, string lookupKey)
        {
            string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(lookupKey)));
            return Path.Combine(directory, key + ".json");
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

        internal sealed record Match(string? Url, DateTime CheckedAtUtc);

        internal sealed class MatchLookup
        {
            public SemaphoreSlim Gate { get; } = new(1);
            private string? _path;
            private Match? _match;

            internal Task<Match?> ReadForGameAsync(string directory, Game game, bool hasApiKey, CancellationToken ct)
            {
                string path = GetMatchPath(directory,
                    $"store-artwork\n{game.Id}\n{game.Name}\n{game.ArtworkTitleAlias}\n{game.StoreBannerUrl}\n{hasApiKey}");
                string legacyPath = GetMatchPath(directory, $"{game.Id}\n{game.Name}\n{hasApiKey}");
                return ReadAsync(path, ct, legacyPath);
            }

            public async Task<Match?> ReadAsync(string path, CancellationToken ct, string? legacyPath = null)
            {
                if (_path != path)
                {
                    _match = await ReadMatchAsync(path, ct);
                    if (_match == null && legacyPath != null &&
                        await ReadMatchAsync(legacyPath, ct) is { Url: not null } legacy)
                    {
                        // Das vorhandene Banner bleibt sichtbar, während die neue Suche es erneut prüft.
                        _match = legacy with { CheckedAtUtc = DateTime.MinValue };
                    }
                    _path = path;
                }

                return _match;
            }

            public async Task SaveAsync(Match match, CancellationToken ct)
            {
                _match = match;
                byte[] data = JsonSerializer.SerializeToUtf8Bytes(match);
                await Task.Run(() => RemoteArtworkCache.WriteAtomically(_path!, data), ct);
            }
        }
    }
}
