using Playnite.Behaviors;
using Playnite.Common;
using Playnite.Controls;
using Playnite.Converters;
using Playnite.DesktopApp.ViewModels;
using Playnite.SDK;
using Playnite.ViewModels;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace Playnite.DesktopApp.Controls.Views
{
    public class LibraryDetailsView : BaseGamesView
    {
        private ScrollViewer listScrollViewer;
        private long lastPrefetchTimestamp;

        static LibraryDetailsView()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(LibraryDetailsView), new FrameworkPropertyMetadata(typeof(LibraryDetailsView)));
        }

        public LibraryDetailsView() : base(DesktopView.Details)
        {
            Loaded += LibraryDetailsView_Loaded;
            Unloaded += LibraryDetailsView_Unloaded;
        }

        public LibraryDetailsView(DesktopAppViewModel mainModel) : base (DesktopView.Details, mainModel)
        {
            Loaded += LibraryDetailsView_Loaded;
            Unloaded += LibraryDetailsView_Unloaded;
        }

        private void LibraryDetailsView_Loaded(object sender, RoutedEventArgs e)
        {
            AttachScrollViewer();
        }

        private void LibraryDetailsView_Unloaded(object sender, RoutedEventArgs e)
        {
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
            if (mainModel?.AppSettings?.ShowIconsOnList != true ||
                !mainModel.AppSettings.AsyncImageLoading ||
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
            const int prefetchAheadCount = 20;
            for (int offset = 1; offset <= prefetchAheadCount; offset++)
            {
                int idx = startIndex + (offset * direction);
                if (idx < 0 || idx >= ListGames.Items.Count)
                {
                    break;
                }

                if (ListGames.Items[idx] is GamesCollectionViewEntry entry && !entry.Icon.IsNullOrEmpty())
                {
                    AsyncImageLoader.PrefetchImage(entry.Icon, GamesCollectionViewEntry.DetailsListIconProperties, true);
                }
            }
        }

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();

            if (ListGames != null)
            {
                ScrollViewerBehaviours.SetCustomScrollEnabled(ListGames, true);
                BindingTools.SetBinding(ListGames,
                    ScrollViewerBehaviours.SensitivityProperty,
                    mainModel.AppSettings,
                    $"{nameof(PlayniteSettings.DetailsViewListScrollOptions)}.{nameof(ScrollBehaviorOptions.Sensitivity)}");
                BindingTools.SetBinding(ListGames,
                    ScrollViewerBehaviours.SpeedProperty,
                    mainModel.AppSettings,
                    $"{nameof(PlayniteSettings.DetailsViewListScrollOptions)}.{nameof(ScrollBehaviorOptions.Speed)}",
                    converter: new TicksToTimeSpanConverter());
                BindingTools.SetBinding(ListGames,
                    ScrollViewerBehaviours.SmoothScrollEnabledProperty,
                    mainModel.AppSettings,
                    $"{nameof(PlayniteSettings.DetailsViewListScrollOptions)}.{nameof(ScrollBehaviorOptions.SmoothEnabled)}");

                VirtualizingPanel.SetCacheLengthUnit(ListGames, VirtualizationCacheLengthUnit.Page);
                VirtualizingPanel.SetCacheLength(ListGames, new VirtualizationCacheLength(1, 1));
                VirtualizingPanel.SetScrollUnit(ListGames, ScrollUnit.Pixel);
                VirtualizingPanel.SetIsVirtualizingWhenGrouping(ListGames, true);
                VirtualizingPanel.SetVirtualizationMode(ListGames, VirtualizationMode.Recycling);

                ListGames.Loaded -= ListGames_Loaded;
                ListGames.Loaded += ListGames_Loaded;
                AttachScrollViewer();
            }
        }
    }
}