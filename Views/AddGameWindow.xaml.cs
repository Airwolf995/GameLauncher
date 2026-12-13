using Microsoft.Win32;
using System.IO;
using System.Windows;
using GameLauncher.Services.Localization;

namespace GameLauncher
{
    public partial class AddGameWindow : Window
    {
        protected override void OnSourceInitialized(System.EventArgs e)
        {
            base.OnSourceInitialized(e);
            Services.DarkModeHelper.EnableDarkTitleBar(this);
        }

        public string GameName => NameBox.Text;
        public string GamePath => PathBox.Text;
        public string GameArgs => ArgsBox.Text;
        public string GameWorkingDirectory { get; private set; } = "";
        public string GameCoverPath { get; private set; } = "";

        private Services.MetadataService _metadataService;
        private string _pendingCoverUrl = "";
        private bool _isClosed;
        private readonly LocalizationService _localization = LocalizationService.Instance;

        protected override void OnClosed(System.EventArgs e)
        {
            _isClosed = true;
            base.OnClosed(e);
        }

        public AddGameWindow(string apiKey = "")
        {
            InitializeComponent();
            PathBox.TextChanged += (_, _) => GameWorkingDirectory = "";
            _metadataService = new Services.MetadataService(apiKey);

            // Ohne SteamGridDB-Schlüssel bleibt die Suche nutzbar: sie greift dann
            // allein auf die öffentliche Steam-Suche zurück.
            if (string.IsNullOrEmpty(apiKey))
            {
                SearchCoverButton.ToolTip = _localization.Get("AddGame.SteamOnlySearchTooltip");
            }
        }

        /// <summary>
        /// Öffnet das Fenster zum Bearbeiten eines vorhandenen Spiels mit
        /// vorausgefüllten Feldern.
        /// </summary>
        public AddGameWindow(string apiKey, Models.Game gameToEdit)
            : this(apiKey)
        {
            Title = _localization.Get("EditGame.Title");
            HeaderText.Text = _localization.Get("EditGame.Title");
            NameBox.Text = gameToEdit.Name;
            PathBox.Text = gameToEdit.Path;
            GameWorkingDirectory = gameToEdit.WorkingDirectory;
            ArgsBox.Text = gameToEdit.Args;
        }

        private void Browse_Click(object sender, RoutedEventArgs e) => SelectGameFile();

        internal void SelectGameFile()
        {
            var dialog = new OpenFileDialog
            {
                Filter = _localization.Get("AddGame.BrowseFilter")
            };

            if (dialog.ShowDialog(this) == true)
            {
                PathBox.Text = dialog.FileName;
                GameWorkingDirectory = "";
                if (string.IsNullOrWhiteSpace(NameBox.Text))
                {
                    NameBox.Text = Path.GetFileNameWithoutExtension(dialog.FileName);
                }
            }
        }

        private void Window_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = TryGetDroppedFile(e, out _) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void Window_Drop(object sender, DragEventArgs e)
        {
            if (!TryGetDroppedFile(e, out string filePath))
            {
                return;
            }

            e.Handled = true;

            // Verknüpfungen auf ihr Ziel auflösen, damit Pfad und Argumente
            // dem tatsächlich gestarteten Programm entsprechen.
            if (filePath.EndsWith(".lnk", System.StringComparison.OrdinalIgnoreCase))
            {
                var target = Services.Scanners.ShortcutResolver.TryResolve(filePath);
                if (target == null)
                {
                    ModernMessageWindow.Show(
                        _localization.Get("AddGame.DropResolveFailed"),
                        _localization.Get("Common.Warning"),
                        ModernMessageWindow.ModernMessageButton.OK,
                        this);
                    return;
                }

                PathBox.Text = target.TargetPath;
                GameWorkingDirectory = target.WorkingDirectory;
                if (string.IsNullOrWhiteSpace(ArgsBox.Text))
                {
                    ArgsBox.Text = target.Arguments;
                }
            }
            else
            {
                PathBox.Text = filePath;
                GameWorkingDirectory = "";
            }

            if (string.IsNullOrWhiteSpace(NameBox.Text))
            {
                NameBox.Text = Path.GetFileNameWithoutExtension(filePath);
            }
        }

        /// <summary>
        /// Liefert die erste gezogene Datei, sofern es sich um ein Programm oder
        /// eine Verknüpfung handelt.
        /// </summary>
        private static bool TryGetDroppedFile(DragEventArgs e, out string filePath)
        {
            filePath = "";
            if (!e.Data.GetDataPresent(DataFormats.FileDrop) ||
                e.Data.GetData(DataFormats.FileDrop) is not string[] files)
            {
                return false;
            }

            foreach (string file in files)
            {
                if (file.EndsWith(".exe", System.StringComparison.OrdinalIgnoreCase) ||
                    file.EndsWith(".lnk", System.StringComparison.OrdinalIgnoreCase))
                {
                    filePath = file;
                    return true;
                }
            }

            return false;
        }

        private async void Save_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(GameName) || string.IsNullOrWhiteSpace(GamePath))
            {
                ModernMessageWindow.Show(_localization.Get("AddGame.ValidationBody"), _localization.Get("Common.Error"), ModernMessageWindow.ModernMessageButton.OK, this);
                return;
            }
            
            // Download cover if one was found during search
            if (!string.IsNullOrEmpty(_pendingCoverUrl))
            {
                try
                {
                    string? localPath = await _metadataService.DownloadImageAsync(_pendingCoverUrl, GameName);
                    // Abbrechen und das Schließen über die Titelleiste bleiben
                    // während des Downloads möglich. Der geschlossene Dialog
                    // darf anschließend weder verändert noch bestätigt werden.
                    if (_isClosed)
                    {
                        return;
                    }

                    if (localPath != null)
                    {
                        GameCoverPath = localPath;
                    }
                }
                catch (System.Exception ex)
                {
                    if (_isClosed)
                    {
                        return;
                    }

                    ModernMessageWindow.Show(_localization.Format("AddGame.CoverDownloadError", ex.Message), _localization.Get("Common.Warning"), ModernMessageWindow.ModernMessageButton.OK, this);
                }
            }
            
            DialogResult = true;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }

        private void SearchCover_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(NameBox.Text))
            {
                ModernMessageWindow.Show(_localization.Get("AddGame.NameRequiredBody"), _localization.Get("Common.Info"), ModernMessageWindow.ModernMessageButton.OK, this);
                return;
            }

            // Die Auswahl mit Vorschau ersetzt die frühere Übernahme des ersten
            // Suchergebnisses ohne Ansicht.
            var picker = new CoverPickerWindow(_metadataService, NameBox.Text) { Owner = this };
            if (picker.ShowDialog() != true || picker.SelectedCover == null)
            {
                return;
            }

            _pendingCoverUrl = picker.SelectedCover.ImageUrl;
            SearchCoverButton.Content = _localization.Get("AddGame.CoverFoundButton");
            SearchCoverButton.Style = (Style)FindResource("PrimaryButton");
        }
    }
}
