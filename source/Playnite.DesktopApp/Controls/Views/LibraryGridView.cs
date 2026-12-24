using Playnite.Behaviors;
using Playnite.Common;
using Playnite.Controls;
using Playnite.Converters;
using Playnite.DesktopApp.ViewModels;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.ViewModels;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using System.Xml.Linq;
using WpfToolkit.Controls;
using BooleanToVisibilityConverter = Playnite.Converters.BooleanToVisibilityConverter;

namespace Playnite.DesktopApp.Controls.Views
{
    [TemplatePart(Name = "PART_SliderZoom", Type = typeof(SliderWithPopup))]
    public class LibraryGridView : BaseGamesView
    {
        private SliderWithPopup SliderZoom;

        private readonly ItemsPanelTemplate groupItemsPanel;
        private readonly ItemsPanelTemplate standardItemsPanel;
        private ScrollViewer listScrollViewer;
        private long lastPrefetchTimestamp;
        // One page above and one below, so that games are ready before they are scrolled to.
        private static readonly VirtualizationCacheLength offScreenPages = new VirtualizationCacheLength(1, 1);
        private DispatcherOperation offScreenPagesOperation;

        static LibraryGridView()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(LibraryGridView), new FrameworkPropertyMetadata(typeof(LibraryGridView)));
        }

        public LibraryGridView() : base(DesktopView.Grid)
        {
            Loaded += LibraryGridView_Loaded;
            Unloaded += LibraryGridView_Unloaded;
            groupItemsPanel = GetItemsPanelTemplate();
            standardItemsPanel = GetItemsPanelTemplate();
        }

        public LibraryGridView(DesktopAppViewModel mainModel) : base(DesktopView.Grid, mainModel)
        {
            Loaded += LibraryGridView_Loaded;
            Unloaded += LibraryGridView_Unloaded;
            groupItemsPanel = GetItemsPanelTemplate();
            standardItemsPanel = GetItemsPanelTemplate();
        }

        private void LibraryGridView_Loaded(object sender, RoutedEventArgs e)
        {
            if (mainModel?.AppSettings != null)
            {
                mainModel.AppSettings.ViewSettings.PropertyChanged += ViewSettings_PropertyChanged;
                mainModel.AppSettings.FilterSettings.FilterChanged += FilterSettings_FilterChanged;
            }

            AttachScrollViewer();
        }

        private void LibraryGridView_Unloaded(object sender, RoutedEventArgs e)
        {
            if (mainModel?.AppSettings != null)
            {
                mainModel.AppSettings.ViewSettings.PropertyChanged -= ViewSettings_PropertyChanged;
                mainModel.AppSettings.FilterSettings.FilterChanged -= FilterSettings_FilterChanged;
            }

            DetachScrollViewer();
        }

        private void ListGames_Loaded(object sender, RoutedEventArgs e)
        {
            AttachScrollViewer();
        }

        private void AttachScrollViewer()
        {
            if (ListGames == null)
            {
                return;
            }

            var scrollViewer = ElementTreeHelper.FindVisualChildren<ScrollViewer>(ListGames).FirstOrDefault();
            if (scrollViewer != null && !ReferenceEquals(listScrollViewer, scrollViewer))
            {
                DetachScrollViewer();
                listScrollViewer = scrollViewer;
                listScrollViewer.ScrollChanged += ListScrollViewer_ScrollChanged;
            }
        }

        private void DetachScrollViewer()
        {
            if (listScrollViewer != null)
            {
                listScrollViewer.ScrollChanged -= ListScrollViewer_ScrollChanged;
                listScrollViewer = null;
            }
        }

        private void ListScrollViewer_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (mainModel?.AppSettings?.AsyncImageLoading != true ||
                AsyncImageLoader.IsFastScrolling ||
                e.VerticalChange == 0 ||
                ListGames == null ||
                ListGames.Items.Count == 0)
            {
                return;
            }

            var scrollViewer = sender as ScrollViewer;
            if (scrollViewer == null || scrollViewer.ExtentHeight <= 0)
            {
                return;
            }

            var now = Stopwatch.GetTimestamp();
            if ((now - lastPrefetchTimestamp) * 1000 / Stopwatch.Frequency < 50)
            {
                return;
            }

            lastPrefetchTimestamp = now;

            var direction = e.VerticalChange > 0 ? 1 : -1;
            var ratio = Math.Max(0.0, Math.Min(1.0, (scrollViewer.VerticalOffset + (direction > 0 ? scrollViewer.ViewportHeight : 0)) / scrollViewer.ExtentHeight));
            var startIndex = (int)(ratio * ListGames.Items.Count);
            const int prefetchAheadCount = 24;
            for (int offset = 1; offset <= prefetchAheadCount; offset++)
            {
                int idx = startIndex + (offset * direction);
                if (idx < 0 || idx >= ListGames.Items.Count)
                {
                    break;
                }

                if (ListGames.Items[idx] is GamesCollectionViewEntry entry && !entry.CoverImage.IsNullOrEmpty())
                {
                    AsyncImageLoader.PrefetchImage(entry.CoverImage, GamesCollectionViewEntry.GridViewCoverProperties, true);
                }
            }
        }

        private void ListItems_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            // Everything has to be built again.
            if (e.Action == NotifyCollectionChangedAction.Reset)
            {
                BuildVisibleItemsFirst();
            }
        }

        // Builds only what's visible and the rest after that is on the screen.
        // This also stops the panel from building a lot of items that are not on any of the off-screen pages,
        // which it does when it doesn't know sizes of groups yet.
        private void BuildVisibleItemsFirst()
        {
            if (offScreenPagesOperation?.Status == DispatcherOperationStatus.Pending)
            {
                return;
            }

            var list = ListGames;
            VirtualizingPanel.SetCacheLength(list, new VirtualizationCacheLength(0, 0));
            offScreenPagesOperation = Dispatcher.BeginInvoke(
                DispatcherPriority.Background,
                new Action(() => VirtualizingPanel.SetCacheLength(list, offScreenPages)));
        }

        private void ViewSettings_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (mainModel.AppSettings.ViewSettings.GamesViewType != viewType)
            {
                return;
            }

            if (e.PropertyName == nameof(ViewSettings.GroupingOrder))
            {
                AsyncImageLoader.ClearPrefetchQueue();
                ListGames.ItemsPanel = GetItemsPanelTemplateCache();
                var scrollViewer = ElementTreeHelper.FindVisualChildren< ScrollViewer>(ListGames).FirstOrDefault();
                scrollViewer?.ScrollToTop();
            }
        }

        private void FilterSettings_FilterChanged(object sender, FilterChangedEventArgs e)
        {
            if (mainModel.AppSettings.ViewSettings.GamesViewType != viewType)
            {
                return;
            }

            AsyncImageLoader.ClearPrefetchQueue();
            var scrollViewer = ElementTreeHelper.FindVisualChildren<ScrollViewer>(ListGames).FirstOrDefault();
            scrollViewer?.ScrollToTop();
        }

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();

            if (ListGames != null)
            {
                ListGames.ItemsPanel = GetItemsPanelTemplateCache();
                ScrollViewerBehaviours.SetCustomScrollEnabled(ListGames, true);
                BindingTools.SetBinding(ListGames,
                    ScrollViewerBehaviours.SensitivityProperty,
                    mainModel.AppSettings,
                    $"{nameof(PlayniteSettings.GridViewListScrollOptions)}.{nameof(ScrollBehaviorOptions.Sensitivity)}");
                BindingTools.SetBinding(ListGames,
                    ScrollViewerBehaviours.SpeedProperty,
                    mainModel.AppSettings,
                    $"{nameof(PlayniteSettings.GridViewListScrollOptions)}.{nameof(ScrollBehaviorOptions.Speed)}",
                    converter: new TicksToTimeSpanConverter());
                BindingTools.SetBinding(ListGames,
                    ScrollViewerBehaviours.SmoothScrollEnabledProperty,
                    mainModel.AppSettings,
                    $"{nameof(PlayniteSettings.GridViewListScrollOptions)}.{nameof(ScrollBehaviorOptions.SmoothEnabled)}");

                VirtualizingPanel.SetCacheLengthUnit(ListGames, VirtualizationCacheLengthUnit.Page);
                BuildVisibleItemsFirst();
                VirtualizingPanel.SetScrollUnit(ListGames, ScrollUnit.Pixel);
                VirtualizingPanel.SetIsVirtualizingWhenGrouping(ListGames, true);
                VirtualizingPanel.SetVirtualizationMode(ListGames, VirtualizationMode.Recycling);

                ((INotifyCollectionChanged)ListGames.Items).CollectionChanged -= ListItems_CollectionChanged;
                ((INotifyCollectionChanged)ListGames.Items).CollectionChanged += ListItems_CollectionChanged;
                ListGames.Loaded -= ListGames_Loaded;
                ListGames.Loaded += ListGames_Loaded;
                AttachScrollViewer();
            }

            if (ControlGameView != null)
            {
                BindingTools.SetBinding(ControlGameView,
                    Control.VisibilityProperty,
                    mainModel.AppSettings,
                    nameof(PlayniteSettings.GridViewSideBarVisible),
                    converter: new BooleanToVisibilityConverter());
            }

            SliderZoom = Template.FindName("PART_SliderZoom", this) as SliderWithPopup;
            if (SliderZoom != null)
            {
                SliderZoom.SliderMaximumValue = ViewSettings.MaxGridItemWidth;
                SliderZoom.SliderMinimumValue = ViewSettings.MinGridItemWidth;
                BindingTools.SetBinding(SliderZoom,
                    SliderWithPopup.SliderValueProperty,
                    mainModel.AppSettings,
                    nameof(PlayniteSettings.GridItemWidth),
                    BindingMode.TwoWay);
                BindingTools.SetBinding(SliderZoom,
                    SliderWithPopup.PopupLabelProperty,
                    mainModel.AppSettings,
                    nameof(PlayniteSettings.GridItemWidth),
                    converter: new CoversZoomToPercentageConverter(),
                    stringFormat: "{0}%");
            }
        }

        private ItemsPanelTemplate GetItemsPanelTemplateCache()
        {
            // This fixes an issue where WPF incorrectly sets parent virtualizing panel
            // when switching from standard to gourping views.
            return mainModel.AppSettings.ViewSettings.GroupingOrder == GroupableField.None ? standardItemsPanel : groupItemsPanel;
        }

        private ItemsPanelTemplate GetItemsPanelTemplate()
        {
            XNamespace pns = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
            XNamespace pctrls = "clr-namespace:Playnite.DesktopApp.Controls;assembly=Playnite.DesktopApp";
            XNamespace virtPanel = "clr-namespace:WpfToolkit.Controls;assembly=VirtualizingWrapPanel";
            var templateDoc = new XDocument(
                new XElement(pns + nameof(ItemsPanelTemplate),
                    new XElement(virtPanel + nameof(VirtualizingWrapPanel),
                        new XAttribute(nameof(VirtualizingWrapPanel.SpacingMode), SpacingMode.StartAndEndOnly),
                        new XAttribute(nameof(VirtualizingWrapPanel.IsGridLayoutEnabled), true),
                        new XAttribute(nameof(VirtualizingWrapPanel.AllowDifferentSizedItems), false))));

            return Xaml.FromString<ItemsPanelTemplate>(templateDoc.ToString());
        }
    }
}
