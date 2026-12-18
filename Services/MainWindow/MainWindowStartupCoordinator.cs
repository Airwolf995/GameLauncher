using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using GameLauncher.Core;
using GameLauncher.Models;
using GameLauncher.Services.GameManagement;
using GameLauncher.Services.Localization;
using GameLauncher.ViewModels;

namespace GameLauncher.Services.MainWindow
{
    internal sealed class MainWindowStartupCoordinator
    {
        private static readonly TimeSpan SteamMetadataDelay = TimeSpan.FromMilliseconds(1200);

        private readonly GameManager _gameManager;
        private readonly MainViewModel _viewModel;
        private readonly UpdateCoordinator _updateCoordinator;
        private readonly LocalizationService _localization;

        public MainWindowStartupCoordinator(
            GameManager gameManager,
            MainViewModel viewModel,
            UpdateCoordinator updateCoordinator,
            LocalizationService localization)
        {
            _gameManager = gameManager;
            _viewModel = viewModel;
            _updateCoordinator = updateCoordinator;
            _localization = localization;
        }

        public async Task RunAsync(global::GameLauncher.MainWindow window)
        {
            try
            {
                window.InitializeTrayIcon();
                ShowSetupWizardIfRequired(window);

                var settings = _gameManager.Config.UISettings;
                window.ApplyUiSettings(settings, registerHotkey: false, writeLog: true);
                window.UpdateCardRowsLayout();

                bool loaded = await _viewModel.LoadGamesAsync(loadMetadataInBackground: false);

                window.InitializeRuntimeServices();
                window.ApplyUiSettings(settings, registerHotkey: true, writeLog: false);
                await PrepareInitialLibraryAsync(window);
                window.IsInitialLoading = false;
                if (loaded)
                    window.ShowScanResult();

                if (settings.AutoCheckUpdates)
                {
                    _ = _updateCoordinator.CheckForUpdatesAsync(window);
                }

                Logger.Log("MainWindow loaded and ready.");
                _ = RefreshMetadataAfterRenderAsync(window);
            }
            catch (Exception ex)
            {
                window.IsInitialLoading = false;
                Logger.Error("Error loading games in MainWindow", ex);
                ModernMessageWindow.Show(
                    _localization.Format("App.LoadError", ex.Message),
                    _localization.Get("Common.Error"),
                    ModernMessageWindow.ModernMessageButton.OK,
                    window);
            }
        }

        private void ShowSetupWizardIfRequired(Window owner)
        {
            if (!_gameManager.Config.UISettings.FirstStart)
            {
                return;
            }

            var wizard = new SetupWizardWindow(_gameManager) { Owner = owner };
            wizard.ShowDialog();
        }

        private async Task PrepareInitialLibraryAsync(global::GameLauncher.MainWindow window)
        {
            await window.Dispatcher.InvokeAsync(
                () => window.GameListControl.UpdateLayout(),
                DispatcherPriority.Loaded);
            window.RefreshLibrary(instant: true);
            await window.Dispatcher.InvokeAsync(
                () => window.GameListControl.UpdateLayout(),
                DispatcherPriority.Loaded);

            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        }

        private async Task RefreshMetadataAfterRenderAsync(global::GameLauncher.MainWindow window)
        {
            try
            {
                await Dispatcher.Yield(DispatcherPriority.Background);
                await Task.WhenAll(_viewModel.RefreshAutomaticArtworkAsync(GetRealizedGames(window)),
                    RefreshSteamMetadataDeferredAsync());
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                Logger.Error("Metadaten konnten nach dem Start nicht aktualisiert werden", ex);
            }
        }

        private async Task RefreshSteamMetadataDeferredAsync()
        {
            await Task.Delay(SteamMetadataDelay);
            await _viewModel.RefreshSteamMetadataAsync();
        }

        private static HashSet<Game> GetRealizedGames(global::GameLauncher.MainWindow window)
        {
            var games = new HashSet<Game>();
            var list = window.GameListControl;
            var range = RealizedItemRange.For(list);
            for (int index = range.FirstIndex; index < range.LastIndexExclusive; index++)
            {
                switch (list.Items[index])
                {
                    case GameRow row:
                        games.UnionWith(row.Games);
                        break;
                    case Game game:
                        games.Add(game);
                        break;
                }
            }

            return games;
        }
    }
}
