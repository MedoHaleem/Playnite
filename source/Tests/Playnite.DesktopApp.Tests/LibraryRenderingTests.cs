using NUnit.Framework;
using Playnite.Common;
using Playnite.Controls;
using Playnite.Controllers;
using Playnite.Database;
using Playnite.DesktopApp.Controls;
using Playnite.DesktopApp.Controls.Views;
using Playnite.DesktopApp.ViewModels;
using Playnite.Plugins;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.Tests.Database;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WpfToolkit.Controls;

namespace Playnite.DesktopApp.Tests
{
    [TestFixture]
    [Apartment(ApartmentState.STA)]
    public class LibraryRenderingTests
    {
        private TempDirectory tempDirectory;
        private TestGameDatabase database;
        private ExtensionFactory extensions;
        private PlayniteSettings settings;
        private DesktopAppViewModel mainModel;

        [SetUp]
        public void Setup()
        {
            ImageSourceManager.Cache.Clear();
            AsyncImageLoader.ClearPrefetchQueue();
            AsyncImageLoader.NotifyScrollVelocity(0);

            tempDirectory = TempDirectory.Create(dirName: $"{nameof(LibraryRenderingTests)}_{TestContext.CurrentContext.Test.Name}");
            database = new TestGameDatabase(tempDirectory.TempPath);
            database.OpenDatabase();
            extensions = new ExtensionFactory(database, new GameControllerFactory(), null);
            settings = new PlayniteSettings
            {
                AsyncImageLoading = true
            };
            mainModel = CreateMainModel();
        }

        [TearDown]
        public void Teardown()
        {
            AsyncImageLoader.NotifyScrollVelocity(0);
            AsyncImageLoader.ClearPrefetchQueue();
            ImageSourceManager.Cache.Clear();

            extensions?.Dispose();
            database?.Dispose();
            tempDirectory?.Dispose();
        }

        private DesktopAppViewModel CreateMainModel()
        {
            var model = new DesktopAppViewModel(
                database,
                null,
                null,
                new ResourceProvider(),
                extensions)
            {
                AppSettings = settings
            };
            typeof(DesktopAppViewModel)
                .GetMethod("InitializeCommands", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.Invoke(model, null);
            return model;
        }

        private static string CreateTestPng(string directory, string fileName, int width, int height, Color color)
        {
            var path = Path.Combine(directory, fileName);
            using (var bmp = new Bitmap(width, height, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(color);
                }

                bmp.Save(path, ImageFormat.Png);
            }

            return path;
        }

        private static ControlTemplate CreateGameListItemTemplate(bool includePanelHost, bool includeCover, bool includeIcon = false)
        {
            var inner = string.Empty;
            if (includeCover)
            {
                inner += "<Image x:Name=\"PART_ImageCover\" />";
            }

            if (includeIcon)
            {
                inner += "<Image x:Name=\"PART_ImageIcon\" />";
            }

            var content = includePanelHost
                ? $"<Border x:Name=\"PART_PanelHost\">{inner}</Border>"
                : $"<Grid>{inner}</Grid>";

            var xaml =
                $"<ControlTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" " +
                $"xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" " +
                $"xmlns:pc=\"clr-namespace:Playnite.DesktopApp.Controls;assembly=Playnite.DesktopApp\" " +
                $"TargetType=\"{{x:Type pc:GameListItem}}\">{content}</ControlTemplate>";

            return (ControlTemplate)XamlReader.Parse(xaml);
        }

        private static ControlTemplate CreateViewTemplate(Type targetType)
        {
            var xaml =
                $"<ControlTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" " +
                $"xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" " +
                $"xmlns:p=\"clr-namespace:Playnite.Controls;assembly=Playnite\" " +
                $"xmlns:v=\"clr-namespace:Playnite.DesktopApp.Controls.Views;assembly=Playnite.DesktopApp\" " +
                $"TargetType=\"{{x:Type v:{targetType.Name}}}\">" +
                $"<p:ExtendedListBox x:Name=\"PART_ListGames\" />" +
                $"</ControlTemplate>";

            return (ControlTemplate)XamlReader.Parse(xaml);
        }

        private static void PumpDispatcherUntil(Func<bool> condition, int timeoutMs = 5000)
        {
            var sw = Stopwatch.StartNew();
            while (!condition() && sw.ElapsedMilliseconds < timeoutMs)
            {
                var frame = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(
                    DispatcherPriority.Background,
                    new Action(() => frame.Continue = false));
                Dispatcher.PushFrame(frame);
                Thread.Sleep(10);
            }
        }

        [Test]
        [Apartment(ApartmentState.STA)]
        public void GameListItem_LazyContextMenu_NotEagerlyAllocatedOnApplyTemplate()
        {
            var item = new GameListItem(mainModel)
            {
                Template = CreateGameListItemTemplate(includePanelHost: true, includeCover: true)
            };

            Assert.IsTrue(item.ApplyTemplate());
            var panelHost = item.Template.FindName("PART_PanelHost", item) as FrameworkElement;
            Assert.IsNotNull(panelHost);
            Assert.IsNull(panelHost.ContextMenu, "ContextMenu must not be eagerly allocated in OnApplyTemplate.");

            var popupControlServiceType = typeof(ContextMenu).Assembly.GetType("System.Windows.Controls.PopupControlService");
            Assert.IsNotNull(popupControlServiceType);
            var currentProperty = popupControlServiceType.GetProperty("Current", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(currentProperty);
            var popupService = currentProperty.GetValue(null);
            Assert.IsNotNull(popupService);

            var raiseContextMenuOpeningMethod = popupControlServiceType.GetMethod(
                "RaiseContextMenuOpeningEvent",
                BindingFlags.NonPublic | BindingFlags.Instance,
                null,
                new[] { typeof(IInputElement), typeof(double), typeof(double), typeof(bool) },
                null);
            Assert.IsNotNull(raiseContextMenuOpeningMethod);

            GameMenu menu = null;
            try
            {
                var handled = (bool)raiseContextMenuOpeningMethod.Invoke(popupService, new object[] { panelHost, 10.0, 10.0, true });
                Assert.IsTrue(handled, "First right-click must open and handle the lazy GameMenu.");

                menu = panelHost.ContextMenu as GameMenu;
                Assert.IsNotNull(menu, "PanelHost.ContextMenu must be assigned to a GameMenu on first right-click.");
                Assert.IsTrue(menu.IsOpen, "GameMenu must be open on the very first right-click.");
                Assert.AreSame(panelHost, menu.PlacementTarget);
                Assert.AreEqual(PlacementMode.MousePoint, menu.Placement);
            }
            finally
            {
                if (menu != null)
                {
                    menu.IsOpen = false;
                }
            }
        }

        [Test]
        [Apartment(ApartmentState.STA)]
        public void GameListItem_BitmapCache_AppliesToImageCoverOnlyWithoutClearType()
        {
            settings.DisableHwAcceleration = false;
            var item = new GameListItem(mainModel)
            {
                Template = CreateGameListItemTemplate(includePanelHost: true, includeCover: true)
            };

            Assert.IsTrue(item.ApplyTemplate());
            var imageCover = item.Template.FindName("PART_ImageCover", item) as System.Windows.Controls.Image;
            Assert.IsNotNull(imageCover);

            Assert.IsNull(item.CacheMode, "GameListItem.CacheMode must remain null so outer glows and text are not clipped or fringed.");

            if ((System.Windows.Media.RenderCapability.Tier >> 16) >= 2)
            {
                var cache = imageCover.CacheMode as System.Windows.Media.BitmapCache;
                Assert.IsNotNull(cache, "ImageCover.CacheMode should be BitmapCache when hardware acceleration is enabled and tier >= 2.");
                Assert.IsFalse(cache.EnableClearType, "ImageCover BitmapCache must set EnableClearType = false.");
                Assert.IsTrue(cache.SnapsToDevicePixels);
            }
        }

        [Test]
        public void GameListItem_CacheHitFastPath_SetsCoverSynchronouslyWithoutAsyncDecode()
        {
            var coverPath = CreateTestPng(tempDirectory.TempPath, "cached_cover.png", 32, 48, Color.CornflowerBlue);
            var props = GamesCollectionViewEntry.GridViewCoverProperties;
            var cachedBitmap = ImageSourceManager.GetImage(coverPath, true, props);
            Assert.IsNotNull(cachedBitmap);
            Assert.IsTrue(ImageSourceManager.TryGetCachedImage(coverPath, props, out var verifiedCached));
            Assert.AreSame(cachedBitmap, verifiedCached);

            // Delete backing file so only the synchronous in-memory cache fast path can succeed.
            File.Delete(coverPath);

            var game = new Game("Cached Game") { CoverImage = coverPath };
            var entry = new GamesCollectionViewEntry(game, null, settings);

            var item = new GameListItem(mainModel)
            {
                Template = CreateGameListItemTemplate(includePanelHost: true, includeCover: true)
            };
            Assert.IsTrue(item.ApplyTemplate());
            var imageCover = item.Template.FindName("PART_ImageCover", item) as System.Windows.Controls.Image;
            Assert.IsNotNull(imageCover);

            item.DataContext = entry;

            Assert.AreSame(cachedBitmap, imageCover.Source, "Cache-hit cover must be assigned synchronously without AsyncImageLoader.");
        }

        [Test]
        public void GameListItem_RapidDataContextRecycling_CancelsStaleRequestAndAppliesLatest()
        {
            var coverA = CreateTestPng(tempDirectory.TempPath, "cover_a.png", 24, 24, Color.Red);
            var coverB = CreateTestPng(tempDirectory.TempPath, "cover_b.png", 44, 44, Color.Green);
            var props = GamesCollectionViewEntry.GridViewCoverProperties;

            var entryA = new GamesCollectionViewEntry(new Game("Game A") { CoverImage = coverA }, null, settings);
            var entryB = new GamesCollectionViewEntry(new Game("Game B") { CoverImage = coverB }, null, settings);

            var item = new GameListItem(mainModel)
            {
                Template = CreateGameListItemTemplate(includePanelHost: true, includeCover: true)
            };
            Assert.IsTrue(item.ApplyTemplate());
            var imageCover = item.Template.FindName("PART_ImageCover", item) as System.Windows.Controls.Image;
            Assert.IsNotNull(imageCover);

            // Pause workers briefly so rapid container recycling queues A then immediately cancels A for B.
            AsyncImageLoader.NotifyScrollVelocity(5000);
            item.DataContext = entryA;
            item.DataContext = entryB;
            AsyncImageLoader.NotifyScrollVelocity(0);

            PumpDispatcherUntil(() => imageCover.Source is BitmapSource bs && bs.PixelWidth == 44);

            var finalBitmap = imageCover.Source as BitmapSource;
            Assert.IsNotNull(finalBitmap, "Latest recycled item cover should finish loading.");
            Assert.AreEqual(44, finalBitmap.PixelWidth, "Only Game B's cover should be applied after rapid recycling.");
            Assert.IsFalse(ImageSourceManager.TryGetCachedImage(coverA, props, out _), "Cancelled Game A request must not decode into cache.");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void GameListItem_GameUpdatedFromWorkerThread_ShowsNewImages(bool asyncImageLoading)
        {
            settings.AsyncImageLoading = asyncImageLoading;
            var game = new Game("Game");
            database.Games.Add(game);
            var updateCount = 0;
            database.Games.ItemUpdated += (_, __) => updateCount++;

            var item = new GameListItem(mainModel)
            {
                Template = CreateGameListItemTemplate(includePanelHost: false, includeCover: true, includeIcon: true),
                DataContext = new GamesCollectionViewEntry(database.Games[game.Id], null, settings)
            };
            Assert.IsTrue(item.ApplyTemplate());
            var imageCover = item.Template.FindName("PART_ImageCover", item) as System.Windows.Controls.Image;
            var imageIcon = item.Template.FindName("PART_ImageIcon", item) as System.Windows.Controls.Image;

            // This is how metadata download updates games.
            var updatedGame = database.Games[game.Id].GetClone();
            updatedGame.CoverImage = CreateTestPng(tempDirectory.TempPath, "worker_cover.png", 34, 34, Color.Red);
            updatedGame.Icon = CreateTestPng(tempDirectory.TempPath, "worker_icon.png", 18, 18, Color.Green);
            updatedGame.UserScore = 77;
            updatedGame.Version = "2.0";
            var update = Task.Run(() => database.Games.Update(updatedGame));
            PumpDispatcherUntil(() => update.IsCompleted);

            Assert.IsNull(update.Exception, "Updating a game that is visible on the list must work from any thread.");
            Assert.AreEqual(1, updateCount);
            Assert.AreEqual(77, database.Games[game.Id].UserScore);
            Assert.AreEqual("2.0", database.Games[game.Id].Version);

            PumpDispatcherUntil(() => (imageCover.Source as BitmapSource)?.PixelWidth == 34 && (imageIcon.Source as BitmapSource)?.PixelWidth == 18);
            Assert.AreEqual(34, (imageCover.Source as BitmapSource)?.PixelWidth);
            Assert.AreEqual(18, (imageIcon.Source as BitmapSource)?.PixelWidth);
        }

        [Test]
        public void LibraryGridView_And_LibraryDetailsView_ConfigurePageVirtualizationRecycling()
        {
            var gridView = new LibraryGridView(mainModel)
            {
                Template = CreateViewTemplate(typeof(LibraryGridView))
            };
            Assert.IsTrue(gridView.ApplyTemplate());
            Assert.IsNotNull(gridView.ListGames);
            Assert.AreEqual(VirtualizationMode.Recycling, VirtualizingPanel.GetVirtualizationMode(gridView.ListGames));
            Assert.IsTrue(VirtualizingPanel.GetIsVirtualizingWhenGrouping(gridView.ListGames));
            Assert.AreEqual(ScrollUnit.Pixel, VirtualizingPanel.GetScrollUnit(gridView.ListGames));
            Assert.AreEqual(VirtualizationCacheLengthUnit.Page, VirtualizingPanel.GetCacheLengthUnit(gridView.ListGames));
            PumpDispatcherUntil(() => VirtualizingPanel.GetCacheLength(gridView.ListGames) == new VirtualizationCacheLength(1, 1));
            Assert.AreEqual(new VirtualizationCacheLength(1, 1), VirtualizingPanel.GetCacheLength(gridView.ListGames));

            var wrapPanel = gridView.ListGames.ItemsPanel.LoadContent() as VirtualizingWrapPanel;
            Assert.IsNotNull(wrapPanel);
            Assert.AreEqual(SpacingMode.StartAndEndOnly, wrapPanel.SpacingMode);
            Assert.IsTrue(wrapPanel.IsGridLayoutEnabled);
            Assert.IsFalse(wrapPanel.AllowDifferentSizedItems);

            var detailsView = new LibraryDetailsView(mainModel)
            {
                Template = CreateViewTemplate(typeof(LibraryDetailsView))
            };
            Assert.IsTrue(detailsView.ApplyTemplate());
            Assert.IsNotNull(detailsView.ListGames);
            Assert.AreEqual(VirtualizationMode.Recycling, VirtualizingPanel.GetVirtualizationMode(detailsView.ListGames));
            Assert.IsTrue(VirtualizingPanel.GetIsVirtualizingWhenGrouping(detailsView.ListGames));
            Assert.AreEqual(ScrollUnit.Pixel, VirtualizingPanel.GetScrollUnit(detailsView.ListGames));
            Assert.AreEqual(VirtualizationCacheLengthUnit.Page, VirtualizingPanel.GetCacheLengthUnit(detailsView.ListGames));
            Assert.AreEqual(new VirtualizationCacheLength(1, 1), VirtualizingPanel.GetCacheLength(detailsView.ListGames));
        }

        [Test]
        public void LibraryGridView_BuildsVisibleItemsBeforeOffScreenPages()
        {
            var visibleOnly = new VirtualizationCacheLength(0, 0);
            var withOffScreenPages = new VirtualizationCacheLength(1, 1);
            var gridView = new LibraryGridView(mainModel)
            {
                Template = CreateViewTemplate(typeof(LibraryGridView))
            };
            Assert.IsTrue(gridView.ApplyTemplate());
            VirtualizationCacheLength cacheLength() => VirtualizingPanel.GetCacheLength(gridView.ListGames);
            Assert.AreEqual(visibleOnly, cacheLength());
            PumpDispatcherUntil(() => cacheLength() == withOffScreenPages);
            Assert.AreEqual(withOffScreenPages, cacheLength());

            var items = new System.Collections.ObjectModel.ObservableCollection<string> { "a", "b" };
            gridView.ListGames.ItemsSource = items;
            Assert.AreEqual(visibleOnly, cacheLength(), "New list");
            PumpDispatcherUntil(() => cacheLength() == withOffScreenPages);
            Assert.AreEqual(withOffScreenPages, cacheLength());

            items.Add("c");
            Assert.AreEqual(withOffScreenPages, cacheLength(), "A single change doesn't build everything again");

            gridView.ListGames.Items.Refresh();
            gridView.ListGames.Items.Refresh();
            Assert.AreEqual(visibleOnly, cacheLength(), "Refresh");
            PumpDispatcherUntil(() => cacheLength() == withOffScreenPages);
            Assert.AreEqual(withOffScreenPages, cacheLength());
        }
    }
}
