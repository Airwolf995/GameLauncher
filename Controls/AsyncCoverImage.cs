using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameLauncher.Models;
using GameLauncher.Services;

namespace GameLauncher.Controls
{
    public sealed class AsyncCoverImage : Image
    {
        public static readonly DependencyProperty ImagePathProperty = DependencyProperty.Register(
            nameof(ImagePath),
            typeof(string),
            typeof(AsyncCoverImage),
            new PropertyMetadata(string.Empty, OnImagePathChanged));

        public static readonly DependencyProperty AutomaticImagePathProperty = DependencyProperty.Register(
            nameof(AutomaticImagePath),
            typeof(string),
            typeof(AsyncCoverImage),
            new PropertyMetadata(string.Empty, OnImagePathChanged));

        private CancellationTokenSource? _loadCts;

        public bool FitToTile { get; set; }
        public event RoutedEventHandler? AutomaticImageMissing;

        public AsyncCoverImage()
        {
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        public string ImagePath
        {
            get => (string)GetValue(ImagePathProperty);
            set => SetValue(ImagePathProperty, value);
        }

        public string AutomaticImagePath
        {
            get => (string)GetValue(AutomaticImagePathProperty);
            set => SetValue(AutomaticImagePathProperty, value);
        }

        private static void OnImagePathChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs e)
        {
            var image = (AsyncCoverImage)dependencyObject;
            if (image.IsLoaded)
            {
                image.LoadCurrentImage();
            }
        }

        private void OnLoaded(object sender, RoutedEventArgs e) => LoadCurrentImage();

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            CancelCurrentLoad();
            SetCurrentValue(SourceProperty, null);
        }

        private async void LoadCurrentImage()
        {
            CancelCurrentLoad();
            SetCurrentValue(SourceProperty, null);

            string fallbackPath = ImagePath;
            string imagePath = string.IsNullOrWhiteSpace(AutomaticImagePath) ? fallbackPath : AutomaticImagePath;
            if (string.IsNullOrWhiteSpace(imagePath))
            {
                return;
            }

            var loadCts = new CancellationTokenSource();
            _loadCts = loadCts;

            try
            {
                var result = await LoadWithSingleRetryAsync(
                    imagePath,
                    GameImageBitmapCache.LoadAsync,
                    Task.Delay,
                    loadCts.Token,
                    async () =>
                    {
                        if (!string.IsNullOrWhiteSpace(fallbackPath) &&
                            !string.Equals(fallbackPath, imagePath, StringComparison.OrdinalIgnoreCase))
                        {
                            var fallback = await GameImageBitmapCache.LoadAsync(fallbackPath, loadCts.Token);
                            Display(fallback.Bitmap);
                        }
                    });
                Display(result.Bitmap);
                if (result.Status == GameImageLoadStatus.NotFound &&
                    ReferenceEquals(_loadCts, loadCts) && !loadCts.IsCancellationRequested &&
                    string.Equals(imagePath, AutomaticImagePath, StringComparison.Ordinal))
                {
                    AutomaticImageMissing?.Invoke(this, new RoutedEventArgs());
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                Logger.Error($"Cover konnte nicht angezeigt werden: {imagePath}", ex);
            }
            finally
            {
                if (ReferenceEquals(_loadCts, loadCts))
                {
                    _loadCts = null;
                }

                loadCts.Dispose();
            }

            void Display(BitmapSource? bitmap)
            {
                if (bitmap == null || loadCts.IsCancellationRequested || !ReferenceEquals(_loadCts, loadCts))
                {
                    return;
                }

                if (FitToTile)
                {
                    ApplyTileLayout(bitmap);
                }
                SetCurrentValue(SourceProperty, bitmap);
            }
        }

        private void ApplyTileLayout(BitmapSource bitmap)
        {
            double aspectRatio = (double)bitmap.PixelWidth / bitmap.PixelHeight;
            bool isBanner = aspectRatio is >= 1.85 and <= 2.4;
            SetCurrentValue(StretchProperty, isBanner ? Stretch.UniformToFill : Stretch.Uniform);
            SetCurrentValue(MarginProperty, new Thickness(isBanner ? 0 : 4));
            SetCurrentValue(MaxHeightProperty, aspectRatio is >= 0.9 and <= 1.1 ? 40.0 : double.PositiveInfinity);
        }

        internal static async Task<GameImageLoadResult> LoadWithSingleRetryAsync(
            string imagePath,
            Func<string, CancellationToken, Task<GameImageLoadResult>> loadAsync,
            Func<TimeSpan, CancellationToken, Task> delayAsync,
            CancellationToken cancellationToken,
            Func<Task>? showFallback = null)
        {
            GameImageLoadResult result = await loadAsync(imagePath, cancellationToken);
            if (result.Bitmap == null && showFallback != null)
            {
                await showFallback();
            }
            if (!result.ShouldRetryAutomatically)
            {
                return result;
            }

            await delayAsync(result.RetryDelay, cancellationToken);
            return await loadAsync(imagePath, cancellationToken);
        }

        private void CancelCurrentLoad()
        {
            _loadCts?.Cancel();
            _loadCts = null;
        }
    }
}
