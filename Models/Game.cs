using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using GameLauncher.Core;
using GameLauncher.Services.Localization;

namespace GameLauncher.Models
{
    public class Game : ObservableObject
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = "";

        private string _name = "";

        // Meldet Änderungen, damit eine umbenannte Karte in der virtualisierten
        // Bibliothek auch dann den neuen Namen zeigt, wenn ihr Container
        // wiederverwendet wird.
        [JsonPropertyName("name")]
        public string Name
        {
            get => _name;
            set
            {
                if (SetProperty(ref _name, value ?? ""))
                {
                    AutomaticImageUrl = "";
                    OnPropertyChanged(nameof(DisplayName));
                }
            }
        }

        [JsonPropertyName("platform")]
        public string Platform { get; set; } = ""; // Steam, Xbox, Battle.net, etc.

        [JsonPropertyName("path")]
        public string Path { get; set; } = ""; // Path to exe or URI

        [JsonPropertyName("args")]
        public string Args { get; set; } = "";

        [JsonPropertyName("working_directory")]
        public string WorkingDirectory { get; set; } = "";

        [JsonPropertyName("install_directory")]
        public string InstallDirectory { get; set; } = ""; // Directory to monitor for playtime

        [JsonPropertyName("executable_name")]
        public string ExecutableName { get; set; } = ""; // Specific process name to track (optional, high priority)

        [JsonPropertyName("source")]
        public string Source { get; set; } = ""; // e.g. "Steam", "Manual"

        [JsonPropertyName("launch_type")]
        public string LaunchType { get; set; } = "exe"; // "exe" or "uri"

        [JsonPropertyName("is_manual")]
        public bool IsManual { get; set; } = false;

        private string _imageUrl = "";
        private string? _resolvedImageUrl;

        [JsonPropertyName("image_url")]
        public string ImageUrl 
        { 
            get => _resolvedImageUrl ??= ResolveImageUrl(_imageUrl);
            set
            {
                if (string.Equals(_imageUrl, value, StringComparison.Ordinal))
                {
                    return;
                }

                _imageUrl = value;
                _resolvedImageUrl = null; // Invalidate cache
                AutomaticImageUrl = "";
                OnPropertyChanged();
            }
        }

        private string _automaticImageUrl = "";

        [JsonIgnore]
        internal string? StoreBannerUrl { get; init; }

        [JsonIgnore]
        internal string? ArtworkTitleAlias { get; init; }

        [JsonIgnore]
        public string AutomaticImageUrl
        {
            get => _automaticImageUrl;
            internal set => SetProperty(ref _automaticImageUrl, value);
        }

        private static string ResolveImageUrl(string raw)
        {
            if (string.IsNullOrEmpty(raw) || raw.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                return raw;

            if (!System.IO.Path.IsPathRooted(raw))
                return System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, raw);

            return raw;
        }
        
        // UI Helper properties that might be ignored in JSON but useful for binding
        [JsonIgnore]
        public string DisplayName => Name;

        [JsonIgnore]
        public string LocalizedDescription =>
            string.IsNullOrWhiteSpace(Description)
                ? LocalizationService.Instance.Get("Details.NoDescription")
                : Description;

        private bool _isFavorite;
        [JsonIgnore]
        public bool IsFavorite
        {
            get => _isFavorite;
            set => SetProperty(ref _isFavorite, value);
        }

        private bool _isHidden;
        [JsonIgnore]
        public bool IsHidden
        {
            get => _isHidden;
            set => SetProperty(ref _isHidden, value);
        }

        private List<string> _tags = new List<string>();
        [JsonIgnore]
        public List<string> Tags
        {
            get => _tags;
            set => SetProperty(ref _tags, value ?? new List<string>());
        }

        private string _description = "";
        private string _publisher = "";
        private string _developer = "";
        private string _releaseDate = "";
        private List<string> _genres = new List<string>();

        // Extended Metadata
        [JsonPropertyName("description")]
        public string Description
        {
            get => _description;
            set
            {
                if (SetProperty(ref _description, value ?? ""))
                {
                    OnPropertyChanged(nameof(LocalizedDescription));
                }
            }
        }

        [JsonPropertyName("publisher")]
        public string Publisher
        {
            get => _publisher;
            set => SetProperty(ref _publisher, value ?? "");
        }

        [JsonPropertyName("developer")]
        public string Developer
        {
            get => _developer;
            set => SetProperty(ref _developer, value ?? "");
        }

        [JsonPropertyName("release_date")]
        public string ReleaseDate
        {
            get => _releaseDate;
            set => SetProperty(ref _releaseDate, value ?? "");
        }

        [JsonPropertyName("genres")]
        public List<string> Genres
        {
            get => _genres;
            set => SetProperty(ref _genres, value ?? new List<string>());
        }

        private int _playTime;
        private string? _cachedDisplayPlayTime;

        /// <summary>
        /// Play time in seconds.
        /// </summary>
        [JsonIgnore]
        public int PlayTime
        {
            get => _playTime;
            set 
            { 
                if (_playTime != value) 
                { 
                    _playTime = value;
                    _cachedDisplayPlayTime = null;
                    OnPropertyChanged(); 
                    OnPropertyChanged(nameof(DisplayPlayTime));
                } 
            }
        }

        private DateTime? _lastPlayed;
        [JsonIgnore]
        public DateTime? LastPlayed
        {
            get => _lastPlayed;
            set
            {
                if (_lastPlayed != value)
                {
                    _lastPlayed = value;
                    _cachedDisplayPlayTime = null;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(DisplayPlayTime));
                }
            }
        }

        /// <summary>
        /// Gibt an, ob für dieses Spiel eine Spielzeit gemessen werden kann.
        /// Die Zuordnung erfolgt über den laufenden Prozess: Spiele der Plattformen
        /// werden über ihr Installationsverzeichnis erkannt, manuelle Einträge über
        /// ihren Programmpfad. Ein manueller Eintrag, der nur eine Adresse startet,
        /// besitzt keinen zuordenbaren Prozess.
        /// Ebenso ausgenommen sind Einträge, deren Programmdatei ein Launcher ist:
        /// Sie starten das Spiel über den Client und laufen als dessen Prozess, sind
        /// also nicht vom Client selbst zu unterscheiden. Gemessen würde sonst die
        /// Laufzeit des ohnehin im Hintergrund liegenden Launchers. Wer für einen
        /// solchen Eintrag doch messen will, trägt den Prozessnamen des Spiels in
        /// <see cref="ExecutableName"/> ein; dann gilt wieder die Zuordnung darüber.
        /// Diese Eigenschaft ist die gemeinsame Grundlage für die Prozesszuordnung
        /// und die Anzeige, damit beide dieselbe Aussage treffen.
        /// </summary>
        [JsonIgnore]
        public bool SupportsPlayTimeTracking =>
            !IsManual
            || (string.Equals(LaunchType, "exe", StringComparison.OrdinalIgnoreCase)
                && (!string.IsNullOrWhiteSpace(ExecutableName)
                    || !Constants.Launchers.IsLauncherExecutable(Path)));

        [JsonIgnore]
        public string DisplayPlayTime => _cachedDisplayPlayTime ??= FormatPlayTime();

        private string FormatPlayTime()
        {
            var localization = LocalizationService.Instance;

            if (_playTime > 0)
            {
                return FormatDuration(_playTime);
            }

            if (_lastPlayed != null)
            {
                // Ohne Spielzeit ist nur der Start belegt. Ob die Sitzung kürzer als ein
                // Erfassungsintervall war oder das Spiel nie einem Prozess zugeordnet
                // wurde, lässt sich nicht unterscheiden; eine Dauer wird daher nicht genannt.
                return localization.Get(SupportsPlayTimeTracking
                    ? "Details.StartedNoPlayTime"
                    : "Details.StartedOnly");
            }

            return localization.Get("Details.NeverPlayed");
        }

        /// <summary>
        /// Eine Spieldauer in der aktuellen Sprache, etwa "2 Std. 15 Min.".
        /// </summary>
        public static string FormatDuration(int totalSeconds)
        {
            var localization = LocalizationService.Instance;
            int totalMinutes = totalSeconds / 60;
            int hours = totalMinutes / 60;
            int minutes = totalMinutes % 60;
            int seconds = totalSeconds % 60;

            if (hours > 0)
                return localization.Format("Details.DurationHoursMinutes", hours, minutes);
            if (minutes > 0)
                return localization.Format("Details.DurationMinutesSeconds", minutes, seconds);
            return localization.Format("Details.DurationSeconds", seconds);
        }

        public void RefreshLocalizedProperties()
        {
            _cachedDisplayPlayTime = null;
            OnPropertyChanged(nameof(DisplayPlayTime));
            OnPropertyChanged(nameof(LocalizedDescription));
        }
    }
}
