using NUnit.Framework;
using Playnite.Common;
using Playnite.Database;
using Playnite.SDK;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Playnite.Tests
{
    [TestFixture]
    public class ImageLoadingPerformanceTests
    {
        private static byte[] CreateEncodedImageBytes(int width, int height, ImageFormat format)
        {
            using (var bmp = new Bitmap(width, height, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.DarkSlateBlue);
                    using (var brush = new SolidBrush(Color.Coral))
                    {
                        g.FillRectangle(brush, 10, 10, Math.Max(1, width / 2), Math.Max(1, height / 2));
                    }
                }

                using (var ms = new MemoryStream())
                {
                    bmp.Save(ms, format);
                    return ms.ToArray();
                }
            }
        }

        private static BitmapSource CreateDummyBitmapSource(int width = 10, int height = 10)
        {
            var bytes = CreateEncodedImageBytes(width, height, ImageFormat.Png);
            using (var ms = new MemoryStream(bytes))
            {
                return BitmapExtensions.BitmapFromStream(ms);
            }
        }

        [Test]
        public void TryReadImageDimensionsFast_ValidFormats_Test()
        {
            var cases = new[]
            {
                (Format: ImageFormat.Png, Width: 321, Height: 245, Name: "PNG"),
                (Format: ImageFormat.Jpeg, Width: 600, Height: 900, Name: "JPEG"),
                (Format: ImageFormat.Bmp, Width: 192, Height: 108, Name: "BMP"),
                (Format: ImageFormat.Gif, Width: 128, Height: 256, Name: "GIF"),
            };

            foreach (var c in cases)
            {
                var data = CreateEncodedImageBytes(c.Width, c.Height, c.Format);
                using (var ms = new MemoryStream(data))
                {
                    ms.Position = data.Length / 2; // verify it seeks to 0 internally
                    Assert.IsTrue(
                        Images.TryReadImageDimensionsFast(ms, out var w, out var h),
                        $"Expected fast parse to succeed for {c.Name}");
                    Assert.AreEqual(c.Width, w, $"Width mismatch for {c.Name}");
                    Assert.AreEqual(c.Height, h, $"Height mismatch for {c.Name}");
                    Assert.AreEqual(0, ms.Position, $"Stream position should be reset to 0 for {c.Name}");
                }
            }
        }

        [Test]
        public void TryReadImageDimensionsFast_TopDownBmp_And_UnsupportedOrTruncated_Test()
        {
            // Top-down BMP (negative height in BITMAPINFOHEADER)
            var bmpBytes = CreateEncodedImageBytes(144, 96, ImageFormat.Bmp);
            var topDown = (byte[])bmpBytes.Clone();
            int negHeight = -96;
            topDown[22] = (byte)(negHeight & 0xFF);
            topDown[23] = (byte)((negHeight >> 8) & 0xFF);
            topDown[24] = (byte)((negHeight >> 16) & 0xFF);
            topDown[25] = (byte)((negHeight >> 24) & 0xFF);
            using (var ms = new MemoryStream(topDown))
            {
                Assert.IsTrue(Images.TryReadImageDimensionsFast(ms, out var w, out var h));
                Assert.AreEqual(144, w);
                Assert.AreEqual(96, h);
            }

            // Truncated PNG
            using (var ms = new MemoryStream(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0 }))
            {
                Assert.IsFalse(Images.TryReadImageDimensionsFast(ms, out _, out _));
            }

            // Truncated JPEG (SOI followed by SOS without SOF)
            using (var ms = new MemoryStream(new byte[] { 0xFF, 0xD8, 0xFF, 0xDA, 0x00, 0x02 }))
            {
                Assert.IsFalse(Images.TryReadImageDimensionsFast(ms, out _, out _));
            }

            // WebP signature (unsupported by fast parser, handled by Magick)
            var webp = new byte[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F', 0, 0, 0, 0, (byte)'W', (byte)'E', (byte)'B', (byte)'P' };
            using (var ms = new MemoryStream(webp))
            {
                Assert.IsFalse(Images.TryReadImageDimensionsFast(ms, out _, out _));
            }

            // Empty / random bytes
            using (var ms = new MemoryStream(new byte[0]))
            {
                Assert.IsFalse(Images.TryReadImageDimensionsFast(ms, out _, out _));
            }
        }

        [Test]
        public void BitmapLoadProperties_HashCode_And_Operators_Test()
        {
            var a = new BitmapLoadProperties(200, 300, new DpiScale(1.5, 1.5), ImageLoadScaling.BitmapDotNet)
            {
                Source = "cover.jpg"
            };
            var b = new BitmapLoadProperties(200, 300, new DpiScale(1.5, 1.5), ImageLoadScaling.BitmapDotNet)
            {
                Source = "cover.jpg"
            };
            var c = new BitmapLoadProperties(200, 300, null, ImageLoadScaling.BitmapDotNet)
            {
                Source = "cover.jpg"
            };
            BitmapLoadProperties nullProps = null;

            Assert.AreEqual(a, b);
            Assert.AreEqual(a.GetHashCode(), b.GetHashCode());
            Assert.IsFalse(a.Equals(c));
            Assert.IsFalse(c.Equals(a));

            Assert.IsTrue(nullProps != a);
            Assert.IsTrue(a != nullProps);
            Assert.IsFalse(nullProps == a);
            Assert.IsFalse(a == nullProps);
            Assert.IsTrue(nullProps == (BitmapLoadProperties)null);
            Assert.IsFalse(nullProps != (BitmapLoadProperties)null);
        }

        [Test]
        public void ImageSourceManager_CompositeKeyCache_And_TryGetCachedImage_Test()
        {
            ImageSourceManager.Cache.Clear();
            using (var temp = TempDirectory.Create())
            {
                var filePath = Path.Combine(temp.TempPath, "cover.png");
                File.WriteAllBytes(filePath, CreateEncodedImageBytes(400, 600, ImageFormat.Png));

                var smallProps = new BitmapLoadProperties(100, 0);
                var largeProps = new BitmapLoadProperties(250, 0);

                Assert.IsFalse(ImageSourceManager.TryGetCachedImage(filePath, smallProps, out _));
                Assert.IsFalse(ImageSourceManager.TryGetCachedImage(filePath, largeProps, out _));

                var smallBmp = ImageSourceManager.GetImage(filePath, true, smallProps);
                var largeBmp = ImageSourceManager.GetImage(filePath, true, largeProps);

                Assert.IsNotNull(smallBmp);
                Assert.IsNotNull(largeBmp);
                Assert.AreEqual(100, smallBmp.PixelWidth);
                Assert.AreEqual(250, largeBmp.PixelWidth);

                // Both variants must remain cached simultaneously without evicting one another.
                Assert.IsTrue(ImageSourceManager.TryGetCachedImage(filePath, smallProps, out var cachedSmall));
                Assert.IsTrue(ImageSourceManager.TryGetCachedImage(filePath, largeProps, out var cachedLarge));
                Assert.AreSame(smallBmp, cachedSmall);
                Assert.AreSame(largeBmp, cachedLarge);
            }
        }

        [Test]
        public void FileSystem_ReadFileToMemoryStreamSafe_ThrowsImmediatelyOnMissingFile_Test()
        {
            var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".png");
            var sw = Stopwatch.StartNew();
            Assert.Throws<FileNotFoundException>(() => FileSystem.ReadFileToMemoryStreamSafe(missing, retryAttempts: 5));
            sw.Stop();
            Assert.Less(sw.ElapsedMilliseconds, 400, "Missing file should not incur retry delay.");
        }

        [Test]
        public void AsyncImageLoader_CancelledRequest_NeverInvokesResolver_Test()
        {
            var originalResolver = AsyncImageLoader.ImageResolver;
            try
            {
                var resolvedSources = new ConcurrentBag<string>();
                var dummy = CreateDummyBitmapSource();
                var activeDone = new ManualResetEventSlim(false);

                AsyncImageLoader.ImageResolver = (source, cached, props) =>
                {
                    resolvedSources.Add(source);
                    return dummy;
                };

                AsyncImageLoader.NotifyScrollVelocity(5000);
                Assert.IsTrue(AsyncImageLoader.IsFastScrolling);

                var cancelledId = AsyncImageLoader.RequestImage("cancelled-item.png", null, false, _ =>
                {
                    Assert.Fail("Cancelled callback must never execute.");
                });
                AsyncImageLoader.CancelRequest(cancelledId);

                var activeId = AsyncImageLoader.RequestImage("active-item.png", null, false, bmp =>
                {
                    Assert.IsNotNull(bmp);
                    activeDone.Set();
                });

                AsyncImageLoader.NotifyScrollVelocity(0);
                Assert.IsTrue(activeDone.Wait(5000), "Active request did not complete in time.");
                Assert.IsFalse(resolvedSources.Contains("cancelled-item.png"), "Cancelled request invoked ImageResolver.");
                Assert.IsTrue(resolvedSources.Contains("active-item.png"));
                Assert.Greater(activeId, cancelledId);
            }
            finally
            {
                AsyncImageLoader.NotifyScrollVelocity(0);
                AsyncImageLoader.ImageResolver = originalResolver;
            }
        }

        [Test]
        public void AsyncImageLoader_LifoOrdering_NewestRequestsRunFirst_Test()
        {
            var originalResolver = AsyncImageLoader.ImageResolver;
            try
            {
                var dummy = CreateDummyBitmapSource();
                var order = new ConcurrentQueue<int>();
                const int total = 24;
                var allDone = new CountdownEvent(total);

                AsyncImageLoader.ImageResolver = (source, cached, props) =>
                {
                    int idx = int.Parse(source);
                    order.Enqueue(idx);
                    Thread.Sleep(5);
                    return dummy;
                };

                // Hold workers briefly in fast-scroll pause while pushing items 0..23
                AsyncImageLoader.NotifyScrollVelocity(5000);
                for (int i = 0; i < total; i++)
                {
                    AsyncImageLoader.RequestImage(i.ToString(), null, false, _ => allDone.Signal());
                }

                AsyncImageLoader.NotifyScrollVelocity(0);
                Assert.IsTrue(allDone.Wait(10000), "LIFO batch did not complete in time.");

                var orderList = order.ToList();
                Assert.AreEqual(total, orderList.Count);
                // With LIFO, the newest item (total - 1) must be started near the front and before item 0.
                int posNewest = orderList.IndexOf(total - 1);
                int posOldest = orderList.IndexOf(0);
                Assert.Less(posNewest, posOldest, $"Expected LIFO order: newest at {posNewest}, oldest at {posOldest}");
            }
            finally
            {
                AsyncImageLoader.NotifyScrollVelocity(0);
                AsyncImageLoader.ImageResolver = originalResolver;
            }
        }

        [Test]
        public void AsyncImageLoader_Prefetch_SkipsCached_And_RunsAfterVisible_Test()
        {
            var originalResolver = AsyncImageLoader.ImageResolver;
            ImageSourceManager.Cache.Clear();
            AsyncImageLoader.ClearPrefetchQueue();
            try
            {
                var dummy = CreateDummyBitmapSource();
                using (var temp = TempDirectory.Create())
                {
                    var cachedPath = Path.Combine(temp.TempPath, "cached.png");
                    File.WriteAllBytes(cachedPath, CreateEncodedImageBytes(64, 64, ImageFormat.Png));
                    var props = new BitmapLoadProperties(32, 0);
                    Assert.IsNotNull(ImageSourceManager.GetImage(cachedPath, true, props));

                    var calls = new ConcurrentQueue<string>();
                    var visibleDone = new ManualResetEventSlim(false);
                    var prefetchDone = new ManualResetEventSlim(false);

                    AsyncImageLoader.ImageResolver = (source, cached, loadProps) =>
                    {
                        calls.Enqueue(source);
                        if (source == "prefetch-uncached.png")
                        {
                            prefetchDone.Set();
                        }
                        return dummy;
                    };

                    AsyncImageLoader.NotifyScrollVelocity(5000);
                    AsyncImageLoader.PrefetchImage(cachedPath, props, true); // already cached -> must be skipped
                    AsyncImageLoader.PrefetchImage("prefetch-uncached.png", null, false);
                    AsyncImageLoader.RequestImage("visible.png", null, false, _ => visibleDone.Set());
                    AsyncImageLoader.NotifyScrollVelocity(0);

                    Assert.IsTrue(visibleDone.Wait(5000), "Visible request did not complete.");
                    Assert.IsTrue(prefetchDone.Wait(5000), "Prefetch request did not complete.");

                    var callList = calls.ToList();
                    Assert.IsFalse(callList.Contains(cachedPath), "Already-cached item should not be prefetched.");
                    Assert.Less(callList.IndexOf("visible.png"), callList.IndexOf("prefetch-uncached.png"),
                        "Visible request must execute before prefetch item.");
                }
            }
            finally
            {
                AsyncImageLoader.NotifyScrollVelocity(0);
                AsyncImageLoader.ClearPrefetchQueue();
                AsyncImageLoader.ImageResolver = originalResolver;
            }
        }

        [Test]
        public void DecodeThroughputBenchmark_60RealisticCovers_Test()
        {
            const int count = 60;
            var jpegBytes = CreateEncodedImageBytes(600, 900, ImageFormat.Jpeg);
            var props = new BitmapLoadProperties(197, 0);

            using (var temp = TempDirectory.Create())
            {
                var paths = new string[count];
                for (int i = 0; i < count; i++)
                {
                    var path = Path.Combine(temp.TempPath, $"cover_{i:D3}.jpg");
                    File.WriteAllBytes(path, jpegBytes);
                    paths[i] = path;
                }

                // Warm up WIC / JIT once before measuring batch
                var warmup = BitmapExtensions.BitmapFromFile(paths[0], props);
                Assert.IsNotNull(warmup);

                var sw = Stopwatch.StartNew();
                for (int i = 0; i < count; i++)
                {
                    var bmp = BitmapExtensions.BitmapFromFile(paths[i], props);
                    Assert.IsNotNull(bmp);
                    Assert.AreEqual(197, bmp.PixelWidth);
                }
                sw.Stop();

                double msPerImage = sw.Elapsed.TotalMilliseconds / count;
                TestContext.Progress.WriteLine($"Decoded {count} 600x900 JPEGs @197px in {sw.Elapsed.TotalMilliseconds:F1} ms ({msPerImage:F2} ms/image)");
                Assert.Less(sw.Elapsed.TotalSeconds, 10.0, "Batch decode throughput regressed unexpectedly.");
            }
        }

        private sealed class FakeResourceProvider : IResourceProvider
        {
            private readonly Dictionary<string, object> resources = new Dictionary<string, object>();

            public void SetResource(string key, object value) => resources[key] = value;

            public object GetResource(string key) => resources.TryGetValue(key, out var value) ? value : null;

            public string GetString(string key) => key;
        }

        [Test]
        public void MemoryCache_ItemRemoved_And_ImageSourceManager_EvictionCleanup_Test()
        {
            // 1. Verify MemoryCache.ItemRemoved fires on eviction, TryRemove, and Clear.
            var removedEvents = new List<string>();
            var localCache = new MemoryCache(300);
            localCache.ItemRemoved += id => removedEvents.Add(id);

            Assert.IsTrue(localCache.TryAdd("k1", new object(), 100));
            Assert.IsTrue(localCache.TryAdd("k2", new object(), 100));
            Assert.IsTrue(localCache.TryAdd("k3", new object(), 100));
            Assert.IsTrue(localCache.TryAdd("k4", new object(), 100)); // exceeds 300, evicts down to <= 255
            Assert.IsTrue(removedEvents.Contains("k1"), "Expected oldest item k1 to emit ItemRemoved on eviction.");

            Assert.IsTrue(localCache.TryRemove("k4", out _));
            Assert.IsTrue(removedEvents.Contains("k4"));

            localCache.Clear();
            Assert.AreEqual(0, localCache.CurrentSize);
            Assert.IsTrue(removedEvents.Contains("k2") && removedEvents.Contains("k3"));

            // 2. Verify ImageSourceManager cleans up cacheKeysBySource & sourceByCacheKey on eviction and isolates resource keys.
            var originalCache = ImageSourceManager.Cache;
            try
            {
                var dummy = CreateDummyBitmapSource(100, 100);
                long itemSize = dummy.GetSizeInMemory();
                Assert.Greater(itemSize, 0);

                // Limit allows 2 items of size itemSize, evicts on the 3rd.
                ImageSourceManager.Cache = new MemoryCache(itemSize * 2 + 10);

                using (var temp = TempDirectory.Create())
                {
                    var paths = new string[3];
                    for (int i = 0; i < 3; i++)
                    {
                        paths[i] = Path.Combine(temp.TempPath, $"evict_{i}.png");
                        File.WriteAllBytes(paths[i], CreateEncodedImageBytes(100, 100, ImageFormat.Png));
                    }

                    Assert.IsNotNull(ImageSourceManager.GetImage(paths[0], true));
                    Assert.IsNotNull(ImageSourceManager.GetImage(paths[1], true));
                    Assert.IsTrue(ImageSourceManager.IsSourceTracked(paths[0]));
                    Assert.IsTrue(ImageSourceManager.IsSourceTracked(paths[1]));
                    Assert.AreEqual(2, ImageSourceManager.TrackedSourceCount);
                    Assert.AreEqual(2, ImageSourceManager.TrackedCacheKeyCount);

                    // Adding 3rd item crosses limit and evicts paths[0].
                    Assert.IsNotNull(ImageSourceManager.GetImage(paths[2], true));

                    Assert.IsFalse(ImageSourceManager.TryGetCachedImage(paths[0], null, out _), "Oldest item should be evicted.");
                    Assert.IsFalse(ImageSourceManager.IsSourceTracked(paths[0]), "Evicted source must be removed from cacheKeysBySource.");
                    Assert.IsTrue(ImageSourceManager.IsSourceTracked(paths[2]));
                    Assert.AreEqual(ImageSourceManager.TrackedSourceCount, ImageSourceManager.TrackedCacheKeyCount);
                    Assert.Less(ImageSourceManager.TrackedSourceCount, 3);

                    // Verify resource keys do not collide with file/db keys of the same string.
                    ImageSourceManager.Cache = new MemoryCache(itemSize * 10);
                    var collisionName = "SharedKeyName";
                    var collisionFile = Path.Combine(temp.TempPath, collisionName);
                    File.WriteAllBytes(collisionFile, CreateEncodedImageBytes(100, 100, ImageFormat.Png));

                    var fakeProvider = new FakeResourceProvider();
                    var resourceBmp = CreateDummyBitmapSource(32, 32);
                    fakeProvider.SetResource(collisionFile, resourceBmp);
                    ResourceProvider.SetGlobalProvider(fakeProvider);
                    try
                    {
                        var loadedFile = ImageSourceManager.GetImage(collisionFile, true);
                        var loadedRes = ImageSourceManager.GetResourceImage(collisionFile, true);
                        Assert.IsNotNull(loadedFile);
                        Assert.IsNotNull(loadedRes);
                        Assert.AreNotSame(loadedFile, loadedRes);
                        Assert.IsTrue(ImageSourceManager.IsSourceTracked(collisionFile));
                        Assert.IsTrue(ImageSourceManager.IsSourceTracked("__res__\0" + collisionFile));
                        Assert.AreEqual(2, ImageSourceManager.TrackedSourceCount);
                        Assert.AreEqual(2, ImageSourceManager.TrackedCacheKeyCount);
                    }
                    finally
                    {
                        ResourceProvider.SetGlobalProvider(TestResourceProvider.Instance);
                    }

                    ImageSourceManager.Cache.Clear();
                    Assert.AreEqual(0, ImageSourceManager.TrackedSourceCount);
                    Assert.AreEqual(0, ImageSourceManager.TrackedCacheKeyCount);
                }
            }
            finally
            {
                ImageSourceManager.Cache = originalCache;
                ImageSourceManager.Cache.Clear();
            }
        }

        [Test]
        public void AsyncImageLoader_ShutdownDispatcher_CleansUpActiveRequests_Test()
        {
            var originalResolver = AsyncImageLoader.ImageResolver;
            Dispatcher deadDispatcher = null;
            var created = new ManualResetEventSlim(false);
            var shutdownCompleted = new ManualResetEventSlim(false);

            var uiThread = new Thread(() =>
            {
                deadDispatcher = Dispatcher.CurrentDispatcher;
                deadDispatcher.ShutdownFinished += (s, e) => shutdownCompleted.Set();
                created.Set();
                Dispatcher.Run();
            });
            uiThread.SetApartmentState(ApartmentState.STA);
            uiThread.IsBackground = true;
            uiThread.Start();

            try
            {
                Assert.IsTrue(created.Wait(5000), "Dispatcher thread did not start.");
                deadDispatcher.InvokeShutdown();
                Assert.IsTrue(shutdownCompleted.Wait(5000), "Dispatcher did not shut down.");
                Assert.IsTrue(uiThread.Join(5000), "Dispatcher thread did not exit.");
                Assert.IsTrue(deadDispatcher.HasShutdownFinished);

                var dummy = CreateDummyBitmapSource();
                var resolved = new ManualResetEventSlim(false);
                AsyncImageLoader.ImageResolver = (source, cached, props) =>
                {
                    resolved.Set();
                    return dummy;
                };

                var requestId = AsyncImageLoader.RequestImage(
                    "shutdown-dispatcher-image.png",
                    null,
                    false,
                    _ => Assert.Fail("Callback must not run on a shut-down Dispatcher."),
                    deadDispatcher);

                Assert.IsTrue(resolved.Wait(5000), "Worker did not process request.");
                Assert.IsTrue(
                    SpinWait.SpinUntil(() => !AsyncImageLoader.IsRequestActive(requestId), 5000),
                    "activeRequests still retained request targeting a shut-down Dispatcher.");
            }
            finally
            {
                AsyncImageLoader.ImageResolver = originalResolver;
            }
        }
    }
}
