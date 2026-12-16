using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GameLauncher.Models;
using GameLauncher.Services.Localization;

namespace GameLauncher.Services
{
    public class MetadataService
    {
        private static readonly HttpClient DefaultHttpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        private readonly HttpClient _httpClient;
        private const int MaxSteamGridDbCovers = 12;
        private const int MaxSteamStoreCovers = 6;

        /// <summary>
        /// Zeitlimit einer einzelnen Verfügbarkeitsprüfung. Deutlich kürzer als das
        /// Zeitlimit des HttpClient, weil alle Prüfungen gemeinsam abgewartet werden.
        /// </summary>
        private static readonly TimeSpan CoverAvailabilityTimeout = TimeSpan.FromSeconds(2);

        private readonly string _apiKey;

        public MetadataService(string apiKey = "")
            : this(DefaultHttpClient, apiKey)
        {
        }

        internal MetadataService(HttpClient httpClient, string apiKey = "")
        {
            _httpClient = httpClient;
            _apiKey = apiKey;
        }

        public Task<bool> FetchSteamMetadataAsync(Game game, CancellationToken ct = default) =>
            FetchSteamMetadataAsync(game, LocalizationService.Instance.CurrentLanguage, ct);

        internal async Task<bool> FetchSteamMetadataAsync(Game game, AppLanguage language, CancellationToken ct = default)
        {
            if (string.IsNullOrEmpty(game.Id) || !game.Id.StartsWith("steam:")) return false;

            string appId = game.Id.Replace("steam:", "");
            string url = BuildSteamAppDetailsUrl(appId, language);

            try
            {
                var response = await _httpClient.GetStringAsync(url, ct);
                using (JsonDocument doc = JsonDocument.Parse(response))
                {
                    if (doc.RootElement.TryGetProperty(appId, out var appElement))
                    {
                        if (appElement.TryGetProperty("success", out var success) && success.GetBoolean())
                        {
                            var data = appElement.GetProperty("data");

                            // HTTP kann schon abgeschlossen sein, während die Fortsetzung
                            // noch auf den UI-Thread wartet und ein Sprachwechsel abbricht.
                            ct.ThrowIfCancellationRequested();
                            // Description
                            if (data.TryGetProperty("short_description", out var desc))
                            {
                                game.Description = desc.GetString() ?? "";
                            }

                            // Release Date
                            if (data.TryGetProperty("release_date", out var releaseDateElem))
                            {
                                if (releaseDateElem.TryGetProperty("date", out var date))
                                {
                                    game.ReleaseDate = date.GetString() ?? "";
                                }
                            }

                            // Developers
                            if (data.TryGetProperty("developers", out var devs))
                            {
                                var devList = new List<string>();
                                foreach (var dev in devs.EnumerateArray())
                                {
                                    var developer = dev.GetString();
                                    if (!string.IsNullOrWhiteSpace(developer))
                                    {
                                        devList.Add(developer);
                                    }
                                }
                                game.Developer = string.Join(", ", devList);
                            }

                            // Publishers
                            if (data.TryGetProperty("publishers", out var pubs))
                            {
                                var pubList = new List<string>();
                                foreach (var pub in pubs.EnumerateArray())
                                {
                                    var publisher = pub.GetString();
                                    if (!string.IsNullOrWhiteSpace(publisher))
                                    {
                                        pubList.Add(publisher);
                                    }
                                }
                                game.Publisher = string.Join(", ", pubList);
                            }

                            // Genres
                            if (data.TryGetProperty("genres", out var genres))
                            {
                                var localizedGenres = new List<string>();
                                foreach (var genre in genres.EnumerateArray())
                                {
                                    if (genre.TryGetProperty("description", out var genreName))
                                    {
                                        var genreDescription = genreName.GetString();
                                        if (!string.IsNullOrWhiteSpace(genreDescription))
                                        {
                                            localizedGenres.Add(genreDescription);
                                        }
                                    }
                                }
                                game.Genres = localizedGenres;
                            }

                            Logger.Log($"Fetched metadata for {game.Name}");
                            return true;
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Ein Abbruch (Sprachwechsel, Beenden) ist kein Fehler; die Aufrufer erwarten ihn.
                throw;
            }
            catch (Exception ex)
            {
                Logger.Error($"Error fetching metadata for {game.Name}", ex);
            }

            return false;
        }

        internal static string BuildSteamAppDetailsUrl(string appId, AppLanguage language)
        {
            string steamLanguage = language == AppLanguage.German ? "german" : "english";
            return $"https://store.steampowered.com/api/appdetails?appids={Uri.EscapeDataString(appId)}&l={steamLanguage}";
        }

        /// <summary>
        /// Sucht Titelbilder zu einem Spielnamen. Ausgewertet werden SteamGridDB,
        /// sofern ein Schlüssel hinterlegt ist, und zusätzlich immer die öffentliche
        /// Steam-Suche. Dadurch liefert die Suche auch ohne SteamGridDB-Schlüssel
        /// brauchbare Ergebnisse.
        /// </summary>
        public async Task<List<CoverCandidate>> GetCoverCandidatesAsync(string gameName, CancellationToken ct = default)
        {
            var candidates = new List<CoverCandidate>();
            if (string.IsNullOrWhiteSpace(gameName))
            {
                return candidates;
            }

            candidates.AddRange(await GetSteamGridDbCoversAsync(gameName, ct));
            try
            {
                string json = await _httpClient.GetStringAsync(BuildSteamStoreSearchUrl(gameName), ct);
                candidates.AddRange(ParseSteamStoreCovers(json));
            }
            catch (Exception ex) when (candidates.Count > 0 && !ct.IsCancellationRequested &&
                                       ex is HttpRequestException or OperationCanceledException)
            {
                Logger.Error($"Steam-Titelbildsuche für {gameName} fehlgeschlagen", ex);
            }

            return await FilterAvailableCoversAsync(candidates, IsCoverAvailableAsync, ct);
        }

        /// <summary>
        /// Verwirft Kandidaten, deren Bild gar nicht abrufbar ist. Die Steam-Suche
        /// liefert auch unveröffentlichte Titel, deren Adresse allein aus der AppId
        /// gebildet wird - dort liegt dann kein Bild. Ohne diese Prüfung erschienen
        /// leere Kacheln, die sich auswählen und übernehmen ließen. Die Prüfungen
        /// laufen gemeinsam, die Reihenfolge der Treffer bleibt erhalten.
        /// </summary>
        internal static async Task<List<CoverCandidate>> FilterAvailableCoversAsync(
            IReadOnlyList<CoverCandidate> candidates,
            Func<string, CancellationToken, Task<bool>> isAvailable,
            CancellationToken ct = default)
        {
            if (candidates.Count == 0)
            {
                return [];
            }

            bool[] results = await Task.WhenAll(candidates.Select(c => isAvailable(c.ImageUrl, ct)));

            var available = new List<CoverCandidate>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
            {
                if (results[i])
                {
                    available.Add(candidates[i]);
                }
                else
                {
                    Logger.Log($"Titelbild verworfen, da nicht abrufbar: {candidates[i].ImageUrl}");
                }
            }

            return available;
        }

        /// <summary>
        /// Fragt nur den Kopf der Antwort ab, das Bild selbst wird dabei nicht geladen.
        /// Verworfen wird ausschließlich bei einer eindeutigen Absage des Servers; bei
        /// einem Netzfehler bleibt der Treffer erhalten, statt ihn zu Unrecht zu
        /// entfernen. Die Prüfung erhält ein eigenes, kurzes Zeitlimit: Da die Auswahl
        /// erst nach der langsamsten Prüfung erscheint, würde ein nicht antwortendes
        /// CDN den Dialog sonst bis zum Zeitlimit des HttpClient aufhalten. Ein
        /// Zeitablauf zählt wie ein Netzfehler, das Bild bleibt also erhalten.
        /// </summary>
        private async Task<bool> IsCoverAvailableAsync(string url, CancellationToken ct)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(CoverAvailabilityTimeout);

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Head, url);
                using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);

                // Nur diese beiden Antworten sagen aus, dass es das Bild nicht gibt.
                // Eine Sperre (403) etwa durch die Drosselung des CDN bedeutet das
                // gerade nicht - der Treffer bliebe sonst grundlos aus der Auswahl.
                return response.StatusCode is not (HttpStatusCode.NotFound or HttpStatusCode.Gone);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Der Dialog wurde geschlossen - das gilt weiterhin für die ganze Suche.
                throw;
            }
            catch (OperationCanceledException)
            {
                Logger.Log($"Prüfung des Titelbilds abgebrochen, da zu langsam: {url}");
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error($"Verfügbarkeit des Titelbilds konnte nicht geprüft werden: {url}", ex);
                return true;
            }
        }

        private async Task<List<CoverCandidate>> GetSteamGridDbCoversAsync(string gameName, CancellationToken ct)
        {
            if (string.IsNullOrEmpty(_apiKey))
            {
                return [];
            }

            try
            {
                string? searchJson = await GetSteamGridDbJsonAsync(
                    $"https://www.steamgriddb.com/api/v2/search/autocomplete/{Uri.EscapeDataString(gameName)}", ct);
                if (searchJson == null || !TryReadSteamGridDbGameId(searchJson, out int gameId))
                {
                    return [];
                }

                string gridUrl = $"https://www.steamgriddb.com/api/v2/grids/game/{gameId}";
                string? gridJson = await GetSteamGridDbJsonAsync($"{gridUrl}?dimensions=460x215,920x430", ct);
                List<CoverCandidate> banners = gridJson == null ? [] : ParseSteamGridDbGrids(gridJson);
                if (banners.Count > 0)
                {
                    return banners;
                }

                gridJson = await GetSteamGridDbJsonAsync($"{gridUrl}?dimensions=600x900,342x482", ct);
                return gridJson == null ? [] : ParseSteamGridDbGrids(gridJson);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Logger.Error($"SteamGridDB-Suche für {gameName} fehlgeschlagen", ex);
                return [];
            }
        }

        private async Task<string?> GetSteamGridDbJsonAsync(string url, CancellationToken ct)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _apiKey);

            using var response = await _httpClient.SendAsync(request, ct);
            return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(ct) : null;
        }

        internal async Task<string?> FindAutomaticBannerAsync(Game game, CancellationToken ct)
        {
            if (game.StoreBannerUrl is { } storeBanner)
            {
                try
                {
                    if (await IsUsableBannerAsync(storeBanner, ct))
                        return storeBanner;
                }
                catch (HttpRequestException ex)
                {
                    Logger.Error($"Store-Banner für {game.Name} konnte nicht geladen werden", ex);
                }
            }

            var (gridPath, titles) = GetAutomaticArtworkLookup(game);
            if (!string.IsNullOrWhiteSpace(_apiKey))
            {
                try
                {
                    if (gridPath != null && await FindUsableGridAsync(gridPath, ct) is { } byId)
                        return byId;

                    foreach (string title in titles)
                    {
                        string? search = await GetSteamGridDbJsonAsync(
                            $"https://www.steamgriddb.com/api/v2/search/autocomplete/{Uri.EscapeDataString(title)}", ct);
                        if (search != null && FindUniqueExactAppId(search, "data", title) is int id &&
                            await FindUsableGridAsync($"game/{id}", ct) is { } byTitle)
                        {
                            return byTitle;
                        }
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or JsonException ||
                                          ex is OperationCanceledException && !ct.IsCancellationRequested)
                {
                    Logger.Error($"SteamGridDB konnte kein automatisches Banner für {game.Name} liefern", ex);
                }
            }

            foreach (string title in titles)
            {
                string steamSearch = await _httpClient.GetStringAsync(BuildSteamStoreSearchUrl(title), ct);
                if (FindUniqueExactAppId(steamSearch, "items", title) is int appId)
                {
                    string url = BuildSteamHeaderImageUrl(appId);
                    if (await IsUsableBannerAsync(url, ct))
                        return url;
                }
            }

            return null;
        }

        private async Task<string?> FindUsableGridAsync(string gridPath, CancellationToken ct)
        {
            string? json = await GetSteamGridDbJsonAsync(
                $"https://www.steamgriddb.com/api/v2/grids/{gridPath}?dimensions=460x215,920x430&nsfw=false&humor=false", ct);
            if (json == null)
                return null;

            foreach (var candidate in ParseSteamGridDbGrids(json))
            {
                if (await IsUsableBannerAsync(candidate.ImageUrl, ct))
                    return candidate.ImageUrl;
            }

            return null;
        }

        internal static (string? GridPath, string[] Titles) GetAutomaticArtworkLookup(Game game)
        {
            // Für Xbox-Pakete stellt SteamGridDB keine direkte Plattformabfrage bereit.
            if (game.Platform == Constants.Platforms.Xbox)
            {
                if (game.Name.Equals("Minecraft for Windows", StringComparison.OrdinalIgnoreCase))
                    return ("game/5269174", ["Minecraft: Bedrock Edition", game.Name]);
                if (game.Name.Equals("SnowRunner - Windows10", StringComparison.OrdinalIgnoreCase))
                    return (null, ["SnowRunner", game.Name]);
            }

            var (platform, prefix) = game.Platform switch
            {
                Constants.Platforms.EAApp => ("origin", "ea_"),
                Constants.Platforms.Epic => ("egs", "epic:"),
                Constants.Platforms.UbisoftConnect => ("uplay", "ubi_"),
                Constants.Platforms.BattleNet => ("bnet", "bnet_"),
                _ => ("", "")
            };
            string? gridPath = !game.IsManual && platform.Length > 0 &&
                game.Id.StartsWith(prefix, StringComparison.Ordinal) && game.Id.Length > prefix.Length
                ? $"{platform}/{Uri.EscapeDataString(game.Id[prefix.Length..])}"
                : null;
            string? alias = game.ArtworkTitleAlias;
            string[] titles = !string.IsNullOrWhiteSpace(alias) &&
                !string.Equals(NormalizeArtworkTitle(alias), NormalizeArtworkTitle(game.Name), StringComparison.OrdinalIgnoreCase)
                ? [alias, game.Name]
                : [game.Name];
            return (gridPath, titles);
        }

        private static async Task<bool> IsUsableBannerAsync(string url, CancellationToken ct)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            {
                return false;
            }

            var result = await GameImageBitmapCache.LoadAsync(url, ct);
            if (result.Status == GameImageLoadStatus.TemporaryFailure)
            {
                throw new HttpRequestException("Das Banner konnte vorübergehend nicht geladen werden.");
            }
            return result.Bitmap is { } bitmap &&
                   (double)bitmap.PixelWidth / bitmap.PixelHeight is >= 1.85 and <= 2.4;
        }

        internal static int? FindUniqueExactAppId(string json, string resultsProperty, string gameName)
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty(resultsProperty, out var results) ||
                results.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            string expected = NormalizeArtworkTitle(gameName);
            int? match = null;
            foreach (var result in results.EnumerateArray())
            {
                if (result.ValueKind != JsonValueKind.Object ||
                    !result.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String ||
                    !string.Equals(expected, NormalizeArtworkTitle(name.GetString()!), StringComparison.OrdinalIgnoreCase) ||
                    !result.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number ||
                    !id.TryGetInt32(out int appId) || appId <= 0)
                {
                    continue;
                }

                if (match.HasValue && match != appId)
                {
                    return null;
                }
                match = appId;
            }
            return match;
        }

        private static string NormalizeArtworkTitle(string title) =>
            string.Join(' ', title.Replace("™", "").Replace("®", "").Replace(':', ' ')
                .Replace(" - ", " ").Replace(" – ", " ").Replace(" — ", " ")
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        internal static string BuildSteamStoreSearchUrl(string gameName) =>
            $"https://store.steampowered.com/api/storesearch/?term={Uri.EscapeDataString(gameName)}&l=english&cc=US";

        /// <summary>
        /// Titelbild eines Steam-Titels. Verwendet wird dasselbe Bild, das der
        /// Steam-Scanner für installierte Spiele nutzt.
        /// </summary>
        internal static string BuildSteamHeaderImageUrl(int appId) =>
            $"https://cdn.cloudflare.steamstatic.com/steam/apps/{appId}/header.jpg";

        internal static List<CoverCandidate> ParseSteamGridDbGrids(string json)
        {
            var candidates = new List<CoverCandidate>();
            try
            {
                using var document = JsonDocument.Parse(json);
                if (!document.RootElement.TryGetProperty("data", out var grids) ||
                    grids.ValueKind != JsonValueKind.Array)
                {
                    return candidates;
                }

                foreach (var grid in grids.EnumerateArray())
                {
                    if (candidates.Count >= MaxSteamGridDbCovers)
                    {
                        break;
                    }

                    if (grid.TryGetProperty("url", out var url))
                    {
                        string? imageUrl = url.GetString();
                        if (!string.IsNullOrWhiteSpace(imageUrl))
                        {
                            candidates.Add(new CoverCandidate(imageUrl, "SteamGridDB"));
                        }
                    }
                }
            }
            catch (JsonException ex)
            {
                Logger.Error("SteamGridDB-Antwort konnte nicht gelesen werden", ex);
            }

            return candidates;
        }

        internal static List<CoverCandidate> ParseSteamStoreCovers(string json)
        {
            var candidates = new List<CoverCandidate>();
            try
            {
                using var document = JsonDocument.Parse(json);
                if (!document.RootElement.TryGetProperty("items", out var items) ||
                    items.ValueKind != JsonValueKind.Array)
                {
                    return candidates;
                }

                foreach (var item in items.EnumerateArray())
                {
                    if (candidates.Count >= MaxSteamStoreCovers)
                    {
                        break;
                    }

                    if (!item.TryGetProperty("id", out var id) || !id.TryGetInt32(out int appId))
                    {
                        continue;
                    }

                    string name = item.TryGetProperty("name", out var nameElement)
                        ? nameElement.GetString() ?? string.Empty
                        : string.Empty;

                    candidates.Add(new CoverCandidate(
                        BuildSteamHeaderImageUrl(appId),
                        string.IsNullOrWhiteSpace(name) ? "Steam" : $"Steam: {name}"));
                }
            }
            catch (JsonException ex)
            {
                Logger.Error("Steam-Suchantwort konnte nicht gelesen werden", ex);
            }

            return candidates;
        }

        private static bool TryReadSteamGridDbGameId(string json, out int gameId)
        {
            gameId = 0;
            try
            {
                using var document = JsonDocument.Parse(json);
                if (document.RootElement.TryGetProperty("data", out var data) &&
                    data.ValueKind == JsonValueKind.Array &&
                    data.GetArrayLength() > 0 &&
                    data[0].TryGetProperty("id", out var id))
                {
                    return id.TryGetInt32(out gameId);
                }
            }
            catch (JsonException ex)
            {
                Logger.Error("SteamGridDB-Suchantwort konnte nicht gelesen werden", ex);
            }

            return false;
        }
    }
}
