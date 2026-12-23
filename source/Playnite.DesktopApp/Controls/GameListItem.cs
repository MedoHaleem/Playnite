using Playnite.Commands;
using Playnite.Common;
using Playnite.Controls;
using Playnite.Converters;
using Playnite.DesktopApp.ViewModels;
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
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BooleanToVisibilityConverter = Playnite.Converters.BooleanToVisibilityConverter;

namespace Playnite.DesktopApp.Controls
{
    [TemplatePart(Name = "PART_PanelHost", Type = typeof(FrameworkElement))]
    [TemplatePart(Name = "PART_ImageIcon", Type = typeof(Image))]
    [TemplatePart(Name = "PART_ImageCover", Type = typeof(Image))]
    [TemplatePart(Name = "PART_ButtonPlay", Type = typeof(Button))]
    [TemplatePart(Name = "PART_ButtonInfo", Type = typeof(Button))]
    public class GameListItem : Control
    {
        private static readonly BooleanToVisibilityConverter BoolToVisibilityConverter = new BooleanToVisibilityConverter();

        private readonly DesktopAppViewModel mainModel;
        private FrameworkElement PanelHost;
        private Image ImageIcon;
        private Image ImageCover;
        private Button ButtonPlay;
        private Button ButtonInfo;
        private GamesCollectionViewEntry currentEntry;
        private int coverLoadGeneration;
        private int pendingCoverRequestId;
        private int iconLoadGeneration;
        private int pendingIconRequestId;
        private bool showIconsSubscribed;
        private bool isEntrySubscribed;
        private bool isPanelHostMenuSubscribed;

        static GameListItem()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(GameListItem), new FrameworkPropertyMetadata(typeof(GameListItem)));
        }

        public GameListItem() : this(DesktopApplication.Current?.MainModel)
        {
        }

        public GameListItem(DesktopAppViewModel mainModel)
        {
            if (DesignerProperties.GetIsInDesignMode(this))
            {
                this.mainModel = DesignMainViewModel.DesignIntance;
            }
            else if (mainModel != null)
            {
                this.mainModel = mainModel;
            }

            if (!DesignerProperties.GetIsInDesignMode(this))
            {
                DataContextChanged += GameListItem_DataContextChanged;
                Loaded += GameListItem_Loaded;
                Unloaded += GameListItem_Unloaded;
            }
        }

        private void GameListItem_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            AttachEntry(e.NewValue as GamesCollectionViewEntry);
            UpdateCoverImage();
            UpdateIconImage();
        }

        private void GameListItem_Loaded(object sender, RoutedEventArgs e)
        {
            AttachPanelHostContextMenu();
            if (ImageIcon != null)
            {
                SubscribeShowIcons();
            }

            AttachEntry(DataContext as GamesCollectionViewEntry);
            UpdateCoverImage();
            UpdateIconImage();
        }

        private void GameListItem_Unloaded(object sender, RoutedEventArgs e)
        {
            CancelPendingCoverLoad();
            CancelPendingIconLoad();
            DetachEntrySubscription();
            UnsubscribeShowIcons();
            DetachPanelHostContextMenu();
        }

        private void AttachPanelHostContextMenu()
        {
            if (PanelHost != null && !isPanelHostMenuSubscribed && !DesignerProperties.GetIsInDesignMode(this) && mainModel != null)
            {
                PanelHost.ContextMenuOpening += PanelHost_ContextMenuOpening;
                isPanelHostMenuSubscribed = true;
            }
        }

        private void DetachPanelHostContextMenu()
        {
            if (PanelHost != null && isPanelHostMenuSubscribed)
            {
                PanelHost.ContextMenuOpening -= PanelHost_ContextMenuOpening;
                isPanelHostMenuSubscribed = false;
            }
        }

        private void PanelHost_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            if (PanelHost != null && PanelHost.ContextMenu == null && mainModel != null)
            {
                var menu = new GameMenu(mainModel) { ShowStartSection = true };
                BindingTools.SetBinding(menu,
                    ContextMenu.DataContextProperty,
                    mainModel,
                    nameof(DesktopAppViewModel.SelectedGames));
                PanelHost.ContextMenu = menu;
                menu.PlacementTarget = PanelHost;
                menu.Placement = (e.CursorLeft < 0 && e.CursorTop < 0)
                    ? System.Windows.Controls.Primitives.PlacementMode.Center
                    : System.Windows.Controls.Primitives.PlacementMode.MousePoint;
                menu.IsOpen = true;
                e.Handled = true;
            }
        }

        private void SubscribeShowIcons()
        {
            if (!showIconsSubscribed && mainModel?.AppSettings != null)
            {
                mainModel.AppSettings.PropertyChanged += AppSettings_PropertyChanged;
                showIconsSubscribed = true;
            }
        }

        private void UnsubscribeShowIcons()
        {
            if (showIconsSubscribed && mainModel?.AppSettings != null)
            {
                mainModel.AppSettings.PropertyChanged -= AppSettings_PropertyChanged;
                showIconsSubscribed = false;
            }
        }

        private void AppSettings_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(PlayniteSettings.ShowIconsOnList))
            {
                UpdateIconImage();
            }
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
            var allChanged = string.IsNullOrEmpty(e.PropertyName);
            var updateCover = allChanged ||
                e.PropertyName == nameof(GamesCollectionViewEntry.CoverImage) ||
                e.PropertyName == nameof(GamesCollectionViewEntry.GridViewCoverObjectCached) ||
                e.PropertyName == nameof(GamesCollectionViewEntry.DefaultGridViewCoverObjectCached);
            var updateIcon = allChanged ||
                e.PropertyName == nameof(GamesCollectionViewEntry.Icon) ||
                e.PropertyName == nameof(GamesCollectionViewEntry.DetailsListIconObjectCached) ||
                e.PropertyName == nameof(GamesCollectionViewEntry.DefaultDetailsListIconObjectCached);
            if (!updateCover && !updateIcon)
            {
                return;
            }

            void update()
            {
                if (updateCover)
                {
                    UpdateCoverImage();
                }

                if (updateIcon)
                {
                    UpdateIconImage();
                }
            }

            if (Dispatcher.CheckAccess())
            {
                update();
                return;
            }

            // Games can be updated from any thread, for example by metadata download.
            Dispatcher.BeginInvoke(DispatcherPriority.DataBind, new Action(() =>
            {
                // The item might have been unloaded or reused for a different game in the meantime.
                if (isEntrySubscribed && ReferenceEquals(sender, currentEntry))
                {
                    update();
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

        private void CancelPendingIconLoad()
        {
            iconLoadGeneration++;
            if (pendingIconRequestId != 0)
            {
                AsyncImageLoader.CancelRequest(pendingIconRequestId);
                pendingIconRequestId = 0;
            }
        }

        private void UpdateCoverImage()
        {
            CancelPendingCoverLoad();

            if (ImageCover == null)
            {
                return;
            }

            if (currentEntry == null)
            {
                ImageCover.Source = null;
                return;
            }

            var coverPath = currentEntry.CoverImage;
            var props = GamesCollectionViewEntry.GridViewCoverProperties;
            if (coverPath.IsNullOrEmpty())
            {
                ImageCover.Source = currentEntry.DefaultGridViewCoverObjectCached as BitmapSource;
                return;
            }

            if (ImageSourceManager.TryGetCachedImage(coverPath, props, out var cachedImg))
            {
                ImageCover.Source = cachedImg;
                return;
            }

            if (mainModel?.AppSettings?.AsyncImageLoading == false)
            {
                ImageCover.Source = ImageSourceManager.GetImage(coverPath, true, props) ??
                    (currentEntry.DefaultGridViewCoverObjectCached as BitmapSource);
                return;
            }

            var gen = coverLoadGeneration;
            var entry = currentEntry;
            ImageCover.Source = entry.DefaultGridViewCoverObjectCached as BitmapSource;
            pendingCoverRequestId = AsyncImageLoader.RequestImage(
                coverPath,
                props,
                true,
                bmp =>
                {
                    if (gen == coverLoadGeneration && ImageCover != null && ReferenceEquals(currentEntry, entry))
                    {
                        pendingCoverRequestId = 0;
                        ImageCover.Source = bmp ?? (entry.DefaultGridViewCoverObjectCached as BitmapSource);
                    }
                },
                Dispatcher);
        }

        private void UpdateIconImage()
        {
            CancelPendingIconLoad();

            if (ImageIcon == null)
            {
                return;
            }

            if (mainModel?.AppSettings?.ShowIconsOnList == false)
            {
                ImageIcon.Source = null;
                return;
            }

            if (currentEntry == null)
            {
                ImageIcon.Source = null;
                return;
            }

            var iconPath = currentEntry.Icon;
            var props = GamesCollectionViewEntry.DetailsListIconProperties;
            if (iconPath.IsNullOrEmpty())
            {
                ImageIcon.Source = currentEntry.DefaultDetailsListIconObjectCached as BitmapSource;
                return;
            }

            if (ImageSourceManager.TryGetCachedImage(iconPath, props, out var cachedImg))
            {
                ImageIcon.Source = cachedImg;
                return;
            }

            if (mainModel?.AppSettings?.AsyncImageLoading == false)
            {
                ImageIcon.Source = ImageSourceManager.GetImage(iconPath, true, props) ??
                    (currentEntry.DefaultDetailsListIconObjectCached as BitmapSource);
                return;
            }

            var gen = iconLoadGeneration;
            var entry = currentEntry;
            ImageIcon.Source = entry.DefaultDetailsListIconObjectCached as BitmapSource;
            pendingIconRequestId = AsyncImageLoader.RequestImage(
                iconPath,
                props,
                true,
                bmp =>
                {
                    if (gen == iconLoadGeneration && ImageIcon != null && ReferenceEquals(currentEntry, entry))
                    {
                        pendingIconRequestId = 0;
                        ImageIcon.Source = bmp ?? (entry.DefaultDetailsListIconObjectCached as BitmapSource);
                    }
                },
                Dispatcher);
        }

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();

            DetachPanelHostContextMenu();
            PanelHost = Template.FindName("PART_PanelHost", this) as FrameworkElement;
            if (PanelHost != null)
            {
                if (!DesignerProperties.GetIsInDesignMode(this) && mainModel != null)
                {
                    if (mainModel.StartGameCommand != null)
                    {
                        var mBinding = new MouseBinding(mainModel.StartGameCommand, new MouseGesture(MouseAction.LeftDoubleClick));
                        BindingTools.SetBinding(mBinding,
                            MouseBinding.CommandParameterProperty,
                            nameof(GamesCollectionViewEntry.Game));
                        PanelHost.InputBindings.Add(mBinding);
                    }

                    AttachPanelHostContextMenu();
                }
            }

            UnsubscribeShowIcons();
            ImageIcon = Template.FindName("PART_ImageIcon", this) as Image;
            if (ImageIcon != null && mainModel?.AppSettings != null)
            {
                BindingTools.SetBinding(ImageIcon,
                    Image.VisibilityProperty,
                    mainModel.AppSettings,
                    nameof(PlayniteSettings.ShowIconsOnList),
                    converter: BoolToVisibilityConverter);
                SubscribeShowIcons();
            }

            ImageCover = Template.FindName("PART_ImageCover", this) as Image;
            if (!DesignerProperties.GetIsInDesignMode(this) &&
                ImageCover != null &&
                mainModel?.AppSettings?.DisableHwAcceleration == false &&
                (RenderCapability.Tier >> 16) >= 2 &&
                ImageCover.CacheMode == null)
            {
                ImageCover.CacheMode = new BitmapCache
                {
                    EnableClearType = false,
                    SnapsToDevicePixels = true
                };
            }

            ButtonPlay = Template.FindName("PART_ButtonPlay", this) as Button;
            if (ButtonPlay != null && mainModel != null)
            {
                ButtonPlay.Command = mainModel.StartGameCommand;
                BindingTools.SetBinding(ButtonPlay,
                    Button.CommandParameterProperty,
                    nameof(GamesCollectionViewEntry.Game));
            }

            ButtonInfo = Template.FindName("PART_ButtonInfo", this) as Button;
            if (ButtonInfo != null && mainModel != null)
            {
                ButtonInfo.Command = mainModel.ShowGameSideBarCommand;
                BindingTools.SetBinding(ButtonInfo,
                    Button.CommandParameterProperty,
                    string.Empty);
            }

            if (mainModel != null)
            {
                ControlTemplateTools.InitializePluginControls(
                    mainModel.Extensions,
                    Template,
                    this,
                    ApplicationMode.Desktop,
                    this,
                    $"DataContext.{nameof(GamesCollectionViewEntry.Game)}");
            }

            AttachEntry(DataContext as GamesCollectionViewEntry);
            UpdateCoverImage();
            UpdateIconImage();
        }
    }
}