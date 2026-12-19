using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using GameLauncher.Models;
using GameLauncher.Services.Localization;

namespace GameLauncher.Services
{
    /// <summary>
    /// Handles loading, saving of the application configuration.
    /// Extracted from GameManager to follow Single Responsibility Principle.
    /// </summary>
    public class ConfigService : IDisposable
    {
        private const int MaxAutomaticSaveRetries = 3;
        private const double SaveRetryBackoffFactor = 2;
        private static readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };
        private readonly string _configPath;
        private readonly SqliteProfile _profile;
        internal string DatabasePath => Path.ChangeExtension(_configPath, ".db");
        private string LegacyBackupPath => _configPath + ".vor-sqlite.bak";
        internal DateTime? LastBackup => _profile.ReadBackupTime();

        internal void MarkBackupWritten()
        {
            lock (_saveSync)
                _profile.WriteBackupTime(DateTime.UtcNow);
        }

        internal bool IsProfileFile(string path)
        {
            string target = Path.GetFullPath(path);
            foreach (string reserved in new[] { _configPath, LegacyBackupPath, DatabasePath, DatabasePath + "-journal",
                DatabasePath + "-wal", DatabasePath + "-shm", _configPath + ".last-backup" })
            {
                if (string.Equals(target, Path.GetFullPath(reserved), StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }
        private readonly object _saveSync = new();
        private readonly object _configSync = new();
        private readonly Func<GameConfig, string> _serializeConfig;
        private readonly Func<DateTime> _utcNow;
        private readonly double _saveDebounceMs;
        private GameConfig _config;
        
        // Debouncing for config saves
        private readonly System.Timers.Timer _saveTimer;
        private bool _pendingSave;
        private long _saveVersion;
        private DateTime _saveNotBeforeUtc;
        private int _automaticSaveRetryCount;
        private bool _disposed;
        private bool _canOverwriteConfig = true;

        public GameConfig Config => _config;
        public string ConfigPath => _configPath;

        /// <summary>
        /// Führt eine zusammenhängende Änderung an der Konfiguration aus.
        /// Alle produktiven Änderungen müssen diesen Weg verwenden, damit die
        /// asynchrone Serialisierung keinen veränderlichen Dictionary-Zustand sieht.
        /// </summary>
        internal void UpdateConfig(Action<GameConfig> update)
        {
            ArgumentNullException.ThrowIfNull(update);

            lock (_configSync)
            {
                update(_config);
            }
        }

        /// <summary>
        /// Liest einen konsistenten Konfigurationsausschnitt.
        /// Rückgabewerte dürfen keine veränderlichen Referenzen aus der Konfiguration enthalten.
        /// </summary>
        internal T ReadConfig<T>(Func<GameConfig, T> read)
        {
            ArgumentNullException.ThrowIfNull(read);

            lock (_configSync)
            {
                return read(_config);
            }
        }

        public ConfigService() : this(null) { }

        internal ConfigService(
            string? configPathOverride,
            Func<GameConfig, string>? serializeConfig = null,
            double? saveDebounceMs = null,
            Func<DateTime>? utcNow = null)
        {
            _configPath = ResolveConfigPath(configPathOverride, ensureDirectory: true);
            _serializeConfig = serializeConfig ?? (config => JsonSerializer.Serialize(config, _jsonOptions));
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
            _saveDebounceMs = saveDebounceMs ?? Constants.Timings.ConfigSaveDebounceMs;

            _profile = new SqliteProfile(DatabasePath);
            _config = OpenProfile();
            
            // Initialize save debounce timer
            _saveTimer = new System.Timers.Timer(_saveDebounceMs);
            _saveTimer.AutoReset = false;
            _saveTimer.Elapsed += (_, _) => FlushPendingSave();
        }

        private GameConfig OpenProfile()
        {
            if (File.Exists(DatabasePath))
                return ParseConfig(_profile.Read(recoverInterruptedWrite: true));

            if (File.Exists(LegacyBackupPath))
                throw new InvalidDataException(DatabasePath);

            bool hasLegacy = File.Exists(_configPath);
            GameConfig config;
            try
            {
                config = hasLegacy ? ParseConfig(File.ReadAllText(_configPath)) : new GameConfig();
            }
            catch (JsonException ex)
            {
                Logger.Error("Altes Launcher-Profil konnte nicht gelesen werden", ex);
                if (!TryBackupInvalidConfig())
                    throw;
                config = new GameConfig();
            }

            string staging = DatabasePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                string legacyMarker = _configPath + ".last-backup";
                SqliteProfile.Create(staging, JsonSerializer.Serialize(config, _jsonOptions),
                    File.Exists(legacyMarker) ? File.GetLastWriteTimeUtc(legacyMarker) : null);
                File.Move(staging, DatabasePath);
            }
            finally
            {
                File.Delete(staging);
            }

            if (hasLegacy)
            {
                try { File.Move(_configPath, LegacyBackupPath); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Logger.Error("Die alte Konfiguration bleibt als Rückfallsicherung am bisherigen Pfad", ex);
                }
            }

            return config;
        }

        private static GameConfig ParseConfig(string json)
        {
            var config = JsonSerializer.Deserialize<GameConfig>(json) ?? throw new JsonException();
            // Ensure defaults for all collections to prevent NullReferenceExceptions
            config.SteamLibraryPaths ??= new List<string>();
            config.EpicLibraryPaths ??= new List<string>();
            config.XboxLibraryPaths ??= new List<string>();
            config.ManualGames ??= new List<Game>();
            config.Favorites ??= new HashSet<string>();
            config.LastPlayed ??= new Dictionary<string, DateTime>();
            config.PlayTime ??= new Dictionary<string, PlayTimeEntry>();
            config.PlayTimeByDay ??= new Dictionary<string, Dictionary<string, int>>();
            config.IgnoredProcesses ??= new List<string>();
            config.UISettings ??= new UISettings();
            config.HiddenGames ??= new HashSet<string>();
            config.ImageOverrides ??= new Dictionary<string, string>();
            config.GameTags ??= new Dictionary<string, List<string>>();
            NormalizeConfig(config);

            return config;
        }

        /// <summary>
        /// Queues a debounced save. Multiple rapid calls are batched.
        /// </summary>
        public void SaveConfig()
        {
            lock (_saveSync)
            {
                if (_disposed || !_canOverwriteConfig)
                {
                    return;
                }

                _pendingSave = true;
                _saveVersion++;
                _automaticSaveRetryCount = 0;
                ScheduleSaveTimer(_saveDebounceMs);
            }
        }
        
        /// <summary>
        /// Saves the configuration immediately, bypassing the debounce timer.
        /// </summary>
        public void SaveConfigImmediate(GameConfig config)
        {
            ArgumentNullException.ThrowIfNull(config);

            lock (_saveSync)
            {
                if (_disposed || !_canOverwriteConfig)
                {
                    return;
                }

                _saveVersion++;
                bool savesCurrentConfig = ReferenceEquals(config, _config);
                if (savesCurrentConfig)
                {
                    _pendingSave = true;
                    _automaticSaveRetryCount = 0;
                    _saveTimer.Stop();
                }

                string? json = savesCurrentConfig
                    ? TrySerializeCurrentConfig()
                    : TrySerializeConfig(config);
                if (json == null || !TryWriteSerializedConfig(json))
                {
                    if (savesCurrentConfig)
                    {
                        ScheduleSaveRetry();
                    }
                    return;
                }

                if (savesCurrentConfig)
                {
                    _pendingSave = false;
                    _automaticSaveRetryCount = 0;
                }
            }
        }

        internal bool TrySaveSettings(GameConfig settings)
        {
            lock (_saveSync)
            {
                if (_disposed || !_canOverwriteConfig)
                {
                    return false;
                }

                lock (_configSync)
                {
                    var candidate = _config.WithEditableSettings(settings);
                    string? json = TrySerializeConfig(candidate);
                    if (json == null || !TryWriteSerializedConfig(json))
                    {
                        return false;
                    }

                    _config.CopyEditableSettingsFrom(candidate);
                }

                // Ein bereits serialisierter Hintergrundstand darf die Datei
                // nach dem Speichern nicht wieder mit alten Einstellungen ersetzen.
                _saveVersion++;
                _pendingSave = false;
                _automaticSaveRetryCount = 0;
                _saveTimer.Stop();
                return true;
            }
        }

        private string? TrySerializeConfig(GameConfig config)
        {
            try
            {
                return _serializeConfig(config);
            }
            catch (Exception ex)
            {
                Logger.Error("Konfiguration konnte nicht serialisiert werden", ex);
                return null;
            }
        }

        internal string? TrySerializeCurrentConfig()
        {
            lock (_configSync)
            {
                return TrySerializeConfig(_config);
            }
        }

        private bool TryWriteSerializedConfig(string json)
        {
            try
            {
                _profile.Write(json);

                Logger.Log("Konfiguration wurde atomar gespeichert.");
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error("Konfiguration konnte nicht atomar gespeichert werden", ex);
                return false;
            }
        }

        internal void FlushPendingSave()
        {
            _saveTimer.Stop();
            long versionToSave;
            lock (_saveSync)
            {
                if (_disposed || !_pendingSave || !_canOverwriteConfig)
                {
                    return;
                }

                double remainingDelayMs = (_saveNotBeforeUtc - _utcNow()).TotalMilliseconds;
                if (remainingDelayMs > 0)
                {
                    StartSaveTimer(remainingDelayMs);
                    return;
                }

                versionToSave = _saveVersion;
            }

            // Die potenziell teure Serialisierung läuft auf dem Timer-Thread und
            // blockiert dadurch keine normalen SaveConfig()-Aufrufer.
            string? json = TrySerializeCurrentConfig();

            lock (_saveSync)
            {
                if (_disposed || !_pendingSave || !_canOverwriteConfig)
                {
                    return;
                }

                if (versionToSave != _saveVersion)
                {
                    RestartSaveTimerForDueTime();
                    return;
                }

                if (json != null && TryWriteSerializedConfig(json))
                {
                    _pendingSave = false;
                    _automaticSaveRetryCount = 0;
                }
                else
                {
                    ScheduleSaveRetry();
                }
            }
        }

        private void ScheduleSaveRetry()
        {
            if (_automaticSaveRetryCount >= MaxAutomaticSaveRetries)
            {
                _saveTimer.Stop();
                Logger.Log(
                    "Konfiguration konnte nach mehreren Versuchen nicht gespeichert werden; " +
                    "ein neuer Versuch erfolgt bei der nächsten Änderung.");
                return;
            }

            _automaticSaveRetryCount++;
            double retryDelayMs = _saveDebounceMs * Math.Pow(
                SaveRetryBackoffFactor,
                _automaticSaveRetryCount - 1);
            ScheduleSaveTimer(retryDelayMs);
        }

        private void ScheduleSaveTimer(double delayMs)
        {
            _saveNotBeforeUtc = _utcNow().AddMilliseconds(delayMs);
            StartSaveTimer(delayMs);
        }

        private void RestartSaveTimerForDueTime()
        {
            double remainingDelayMs = Math.Max(
                1,
                (_saveNotBeforeUtc - _utcNow()).TotalMilliseconds);
            StartSaveTimer(remainingDelayMs);
        }

        private void StartSaveTimer(double delayMs)
        {
            _saveTimer.Stop();
            _saveTimer.Interval = Math.Max(1, delayMs);
            _saveTimer.Start();
        }

        internal bool IsSaveTimerEnabled => _saveTimer.Enabled;

        internal int AutomaticSaveRetryCount => _automaticSaveRetryCount;

        public static string GetStoredLanguageCode(string? configPathOverride = null)
        {
            string configPath = ResolveConfigPath(configPathOverride, ensureDirectory: false);

            string databasePath = Path.ChangeExtension(configPath, ".db");
            if (!File.Exists(configPath) && !File.Exists(databasePath))
            {
                return "en";
            }

            try
            {
                string json = File.Exists(databasePath)
                    ? new SqliteProfile(databasePath).Read()
                    : File.ReadAllText(configPath);
                var config = JsonSerializer.Deserialize<GameConfig>(json);
                var languageCode = config?.UISettings?.LanguageCode;
                return string.Equals(languageCode, "de", StringComparison.OrdinalIgnoreCase) ? "de" : "en";
            }
            catch
            {
                return "en";
            }
        }

        public void Dispose()
        {
            lock (_saveSync)
            {
                if (_disposed)
                {
                    return;
                }

                _saveTimer.Stop();
                if (_pendingSave && _canOverwriteConfig)
                {
                    string? json = TrySerializeCurrentConfig();
                    if (json != null && TryWriteSerializedConfig(json))
                    {
                        _pendingSave = false;
                    }
                }

                _disposed = true;
                _saveTimer.Dispose();
            }
        }

        /// <summary>
        /// Sichert den aktuellen Speicherstand und ersetzt die Datei durch die
        /// bereits geprüfte Sicherung. Austausch und Schreibstopp verwenden
        /// dieselbe Sperre wie alle regulären Speichervorgänge.
        /// </summary>
        internal bool TryImportConfig(string json)
        {
            lock (_saveSync)
            {
                if (_disposed || !_canOverwriteConfig)
                {
                    return false;
                }

                string? currentJson = TrySerializeCurrentConfig();
                if (currentJson == null)
                {
                    return false;
                }

                try
                {
                    string timestamp = DateTime.Now.ToString("yyyyMMdd-HHmmssfff");
                    string backupPath = $"{_configPath}.vor-import-{timestamp}.bak";
                    using var backup = new StreamWriter(new FileStream(
                        backupPath, FileMode.CreateNew, FileAccess.Write, FileShare.None));
                    backup.Write(currentJson);
                }
                catch (Exception ex)
                {
                    Logger.Error("Aktuelle Konfiguration konnte vor dem Import nicht gesichert werden", ex);
                    return false;
                }

                // Denselben geprüften Inhalt schreiben, statt die Quelldatei erneut
                // zu lesen. Der vorhandene atomare Schreibweg setzt auch das Datum.
                if (!TryWriteSerializedConfig(json))
                {
                    return false;
                }

                _saveTimer.Stop();
                _pendingSave = false;
                _canOverwriteConfig = false;
                return true;
            }
        }

        private bool TryBackupInvalidConfig()
        {
            try
            {
                string timestamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff");
                string backupPath = $"{_configPath}.invalid-{timestamp}.bak";
                File.Copy(_configPath, backupPath, overwrite: false);
                Logger.Log($"Ungültige Konfiguration wurde gesichert: {backupPath}");
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error(
                    "Ungültige Konfiguration konnte nicht gesichert werden; automatisches Überschreiben wurde deaktiviert",
                    ex);
                return false;
            }
        }

        private static void NormalizeConfig(GameConfig config)
        {
            config.Theme = Constants.UI.NormalizeThemeKey(config.Theme);

            config.UISettings.CardSizeString = config.UISettings.CardSize switch
            {
                CardSize.Small => "Small",
                CardSize.Large => "Large",
                _ => "Medium"
            };

            config.UISettings.ViewModeString = config.UISettings.ViewMode switch
            {
                ViewMode.List => "List",
                _ => "Cards"
            };

            config.UISettings.LanguageCode = string.Equals(config.UISettings.LanguageCode, "de", StringComparison.OrdinalIgnoreCase)
                ? "de"
                : "en";

            config.UISettings.LibraryFilter = LibraryFilterService.NormalizeFilterKey(config.UISettings.LibraryFilter);

            // Beim Spielen räumt jeder Erfassungsschritt den Verlauf auf. Wer eine
            // Weile nicht spielt, hätte sonst Tage außerhalb der 14 Tage in der
            // Datei stehen, bis wieder ein Spiel läuft.
            PlayTimeHistory.RemoveExpired(config.PlayTimeByDay, DateTime.Today);
        }

        private static string ResolveConfigPath(string? configPathOverride, bool ensureDirectory)
        {
            if (!string.IsNullOrWhiteSpace(configPathOverride))
            {
                if (ensureDirectory)
                {
                    var configDirectory = Path.GetDirectoryName(configPathOverride);
                    if (!string.IsNullOrWhiteSpace(configDirectory) && !Directory.Exists(configDirectory))
                    {
                        Directory.CreateDirectory(configDirectory);
                    }
                }

                return configPathOverride;
            }

            string appDataDir = AppPaths.GetDocumentsRoot();
            if (ensureDirectory && !Directory.Exists(appDataDir))
            {
                Directory.CreateDirectory(appDataDir);
            }
            return Path.Combine(appDataDir, "game_launcher_config.json");
        }
    }
}
