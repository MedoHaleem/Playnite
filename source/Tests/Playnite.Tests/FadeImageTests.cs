using NUnit.Framework;
using Playnite.Common;
using Playnite.Controls;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Playnite.Tests
{
    [TestFixture]
    [Apartment(ApartmentState.STA)]
    public class FadeImageTests
    {
        private const int width = 800;
        private const int height = 450;
        private TempDirectory temp;
        private SynchronizationContext originalContext;

        [SetUp]
        public void SetUp()
        {
            temp = TempDirectory.Create();
            originalContext = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        }

        [TearDown]
        public void TearDown()
        {
            SynchronizationContext.SetSynchronizationContext(originalContext);
            temp.Dispose();
        }

        // Sharp edges with full contrast are the worst case for any kind of scaling.
        private string CreatePicture()
        {
            var visual = new DrawingVisual();
            var random = new Random(1);
            using (var context = visual.RenderOpen())
            {
                context.DrawRectangle(Brushes.Black, null, new Rect(0, 0, width, height));
                for (int i = 0; i < 150; i++)
                {
                    var color = Color.FromRgb((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256));
                    context.DrawRectangle(new SolidColorBrush(color), null, new Rect(random.Next(width), random.Next(height), random.Next(10, 200), random.Next(10, 200)));
                }
            }

            var path = Path.Combine(temp.TempPath, "picture.png");
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(path))
            {
                encoder.Save(stream);
            }

            return path;
        }

        private static void WaitFor(Func<bool> condition)
        {
            var watch = Stopwatch.StartNew();
            while (!condition())
            {
                Assert.Less(watch.ElapsedMilliseconds, 5000);
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                Thread.Sleep(5);
            }
        }

        private static FadeImage CreateImage(string picture)
        {
            var image = new FadeImage { AnimationEnabled = false, Width = width, Height = height, Source = picture };
            WaitFor(() => image.Image1.Source != null);
            return image;
        }

        private static byte[] Render(FadeImage image)
        {
            // Rendered bitmap ignores cache of the main element.
            var parent = new Border { Child = image, Background = Brushes.Black };
            parent.Measure(new Size(width, height));
            parent.Arrange(new Rect(0, 0, width, height));
            parent.UpdateLayout();
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(parent);
            parent.Child = null;
            var pixels = new byte[width * height * 4];
            bitmap.CopyPixels(pixels, width * 4, 0);
            return pixels;
        }

        [Test]
        public void BlurredImageLooksTheSameInLowerResolutionTest([Values(16, 39, 40, 60, 80, 100)] int blur, [Values] bool highQuality)
        {
            var image = CreateImage(CreatePicture());
            image.BlurAmount = blur;
            image.HighQualityBlur = highQuality;
            image.IsBlurEnabled = true;
            var cache = (BitmapCache)image.CacheMode;
            Assert.Less(cache.RenderAtScale, 1);
            var smaller = Render(image);
            cache.RenderAtScale = 1;
            var full = Render(image);
            double sum = 0;
            for (int i = 0; i < full.Length; i++)
            {
                sum += Math.Abs(full[i] - smaller[i]);
            }

            Assert.Less(sum / full.Length, 1);
        }

        [Test]
        public void CacheScaleTest()
        {
            var picture = CreatePicture();
            var image = CreateImage(picture);
            var cache = (BitmapCache)image.CacheMode;
            Assert.AreEqual(1, cache.RenderAtScale);
            Assert.IsNull(image.ImageHolder.Effect);

            image.BlurAmount = 60;
            Assert.AreEqual(1, cache.RenderAtScale);
            image.IsBlurEnabled = true;
            Assert.AreEqual(0.25, cache.RenderAtScale);
            Assert.AreEqual(60, ((BlurEffect)image.ImageHolder.Effect).Radius);
            image.BlurAmount = 5;
            Assert.AreEqual(1, cache.RenderAtScale);
            image.BlurAmount = 17;
            Assert.AreEqual(0.5, cache.RenderAtScale);
            image.IsBlurEnabled = false;
            Assert.AreEqual(1, cache.RenderAtScale);
            Assert.IsNull(image.ImageHolder.Effect);
        }

        [Test]
        public void BlurChangedWithoutImageTest()
        {
            var picture = CreatePicture();
            var image = CreateImage(picture);
            image.BlurAmount = 60;
            image.IsBlurEnabled = true;
            image.Source = null;
            WaitFor(() => image.Image1.Source == null);
            image.BlurAmount = 20;
            image.Source = picture;
            WaitFor(() => image.Image1.Source != null);
            Assert.AreEqual(20, ((BlurEffect)image.ImageHolder.Effect).Radius);
            Assert.AreEqual(0.5, ((BitmapCache)image.CacheMode).RenderAtScale);

            image.Source = null;
            WaitFor(() => image.Image1.Source == null);
            image.IsBlurEnabled = false;
            image.Source = picture;
            WaitFor(() => image.Image1.Source != null);
            Assert.IsNull(image.ImageHolder.Effect);
            Assert.AreEqual(1, ((BitmapCache)image.CacheMode).RenderAtScale);
        }

        [Test]
        public void CacheFromThemeIsKeptTest()
        {
            var image = CreateImage(CreatePicture());
            var cache = new BitmapCache(0.8);
            image.CacheMode = cache;
            image.BlurAmount = 60;
            image.IsBlurEnabled = true;
            Assert.AreSame(cache, image.CacheMode);
            Assert.AreEqual(0.8, cache.RenderAtScale);

            image.CacheMode = null;
            image.BlurAmount = 20;
            Assert.IsNull(image.CacheMode);
        }
    }
}
