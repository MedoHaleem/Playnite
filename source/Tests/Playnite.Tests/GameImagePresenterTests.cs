using NUnit.Framework;
using Playnite.Controls;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.Threading;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Playnite.Tests
{
    [TestFixture]
    [Apartment(ApartmentState.STA)]
    public class GameImagePresenterTests
    {
        private class Holder
        {
            public GamesCollectionViewEntry Game { get; set; }
        }

        private Func<string, bool, BitmapLoadProperties, BitmapSource> originalResolver;
        private TimeSpan originalTimeout;
        private Dictionary<string, BitmapSource> images;
        private Dictionary<string, ManualResetEventSlim> delays;
        private PlayniteSettings settings;

        private static BitmapSource CreateImage(int size)
        {
            var image = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, new byte[size * size * 4], size * 4);
            image.Freeze();
            return image;
        }

        [SetUp]
        public void SetUp()
        {
            originalResolver = AsyncImageLoader.ImageResolver;
            originalTimeout = GameImagePresenter.PreviousImageTimeout;
            GameImagePresenter.PreviousImageTimeout = TimeSpan.FromSeconds(30);
            settings = new PlayniteSettings { AsyncImageLoading = true, DefaultCoverSource = DefaultCoverSourceOptions.None };
            images = new Dictionary<string, BitmapSource>
            {
                { "cover1", CreateImage(1) },
                { "cover2", CreateImage(2) },
                { "icon1", CreateImage(3) }
            };
            delays = new Dictionary<string, ManualResetEventSlim>
            {
                { "cover1", new ManualResetEventSlim(true) },
                { "cover2", new ManualResetEventSlim(true) },
                { "icon1", new ManualResetEventSlim(true) },
                { "missing", new ManualResetEventSlim(true) }
            };

            var testImages = images;
            var testDelays = delays;
            AsyncImageLoader.ImageResolver = (source, cached, props) =>
            {
                Assert.IsFalse(cached);
                Assert.IsNull(props);
                testDelays[source].Wait(10000);
                return testImages.TryGetValue(source, out var image) ? image : null;
            };
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var delay in delays.Values)
            {
                delay.Set();
            }

            AsyncImageLoader.ImageResolver = originalResolver;
            GameImagePresenter.PreviousImageTimeout = originalTimeout;
        }

        private GamesCollectionViewEntry CreateEntry(string cover, string icon = null)
        {
            return new GamesCollectionViewEntry(new Game("test") { CoverImage = cover, Icon = icon }, null, settings);
        }

        private static void WaitFor(Func<bool> condition)
        {
            var limit = DateTime.Now.AddSeconds(5);
            while (!condition())
            {
                Assert.IsTrue(DateTime.Now < limit, "Condition was not met in time.");
                ProcessMessages();
                Thread.Sleep(1);
            }
        }

        private static void ProcessMessages()
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
        }

        [Test]
        public void ImageFollowsDataContextTest()
        {
            var cover = new Image();
            var icon = new Image();
            GameImagePresenter.Attach(cover, GameImageType.Cover, nameof(Holder.Game), false, settings);
            GameImagePresenter.Attach(icon, GameImageType.Icon, null, false, settings);
            var entry = CreateEntry("cover1", "icon1");
            cover.DataContext = new Holder { Game = entry };
            icon.DataContext = entry;
            WaitFor(() => cover.Source == images["cover1"] && icon.Source == images["icon1"]);

            cover.DataContext = new Holder { Game = CreateEntry("cover2") };
            icon.DataContext = CreateEntry("cover2");
            WaitFor(() => cover.Source == images["cover2"] && icon.Source == null);

            cover.DataContext = null;
            WaitFor(() => cover.Source == null);
        }

        [Test]
        public void ImageFollowsGameChangesTest()
        {
            var image = new Image();
            var entry = CreateEntry("cover1");
            GameImagePresenter.Attach(image, GameImageType.Cover, null, false, settings);
            image.DataContext = entry;
            WaitFor(() => image.Source == images["cover1"]);

            entry.Game.CoverImage = "cover2";
            WaitFor(() => image.Source == images["cover2"]);

            var thread = new Thread(() => entry.Game.CoverImage = "cover1");
            thread.Start();
            thread.Join();
            WaitFor(() => image.Source == images["cover1"]);

            entry.Game.CoverImage = null;
            Assert.IsNull(image.Source);

            entry.Game.CoverImage = "missing";
            entry.Game.CoverImage = "cover2";
            WaitFor(() => image.Source == images["cover2"]);
            image.DataContext = CreateEntry("missing");
            WaitFor(() => image.Source == null);
        }

        [Test]
        public void OutdatedImageIsNotShownTest()
        {
            var image = new Image();
            GameImagePresenter.Attach(image, GameImageType.Cover, null, false, settings);
            delays["cover1"].Reset();
            image.DataContext = CreateEntry("cover1");
            ProcessMessages();
            Assert.IsNull(image.Source);

            image.DataContext = CreateEntry("cover2");
            WaitFor(() => image.Source == images["cover2"]);
            delays["cover1"].Set();
            for (var i = 0; i < 20; i++)
            {
                Thread.Sleep(5);
                ProcessMessages();
                Assert.AreSame(images["cover2"], image.Source);
            }
        }

        [Test]
        public void PreviousImageIsRemovedWhenLoadingIsSlowTest()
        {
            var image = new Image();
            GameImagePresenter.Attach(image, GameImageType.Cover, null, false, settings);
            image.DataContext = CreateEntry("cover1");
            WaitFor(() => image.Source == images["cover1"]);

            GameImagePresenter.PreviousImageTimeout = TimeSpan.FromMilliseconds(50);
            delays["cover2"].Reset();
            image.DataContext = CreateEntry("cover2");
            ProcessMessages();
            Assert.AreSame(images["cover1"], image.Source);
            WaitFor(() => image.Source == null);

            delays["cover2"].Set();
            WaitFor(() => image.Source == images["cover2"]);
        }

        [Test]
        public void PreviousImageIsRemovedDuringQuickChangesTest()
        {
            var image = new Image();
            GameImagePresenter.Attach(image, GameImageType.Cover, null, false, settings);
            image.DataContext = CreateEntry("cover1");
            WaitFor(() => image.Source == images["cover1"]);

            // Game is changed again before its cover is loaded, for example by holding an arrow key.
            GameImagePresenter.PreviousImageTimeout = TimeSpan.FromMilliseconds(100);
            delays["cover2"].Reset();
            var changes = 0;
            WaitFor(() =>
            {
                changes++;
                image.DataContext = CreateEntry("cover2");
                Thread.Sleep(10);
                return image.Source == null;
            });

            Assert.IsTrue(changes < 50, changes.ToString());
            delays["cover2"].Set();
            WaitFor(() => image.Source == images["cover2"]);
        }

        [Test]
        public void LoadedImageDoesNotBlinkWhenThreadIsBusyTest()
        {
            var image = new Image();
            GameImagePresenter.Attach(image, GameImageType.Cover, null, false, settings);
            image.DataContext = CreateEntry("cover1");
            WaitFor(() => image.Source == images["cover1"]);

            GameImagePresenter.PreviousImageTimeout = TimeSpan.FromMilliseconds(30);
            var shown = new List<ImageSource>();
            var descriptor = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(Image.SourceProperty, typeof(Image));
            EventHandler sourceChanged = (_, __) => shown.Add(image.Source);
            descriptor.AddValueChanged(image, sourceChanged);
            for (int i = 0; i < 5; i++)
            {
                // Add-ons can do some work every time a game is selected, new image is loaded long before that ends.
                var cover = i % 2 == 0 ? "cover2" : "cover1";
                Dispatcher.CurrentDispatcher.Invoke(() =>
                {
                    image.DataContext = CreateEntry(cover);
                    Thread.Sleep(100);
                });
                WaitFor(() => image.Source == images[cover]);
            }

            descriptor.RemoveValueChanged(image, sourceChanged);
            CollectionAssert.DoesNotContain(shown, null);
            Assert.AreEqual(5, shown.Count);
        }

        [Test]
        public void SynchronousLoadingTest()
        {
            using (var temp = Playnite.Common.TempDirectory.Create())
            {
                var file = System.IO.Path.Combine(temp.TempPath, "cover.png");
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(images["cover2"]));
                using (var stream = System.IO.File.Create(file))
                {
                    encoder.Save(stream);
                }

                settings.AsyncImageLoading = false;
                var image = new Image { DataContext = CreateEntry(file) };
                GameImagePresenter.Attach(image, GameImageType.Cover, null, false, settings);
                ProcessMessages();
                Assert.AreEqual(2, ((BitmapSource)image.Source).PixelWidth);
            }
        }

        [Test]
        public void UnusedImageIsReleasedTest()
        {
            var entry = CreateEntry("cover1");
            WeakReference createImage()
            {
                var image = new Image { DataContext = entry };
                GameImagePresenter.Attach(image, GameImageType.Cover, null, false, settings);
                WaitFor(() => image.Source == images["cover1"]);
                return new WeakReference(image);
            }

            var references = new List<WeakReference>();
            for (var i = 0; i < 30; i++)
            {
                references.Add(createImage());
            }

            ProcessMessages();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            // Without compiler optimizations every waiting loader thread keeps its last request alive, there are up to 6 threads.
            Assert.LessOrEqual(references.FindAll(a => a.IsAlive).Count, 6);
            GC.KeepAlive(entry);
        }
    }
}
