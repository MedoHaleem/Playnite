using Moq;
using NUnit.Framework;
using Playnite.Common;
using Playnite.Database;
using Playnite.FullscreenApp.Controls;
using Playnite.FullscreenApp.ViewModels;
using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Playnite.FullscreenApp.Tests.Controls
{
    [TestFixture]
    [Apartment(ApartmentState.STA)]
    public class GameListItemTests
    {
        private static void WaitFor(Func<bool> condition)
        {
            var watch = Stopwatch.StartNew();
            while (!condition() && watch.ElapsedMilliseconds < 5000)
            {
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
                Thread.Sleep(10);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void GameUpdatedFromWorkerThreadShowsNewCover(bool asyncImageLoading)
        {
            using (var tempDir = TempDirectory.Create())
            {
                var cover = Path.Combine(tempDir.TempPath, "cover.png");
                using (var bitmap = new Bitmap(34, 34))
                {
                    bitmap.Save(cover, ImageFormat.Png);
                }

                var settings = new PlayniteSettings();
                settings.Fullscreen.AsyncImageLoading = asyncImageLoading;
                var model = new FullscreenAppViewModel(Mock.Of<IGameDatabaseMain>(), null, null, new ResourceProvider(), null) { AppSettings = settings };
                var game = new Game("Game");
                var item = new GameListItem(model)
                {
                    Template = Xaml.FromString<ControlTemplate>(
                        "<ControlTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">" +
                        "<Image x:Name=\"PART_ImageCover\" /></ControlTemplate>"),
                    DataContext = new GamesCollectionViewEntry(game, null, settings)
                };
                Assert.IsTrue(item.ApplyTemplate());
                var image = (System.Windows.Controls.Image)item.Template.FindName("PART_ImageCover", item);

                var update = Task.Run(() => game.CoverImage = cover);
                WaitFor(() => update.IsCompleted);
                Assert.IsNull(update.Exception, "Updating a game that is visible on the list must work from any thread.");

                WaitFor(() => (image.Source as BitmapSource)?.PixelWidth == 34);
                Assert.AreEqual(34, (image.Source as BitmapSource)?.PixelWidth);
            }
        }
    }
}
