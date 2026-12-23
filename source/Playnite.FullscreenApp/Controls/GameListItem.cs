using Playnite.Commands;
using Playnite.Common;
using Playnite.Controls;
using Playnite.Converters;
using Playnite.FullscreenApp.ViewModels;
using Playnite.Extensions;
using Playnite.SDK;
using Playnite.ViewModels;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BooleanToVisibilityConverter = Playnite.Converters.BooleanToVisibilityConverter;

namespace Playnite.FullscreenApp.Controls
{
    [TemplatePart(Name = "PART_ImageCover", Type = typeof(Image))]
    public class GameListItem : Control
    {
        private readonly FullscreenAppViewModel mainModel;
        private Image ImageCover;
        private GamesCollectionViewEntry currentEntry;
        private int coverLoadGeneration;
        private int pendingCoverRequestId;
        private bool isEntrySubscribed;
        private GamesCollectionViewEntry lastCoverEntry;
        private string lastCoverPath;

        static GameListItem()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(GameListItem), new FrameworkPropertyMetadata(typeof(GameListItem)));
        }

        public GameListItem() : this(FullscreenApplication.Current?.MainModel)
        {
        }

        public GameListItem(FullscreenAppViewModel mainModel)
        {
            if (DesignerProperties.GetIsInDesignMode(this))
            {
                this.mainModel = DesignMainViewModel.DesignIntance;
            }
            else if (mainModel != null)
            {
                this.mainModel = mainModel;
                // Done via event instead of input binding because input binding disables item select on righ-click.
                PreviewMouseRightButtonUp += GameListItem_MouseRightButtonUp;
                DataContextChanged += GameListItem_DataContextChanged;
                Loaded += GameListItem_Loaded;
                Unloaded += GameListItem_Unloaded;
            }
        }

        private void GameListItem_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (mainModel.OpenGameMenuCommand.CanExecute())
            {
                mainModel.OpenGameMenuCommand.Execute();
            }
        }

        private void GameListItem_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            AttachEntry(e.NewValue as GamesCollectionViewEntry);
            UpdateCoverImage();
        }

        private void GameListItem_Loaded(object sender, RoutedEventArgs e)
        {
            AttachEntry(DataContext as GamesCollectionViewEntry);
            UpdateCoverImage();
        }

        private void GameListItem_Unloaded(object sender, RoutedEventArgs e)
        {
            CancelPendingCoverLoad();
            DetachEntrySubscription();
        }

        private void AttachEntry(GamesCollectionViewEntry entry)
        {
            if (!ReferenceEquals(currentEntry, entry))
            {
                DetachEntrySubscription();
                currentEntry = entry;
            }

            if (currentEntry != null && !isEntrySubscribed)
            {
                currentEntry.PropertyChanged += Entry_PropertyChanged;
                isEntrySubscribed = true;
            }
        }

        private void DetachEntrySubscription()
        {
            if (currentEntry != null && isEntrySubscribed)
            {
                currentEntry.PropertyChanged -= Entry_PropertyChanged;
                isEntrySubscribed = false;
            }
        }

        private void Entry_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (!string.IsNullOrEmpty(e.PropertyName) &&
                e.PropertyName != nameof(GamesCollectionViewEntry.CoverImage) &&
                e.PropertyName != nameof(GamesCollectionViewEntry.FullscreenListItemCoverObject) &&
                e.PropertyName != nameof(GamesCollectionViewEntry.DefaultFullscreenListItemCoverObject))
            {
                return;
            }

            if (Dispatcher.CheckAccess())
            {
                UpdateCoverImage();
                return;
            }

            // Games can be updated from any thread, for example by metadata download.
            Dispatcher.BeginInvoke(DispatcherPriority.DataBind, new Action(() =>
            {
                // The item might have been unloaded or reused for a different game in the meantime.
                if (isEntrySubscribed && ReferenceEquals(sender, currentEntry))
                {
                    UpdateCoverImage();
                }
            }));
        }

        private void CancelPendingCoverLoad()
        {
            coverLoadGeneration++;
            if (pendingCoverRequestId != 0)
            {
                AsyncImageLoader.CancelRequest(pendingCoverRequestId);
                pendingCoverRequestId = 0;
            }
        }

        private void UpdateCoverImage()
        {
            CancelPendingCoverLoad();

            if (ImageCover == null || currentEntry == null || mainModel == null)
            {
                if (ImageCover != null)
                {
                    ImageCover.Source = null;
                }

                lastCoverEntry = null;
                lastCoverPath = null;
                return;
            }

            var entry = currentEntry;
            var gen = coverLoadGeneration;
            var coverPath = entry.CoverImage;
            var props = GamesCollectionViewEntry.FullscreenListCoverProperties;
            var cached = mainModel.AppSettings.Fullscreen.ImageScalerMode != ImageLoadScaling.None;

            if (coverPath.IsNullOrEmpty())
            {
                ImageCover.Source = entry.DefaultFullscreenListItemCoverObject as BitmapSource;
                lastCoverEntry = entry;
                lastCoverPath = null;
                return;
            }

            if (cached && ImageSourceManager.TryGetCachedImage(coverPath, props, out var cachedImg))
            {
                ImageCover.Source = cachedImg;
                lastCoverEntry = entry;
                lastCoverPath = coverPath;
                return;
            }

            if (!mainModel.AppSettings.Fullscreen.AsyncImageLoading)
            {
                ImageCover.Source = ImageSourceManager.GetImage(coverPath, cached, props) ??
                    (entry.DefaultFullscreenListItemCoverObject as BitmapSource);
                lastCoverEntry = entry;
                lastCoverPath = coverPath;
                return;
            }

            bool isStale = ImageCover.Source == null ||
                !ReferenceEquals(lastCoverEntry, entry) ||
                !string.Equals(lastCoverPath, coverPath, StringComparison.Ordinal);
            if (isStale)
            {
                ImageCover.Source = entry.DefaultFullscreenListItemCoverObject as BitmapSource;
                lastCoverEntry = null;
                lastCoverPath = null;
            }

            pendingCoverRequestId = AsyncImageLoader.RequestImage(
                coverPath,
                props,
                cached,
                bmp =>
                {
                    if (gen == coverLoadGeneration && ImageCover != null)
                    {
                        pendingCoverRequestId = 0;
                        ImageCover.Source = bmp ?? (entry.DefaultFullscreenListItemCoverObject as BitmapSource);
                        lastCoverEntry = entry;
                        lastCoverPath = coverPath;
                    }
                },
                Dispatcher);
        }

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();

            ImageCover = Template.FindName("PART_ImageCover", this) as Image;
            AttachEntry(DataContext as GamesCollectionViewEntry);
            UpdateCoverImage();

            if (mainModel != null)
            {
                ControlTemplateTools.InitializePluginControls(
                    mainModel.Extensions,
                    Template,
                    this,
                    ApplicationMode.Fullscreen,
                    this,
                    $"DataContext.{nameof(GamesCollectionViewEntry.Game)}");
            }
        }
    }
}