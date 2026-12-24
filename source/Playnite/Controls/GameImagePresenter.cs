using Playnite.SDK.Models;
using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;

namespace Playnite.Controls
{
    public enum GameImageType
    {
        Cover,
        Icon
    }

    /// <summary>
    /// Shows cover or icon of a game in full size, without blocking UI thread by loading of the file.
    /// </summary>
    public class GameImagePresenter
    {
        // Image of the previous game is left in place while new one is loading, because it usually takes just few frames.
        // Removing it immediately would blink on every change of a game and layout would have to be calculated twice.
        // Slow images (web, slow drives) must not leave image of a different game on screen though.
        internal static TimeSpan PreviousImageTimeout { get; set; } = TimeSpan.FromMilliseconds(100);

        private static readonly DependencyProperty PresenterProperty = DependencyProperty.RegisterAttached(
            "Presenter",
            typeof(GameImagePresenter),
            typeof(GameImagePresenter),
            new PropertyMetadata(null));

        private static readonly DependencyProperty EntryProperty = DependencyProperty.RegisterAttached(
            "Entry",
            typeof(object),
            typeof(GameImagePresenter),
            new PropertyMetadata(null, EntryChanged));

        private readonly Image image;
        private readonly GameImageType imageType;
        private readonly bool showDefaultImage;
        private readonly PlayniteSettings settings;
        private readonly DispatcherTimer previousImageTimer;
        private GamesCollectionViewEntry currentEntry;
        private int pendingRequestId;

        private GameImagePresenter(Image image, GameImageType imageType, bool showDefaultImage, PlayniteSettings settings)
        {
            this.image = image;
            this.imageType = imageType;
            this.showDefaultImage = showDefaultImage;
            this.settings = settings;
            previousImageTimer = new DispatcherTimer(DispatcherPriority.Normal, image.Dispatcher);
            previousImageTimer.Tick += (_, __) =>
            {
                previousImageTimer.Stop();
                // If this thread was busy then the new image can be loaded already and only waits to be shown, which is done with this priority.
                image.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
                {
                    if (pendingRequestId != 0)
                    {
                        image.Source = GetDefaultImage(currentEntry);
                    }
                }));
            };
        }

        /// <summary>
        /// Starts showing image of a game in the control.
        /// </summary>
        /// <param name="image">Control to show the image in.</param>
        /// <param name="imageType">Type of the image.</param>
        /// <param name="entryPath">Path to <see cref="GamesCollectionViewEntry"/> from data context of the control, null if data context is the entry.</param>
        /// <param name="showDefaultImage">Show default image if a game has none or if it can't be loaded.</param>
        /// <param name="settings">Application settings.</param>
        public static void Attach(Image image, GameImageType imageType, string entryPath, bool showDefaultImage, PlayniteSettings settings)
        {
            image.Source = null;
            image.SetValue(PresenterProperty, new GameImagePresenter(image, imageType, showDefaultImage, settings));
            var binding = new Binding { Mode = BindingMode.OneWay };
            if (!entryPath.IsNullOrEmpty())
            {
                binding.Path = new PropertyPath(entryPath);
            }

            BindingOperations.SetBinding(image, EntryProperty, binding);
        }

        private static void EntryChanged(DependencyObject obj, DependencyPropertyChangedEventArgs args)
        {
            ((GameImagePresenter)obj.GetValue(PresenterProperty)).SetEntry(args.NewValue as GamesCollectionViewEntry);
        }

        private void SetEntry(GamesCollectionViewEntry entry)
        {
            if (ReferenceEquals(currentEntry, entry))
            {
                return;
            }

            if (currentEntry != null)
            {
                PropertyChangedEventManager.RemoveHandler(currentEntry, Entry_PropertyChanged, string.Empty);
            }

            currentEntry = entry;
            if (currentEntry != null)
            {
                PropertyChangedEventManager.AddHandler(currentEntry, Entry_PropertyChanged, string.Empty);
            }

            UpdateImage();
        }

        private void Entry_PropertyChanged(object sender, PropertyChangedEventArgs args)
        {
            var imageProperty = imageType == GameImageType.Cover ? nameof(Game.CoverImage) : nameof(Game.Icon);
            if (!args.PropertyName.IsNullOrEmpty() && args.PropertyName != imageProperty)
            {
                return;
            }

            if (image.Dispatcher.CheckAccess())
            {
                UpdateImage();
                return;
            }

            // Games can be updated from any thread, for example by metadata download.
            image.Dispatcher.BeginInvoke(DispatcherPriority.DataBind, new Action(() =>
            {
                if (ReferenceEquals(sender, currentEntry))
                {
                    UpdateImage();
                }
            }));
        }

        private ImageSource GetDefaultImage(GamesCollectionViewEntry entry)
        {
            if (!showDefaultImage || entry == null)
            {
                return null;
            }

            return (imageType == GameImageType.Cover ? entry.DefaultCoverImageObject : entry.DefaultIconObject) as ImageSource;
        }

        private void ShowImage(ImageSource source)
        {
            previousImageTimer.Stop();
            image.Source = source;
        }

        private void UpdateImage()
        {
            if (pendingRequestId != 0)
            {
                AsyncImageLoader.CancelRequest(pendingRequestId);
                pendingRequestId = 0;
            }

            var entry = currentEntry;
            var path = imageType == GameImageType.Cover ? entry?.CoverImage : entry?.Icon;
            if (path.IsNullOrEmpty())
            {
                ShowImage(GetDefaultImage(entry));
                return;
            }

            if (ImageSourceManager.TryGetCachedImage(path, null, out var cachedImage))
            {
                ShowImage(cachedImage);
                return;
            }

            if (settings?.AsyncImageLoading == false || DesignerTools.IsInDesignMode)
            {
                ShowImage(ImageSourceManager.GetImage(path, false) ?? GetDefaultImage(entry));
                return;
            }

            // Keeps running if the game is changed again before its image is loaded, otherwise the old image would stay
            // on screen for as long as the selection keeps changing.
            if (!previousImageTimer.IsEnabled)
            {
                previousImageTimer.Interval = PreviousImageTimeout;
                previousImageTimer.Start();
            }

            pendingRequestId = AsyncImageLoader.RequestImage(
                path,
                null,
                false,
                bitmap =>
                {
                    pendingRequestId = 0;
                    ShowImage(bitmap ?? GetDefaultImage(entry));
                },
                image.Dispatcher);
        }
    }
}
