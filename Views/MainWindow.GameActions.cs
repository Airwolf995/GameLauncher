using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using GameLauncher.Controls;
using GameLauncher.Models;
using GameLauncher.Services;
using GameLauncher.Services.GameManagement;

namespace GameLauncher
{
    /// <summary>
    /// Aktionen an einzelnen Spielen: hinzufügen, importieren, starten,
    /// bearbeiten, ausblenden und löschen sowie die Detailansicht.
    /// </summary>
    public partial class MainWindow
    {
        private async void AddGame_Click(object sender, RoutedEventArgs e)
        {
            string apiKey = _gameManager.Config.UISettings.SteamGridDbApiKey;
            var dialog = new AddGameWindow(apiKey) { Owner = this };
            if (dialog.ShowDialog() == true)
            {
                // Add game in manager but don't trigger the global event (that would cause a full reload/re-animation)
                var newGame = _gameManager.AddManualGame(dialog.GameName, dialog.GamePath, dialog.GameArgs, notifyUI: false, workingDirectory: dialog.GameWorkingDirectory);
                
                bool coverSaved = string.IsNullOrEmpty(dialog.SelectedCoverSource) ||
                    await _gameManager.SetGameImageAsync(newGame, dialog.SelectedCoverSource, notifyUI: false);

                // Add to our main collection instantly via ViewModel
                _viewModel.Games.Add(newGame);
                
                await _viewModel.RebuildLibraryViewAsync();
                ShowStatus(_localization.Get("Main.StatusGameAdded"));
                if (!coverSaved)
                    ShowActionError(_localization.Get("Main.GameAddedCoverFailed"));
                Logger.Log("User added a manual game. Added instantly to list.");
                
                // Refresh instantly so the new item (Opacity 0) becomes visible immediately
                RefreshList(instant: true);
                _ = _viewModel.RefreshAutomaticArtworkAsync();
            }
        }

        private async void ImportGames_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new ImportGamesWindow(_viewModel.Games) { Owner = this };
            if (dialog.ShowDialog() != true || dialog.SelectedCandidates.Count == 0)
            {
                return;
            }

            // Wie beim manuellen Hinzufügen ohne globales Event arbeiten, damit die
            // Bibliothek nicht komplett neu geladen und animiert wird. Das Übernehmen
            // liest je Spiel das Symbol aus der Programmdatei und läuft deshalb
            // außerhalb des UI-Threads.
            var candidates = dialog.SelectedCandidates;
            var addedGames = await Task.Run(() => candidates
                .Select(candidate => _gameManager.AddManualGame(
                    candidate.Name,
                    candidate.TargetPath,
                    candidate.Arguments,
                    notifyUI: false,
                    workingDirectory: candidate.WorkingDirectory))
                .ToList());

            foreach (var game in addedGames)
            {
                _viewModel.Games.Add(game);
            }

            await _viewModel.RebuildLibraryViewAsync();
            ShowStatus(_localization.Format("Main.StatusGamesImported", dialog.SelectedCandidates.Count));
            Logger.Log($"{dialog.SelectedCandidates.Count} Spiel(e) über Verknüpfungen importiert.");

            RefreshList(instant: true);
            _ = _viewModel.RefreshAutomaticArtworkAsync();
        }

        private void GameCard_Click(object sender, RoutedEventArgs e)
        {
            if (TryGetGameFromSender(sender, out Game? game))
            {
                OpenGameDetails(game!);
            }
        }

        private void GameTile_Click(object sender, MouseButtonEventArgs e)
        {
            if (!TryGetGameFromSender(sender, out Game? game))
            {
                return;
            }

            OpenGameDetails(game!);
            e.Handled = true;
        }

        private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Tab && Keyboard.Modifiers == ModifierKeys.None && GameListControl.Items.Count > 0)
            {
                object first = GameListControl.Items[0];
                e.Handled = FocusLibraryGame(first, first is GameRow row ? row.Games[0] : null);
            }
        }

        private void GameListControl_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.OriginalSource is not FrameworkElement { DataContext: Game current }) return;

            if (e.Key == Key.Tab && Keyboard.Modifiers == ModifierKeys.Shift)
            {
                e.Handled = SearchBox.Focus();
                return;
            }

            if (e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down)) return;
            var items = GameListControl.Items;
            if (items.Count == 0) return;

            if (items[0] is GameRow)
            {
                var rows = items.Cast<GameRow>().ToList();
                int row = rows.FindIndex(item => item.Games.Contains(current));
                if (row < 0) return;
                int column = rows[row].Games.ToList().IndexOf(current);
                if (e.Key == Key.Up) row = Math.Max(0, row - 1);
                if (e.Key == Key.Down) row = Math.Min(rows.Count - 1, row + 1);
                if (e.Key == Key.Left) column--;
                if (e.Key == Key.Right) column++;
                var target = rows[row];
                e.Handled = FocusLibraryGame(target, target.Games[Math.Clamp(column, 0, target.Games.Count - 1)]);
            }
            else if (e.Key is Key.Up or Key.Down)
            {
                int index = items.IndexOf(current);
                if (index < 0) return;
                int step = e.Key == Key.Up ? -1 : 1;
                e.Handled = FocusLibraryGame(items[Math.Clamp(index + step, 0, items.Count - 1)]);
            }
        }

        private bool FocusLibraryGame(object item, Game? card = null)
        {
            GameListControl.ScrollIntoView(item);
            GameListControl.UpdateLayout();
            if (GameListControl.ItemContainerGenerator.ContainerFromItem(item) is not ListBoxItem container) return false;
            if (card != null) return FindCard(container, card)?.Focus() == true;

            GameListControl.SelectedItem = item;
            return container.Focus();
        }

        private static FrameworkElement? FindCard(DependencyObject node, Game game)
        {
            if (node is Border { Focusable: true } card && ReferenceEquals(card.DataContext, game)) return card;
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(node); i++)
            {
                var cardInChild = FindCard(System.Windows.Media.VisualTreeHelper.GetChild(node, i), game);
                if (cardInChild != null) return cardInChild;
            }
            return null;
        }

        private void GameTile_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key is not (Key.Enter or Key.Space) || !TryGetGameFromSender(sender, out Game? game))
            {
                return;
            }

            e.Handled = true;
            if (e.Key == Key.Enter) LaunchGame(game!);
            else OpenGameDetails(game!);
        }

        private void ScanDetails_Click(object sender, RoutedEventArgs e)
        {
            string summary = string.Join(Environment.NewLine, _gameManager.LastScanSummaries.Select(item =>
                $"{item.Platform}: {item.Count} – {_localization.Get($"Main.Scan{item.Status}")}"));
            ModernMessageWindow.Show(summary, _localization.Get("Main.ScanDetails"), owner: this);
        }

        private void PlayTimeOverview_Click(object sender, RoutedEventArgs e)
        {
            var days = new ComboBox { ItemsSource = new[] { 7, 14 }.Select(n => _localization.Format("Main.PlayTimeDays", n)), SelectedIndex = 0, Margin = new Thickness(0, 0, 0, 12) };
            var dialog = new ModernMessageWindow(string.Empty, _localization.Get("Main.PlayTimeOverview"))
            {
                Owner = this,
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            var total = new TextBlock
            {
                Foreground = System.Windows.Media.Brushes.White,
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            };
            dialog.MessagePanel.Children.Insert(0, days);
            dialog.MessagePanel.Children.Insert(1, total);
            void Update()
            {
                int count = days.SelectedIndex == 1 ? 14 : 7;
                var today = DateTime.Today;
                var totals = _gameManager.ReadConfig(config => _viewModel.Games.Select(game => (game.Name, Seconds:
                    Services.PlayTimeHistory.GetDailySeconds(config.PlayTimeByDay.GetValueOrDefault(game.Id), today).TakeLast(count).Sum()))
                    .Where(row => row.Seconds > 0).OrderByDescending(row => row.Seconds).ThenBy(row => row.Name).ToList());
                total.Visibility = totals.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
                total.Text = _localization.Format("Main.PlayTimeTotal", Game.FormatDuration(totals.Sum(row => row.Seconds)));
                dialog.MessageText.Text = totals.Count == 0 ? _localization.Get("Main.PlayTimeEmpty") :
                    string.Join(Environment.NewLine, totals.Take(5).Select(row =>
                        $"{row.Name}: {Game.FormatDuration(row.Seconds)}"));
            }
            days.SelectionChanged += (_, _) => Update();
            Update();
            dialog.ShowDialog();
        }

        private void Play_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem item && item.DataContext is Game game)
            {
               LaunchGame(game);
            }
        }

        private async void ChangeImage_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem item && item.DataContext is Game game)
            {
                var dialog = new Microsoft.Win32.OpenFileDialog
                {
                    Filter = _localization.Get("Main.ChangeImageDialogFilter"),
                    Title = _localization.Get("Main.ChangeImageDialogTitle")
                };

                if (dialog.ShowDialog() == true)
                {
                    await ChangeGameCoverAsync(game, dialog.FileName);
                }
            }
        }

        private async void SearchCover_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not MenuItem { DataContext: Game game })
            {
                return;
            }

            var metadata = new MetadataService(_gameManager.Config.UISettings.SteamGridDbApiKey);
            var picker = new CoverPickerWindow(metadata, game.Name) { Owner = this };
            if (picker.ShowDialog() != true || picker.SelectedCover is not { } cover)
            {
                return;
            }

            await ChangeGameCoverAsync(game, cover.ImageUrl);
        }

        private async Task ChangeGameCoverAsync(Game game, string source)
        {
            bool saved = await _gameManager.SetGameImageAsync(game, source, notifyUI: false);
            if (!IsGameStillRegistered(game))
                return;

            if (!saved)
            {
                ShowActionError(_localization.Get("Main.StatusCoverDownloadFailed"));
                return;
            }

            await _viewModel.RebuildLibraryViewAsync();
            RefreshList(instant: true);
            if (IsGameStillRegistered(game))
                ShowStatus(_localization.Get("Main.StatusImageUpdated"));
        }

        private bool IsGameStillRegistered(Game game) => !game.IsManual ||
            _gameManager.ReadConfig(config => config.ManualGames.Any(candidate => candidate.Id == game.Id));

        private async void Favorite_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem item && item.DataContext is Game game)
            {
                _gameManager.ToggleFavorite(game, notifyUI: false);
                 await _viewModel.RebuildLibraryViewAsync();
                 RefreshList(instant: true);
                 ShowStatus(game.IsFavorite ? _localization.Get("Main.StatusFavoriteAdded") : _localization.Get("Main.StatusFavoriteRemoved"));
            }
        }

        private async void Hide_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem item && item.DataContext is Game game)
            {
                 if (game.IsHidden)
                 {
                     _gameManager.UnhideGame(game, notifyUI: false);
                     ShowStatus(_localization.Get("Main.StatusGameShown"));
                 }
                 else if (ModernMessageWindow.Show(
                     _localization.Format("Main.HideConfirmBody", game.Name),
                     _localization.Get("Main.HideConfirmTitle"),
                     ModernMessageWindow.ModernMessageButton.YesNo,
                     this) == MessageBoxResult.Yes)
                 {
                     _gameManager.HideGame(game, notifyUI: false);
                     ShowStatus(_localization.Get("Main.StatusGameHidden"));
                 }
                 else
                 {
                     return;
                 }

                 await _viewModel.RebuildLibraryViewAsync();
                 RefreshList(instant: true);
            }
        }

        private async void Edit_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem item && item.DataContext is Game game)
            {
                await EditManualGameAsync(game);
            }
        }

        private async Task EditManualGameAsync(Game game, Window? owner = null, bool selectFile = false)
        {
            string apiKey = _gameManager.Config.UISettings.SteamGridDbApiKey;
            var dialog = new AddGameWindow(apiKey, game) { Owner = owner ?? this };
            if (selectFile)
            {
                dialog.ContentRendered += (_, _) => dialog.SelectGameFile();
            }
            if (dialog.ShowDialog() != true)
            {
                return;
            }

            // Das Bild zuerst setzen: UpdateManualGame meldet die Änderung
            // und löst damit die Aktualisierung der Bibliothek aus.
            bool coverSaved = string.IsNullOrEmpty(dialog.SelectedCoverSource) ||
                await _gameManager.SetGameImageAsync(game, dialog.SelectedCoverSource, notifyUI: false);

            if (!IsGameStillRegistered(game))
                return;

            _gameManager.UpdateManualGame(game, dialog.GameName, dialog.GamePath, dialog.GameArgs, dialog.GameWorkingDirectory);
            ShowStatus(_localization.Get("Main.StatusGameUpdated"));
            if (!coverSaved)
                ShowActionError(_localization.Get("Main.GameUpdatedCoverFailed"));
        }

        private async void Delete_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem item && item.DataContext is Game game)
            {
                if (ModernMessageWindow.Show(
                    _localization.Format("Main.DeleteConfirmBody", game.Name),
                    _localization.Get("Main.DeleteConfirmTitle"),
                    ModernMessageWindow.ModernMessageButton.YesNo,
                    this) == MessageBoxResult.Yes)
                {
                    // Remove but don't trigger global update
                    _gameManager.RemoveManualGame(game, notifyUI: false);
                    
                    // Remove from our visible collection instantly via ViewModel
                    _viewModel.Games.Remove(game);
                    
                    await _viewModel.RebuildLibraryViewAsync();
                    ShowStatus(_localization.Get("Main.StatusGameDeleted"));
                    RefreshList(instant: true);
                }
            }
        }

        private async void LaunchGame(Game game, Window? owner = null)
        {
            if (game.IsManual && game.LaunchType == "exe" && !System.IO.File.Exists(Environment.ExpandEnvironmentVariables(game.Path ?? string.Empty)))
            {
                if (ModernMessageWindow.Show(
                    _localization.Format("Main.RepairGameBody", game.Path ?? string.Empty),
                    _localization.Get("Main.FileMissingTitle"),
                    ModernMessageWindow.ModernMessageButton.YesNo, owner ?? this) == MessageBoxResult.Yes)
                {
                    await EditManualGameAsync(game, owner, selectFile: true);
                }
                return;
            }

            try
            {
                _gameManager.LaunchGame(game, notifyUI: false);
                _playTimeService.NotifyGameLaunched(game);
                
                // Update LastPlayed immediately on launch
                game.LastPlayed = DateTime.Now;
                _gameManager.UpdateLastPlayed(game.Id, game.LastPlayed.Value);
                _gameManager.NotifyGamesUpdated();

                ShowStatus(_localization.Format("Main.StatusLaunching", game.Name));

                // Handle launcher behavior on game start
                var settings = _gameManager?.Config?.UISettings;
                if (settings != null)
                {
                    if (settings.CloseOnGameStart)
                    {
                        // Mark as explicit exit so OnClosing bypasses MinimizeToTray.
                        BeginExit();
                        Close();
                    }
                    else if (settings.MinimizeOnGameStart)
                    {
                        this.WindowState = WindowState.Minimized;
                    }
                }
            }
            catch (Exception ex)
            {
                string message = GameManager.IsMissingFileError(ex)
                    ? _localization.Format("Main.FileMissingBody", game.Path ?? string.Empty)
                    : _localization.Format("Main.LaunchErrorBody", game.Name, ex.Message);
                if (owner != null && owner != this)
                    ModernMessageWindow.Show(message, _localization.Get("Common.Error"), owner: owner);
                else
                    ShowActionError(message);
            }
        }

        internal async void AutomaticCoverMissing(object sender, RoutedEventArgs e)
        {
            if (sender is AsyncCoverImage { DataContext: Game game } image)
            {
                await _viewModel.RefreshMissingArtworkAsync(game, image.AutomaticImagePath);
            }
        }

        private void OpenGameDetails(Game game)
        {
            var details = new GameDetailsWindow(game, _gameManager);
            details.Owner = this;
            details.LaunchGameRequested += selected => LaunchGame(selected, details);
            Logger.Log($"Opening details for: {game.Name}");
            details.ShowDialog();
        }

        private static bool TryGetGameFromSender(object sender, out Game? game)
        {
            game = sender switch
            {
                FrameworkElement element when element.DataContext is Game senderGame => senderGame,
                _ => null
            };

            return game != null;
        }
    }
}
