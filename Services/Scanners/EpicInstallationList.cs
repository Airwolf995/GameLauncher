using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using GameLauncher.Models;

namespace GameLauncher.Services.Scanners;

internal static class EpicInstallationList
{
    private const string FileName = "installations.jsonl";

    internal static string DefaultDataPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "com.epicgames.eglv2");

    internal static bool IsAvailable() => File.Exists(Path.Combine(DefaultDataPath, FileName));

    internal static (List<Game> Games, HashSet<string> RemovedGameIds, bool HasReadErrors) Scan(
        string dataPath, CancellationToken ct)
    {
        var games = new List<Game>();
        var removedGameIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string listPath = Path.Combine(dataPath, FileName);
        if (!Directory.Exists(dataPath))
            return (games, removedGameIds, false);

        bool hasReadErrors = false;
        try
        {
            var installations = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in File.ReadLines(listPath))
            {
                ct.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                try
                {
                    using var document = JsonDocument.Parse(line);
                    var entry = document.RootElement;
                    if (entry.ValueKind != JsonValueKind.Object ||
                        ReadString(entry, "installationId") is not { Length: > 0 } installationId)
                        continue;

                    if (entry.TryGetProperty("deleted", out var deleted) && deleted.ValueKind == JsonValueKind.True)
                    {
                        installations.Remove(installationId, out var previous);
                        string? artifact = ReadString(entry, "artifactId") ??
                            (previous.ValueKind == JsonValueKind.Object ? ReadString(previous, "artifactId") : null);
                        if (!string.IsNullOrWhiteSpace(artifact))
                            removedGameIds.Add($"epic:{artifact}");
                    }
                    else if (entry.TryGetProperty("complete", out var complete) && complete.ValueKind == JsonValueKind.True)
                    {
                        // Ein unvollständiges Update ersetzt die zuletzt installierte Version erst nach Abschluss.
                        installations[installationId] = entry.Clone();
                    }
                }
                catch (JsonException ex)
                {
                    hasReadErrors = true;
                    Logger.Error("Epic-Installationseintrag konnte nicht gelesen werden", ex);
                }
            }

            var catalog = ReadCatalog(dataPath);
            foreach (var entry in installations.Values)
            {
                ct.ThrowIfCancellationRequested();
                if (entry.TryGetProperty("parentInstallationId", out _) ||
                    (entry.TryGetProperty("isFab", out var isFab) && isFab.ValueKind == JsonValueKind.True))
                    continue;

                string? appNamespace = ReadString(entry, "namespace");
                string? itemId = ReadString(entry, "itemId");
                string? artifactId = ReadString(entry, "artifactId");
                string? directory = ReadString(entry, "dir");
                string? executable = ReadString(entry, "launchExecutable");
                if (!string.Equals(ReadString(entry, "platform"), "Windows", StringComparison.OrdinalIgnoreCase) ||
                    string.IsNullOrWhiteSpace(appNamespace) || appNamespace.Equals("ue", StringComparison.OrdinalIgnoreCase) ||
                    string.IsNullOrWhiteSpace(itemId) || string.IsNullOrWhiteSpace(artifactId) ||
                    string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(executable))
                    continue;

                string executablePath = Path.Combine(directory, executable);
                if (!File.Exists(executablePath))
                    continue;

                string launchId = Uri.EscapeDataString($"{appNamespace}:{itemId}:{artifactId}");
                var storeItem = catalog.GetValueOrDefault(itemId);
                games.Add(new Game
                {
                    Id = $"epic:{artifactId}",
                    Name = storeItem.Title ?? Path.GetFileNameWithoutExtension(executable),
                    StoreBannerUrl = storeItem.Banner,
                    Platform = Constants.Platforms.Epic,
                    Source = "Epic Library",
                    Path = $"com.epicgames.launcher://apps/{launchId}?action=launch&silent=true",
                    LaunchType = "uri",
                    ImageUrl = IconExtractor.GetIconFromExe(executablePath, $"epic_{artifactId}"),
                    InstallDirectory = directory
                });
            }
        }
        catch (FileNotFoundException)
        {
            return (games, removedGameIds, hasReadErrors);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Error("Epic-Installationsliste konnte nicht gelesen werden", ex);
            hasReadErrors = true;
        }

        return (games, removedGameIds, hasReadErrors);
    }

    private static Dictionary<string, (string? Title, string? Banner)> ReadCatalog(string dataPath)
    {
        var catalog = new Dictionary<string, (string?, string?)>(StringComparer.OrdinalIgnoreCase);
        string catalogPath = Path.Combine(dataPath, "cache", "prod", "catalog-cache.json");
        try
        {
            using var stream = File.OpenRead(catalogPath);
            using var document = JsonDocument.Parse(stream);
            if (document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Object)
            {
                foreach (var entry in items.EnumerateObject())
                {
                    if (entry.Value.ValueKind == JsonValueKind.Object &&
                        entry.Value.TryGetProperty("item", out var item) && item.ValueKind == JsonValueKind.Object)
                        catalog[entry.Name] = (ReadString(item, "title"), ReadBanner(item));
                }
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // Ohne Katalog bleibt der Name der Startdatei verfügbar.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Logger.Error("Lokaler Epic-Spielekatalog konnte nicht gelesen werden", ex);
        }

        return catalog;
    }

    private static string? ReadBanner(JsonElement item)
    {
        if (!item.TryGetProperty("keyImages", out var images) || images.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var image in images.EnumerateArray())
        {
            if (image.ValueKind == JsonValueKind.Object && ReadString(image, "type") == "DieselGameBox" &&
                ReadString(image, "url") is { Length: > 0 } url)
                return url;
        }

        return null;
    }

    private static string? ReadString(JsonElement entry, string name) =>
        entry.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
