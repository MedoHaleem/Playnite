using Playnite.Common;
using Playnite.Database;
using Playnite.SDK;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Playnite
{
    public class ImageSourceManager
    {
        private static ILogger logger = LogManager.GetLogger();
        private static GameDatabase database;
        public static MemoryCache Cache = new MemoryCache(Units.MegaBytesToBytes(Environment.Is64BitOperatingSystem ? 384 : 128));
        private const string btmpPropsFld = "bitmappros";
        private const string ResourceKeyPrefix = "__res__\0";
        private static readonly object cacheSubscriptionLock = new object();
        private static readonly object cacheTrackingLock = new object();
        private static MemoryCache subscribedCache;
        private static readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> cacheKeysBySource =
            new ConcurrentDictionary<string, ConcurrentDictionary<string, byte>>();
        private static readonly ConcurrentDictionary<string, string> sourceByCacheKey =
            new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
        private static readonly ConcurrentDictionary<string, Lazy<BitmapSource>> inFlightDecodes =
            new ConcurrentDictionary<string, Lazy<BitmapSource>>();
        private const int MaxMissingImages = 2000;
        private static readonly ConcurrentDictionary<string, byte> missingImages =
            new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);

        static ImageSourceManager()
        {
            EnsureCacheSubscription();
        }

        internal static int TrackedSourceCount => cacheKeysBySource.Count;
        internal static int TrackedCacheKeyCount => sourceByCacheKey.Count;
        internal static bool IsSourceTracked(string source) => cacheKeysBySource.ContainsKey(source);

        private static MemoryCache EnsureCacheSubscription()
        {
            var current = Cache;
            if (ReferenceEquals(subscribedCache, current))
            {
                return current;
            }

            lock (cacheSubscriptionLock)
            {
                current = Cache;
                if (!ReferenceEquals(subscribedCache, current))
                {
                    if (subscribedCache != null)
                    {
                        subscribedCache.ItemRemoved -= Cache_ItemRemoved;
                    }

                    lock (cacheTrackingLock)
                    {
                        cacheKeysBySource.Clear();
                        sourceByCacheKey.Clear();
                    }

                    subscribedCache = current;
                    if (current != null)
                    {
                        current.ItemRemoved += Cache_ItemRemoved;
                    }
                }
            }

            return current;
        }

        private static void Cache_ItemRemoved(string cacheKey)
        {
            if (cacheKey == null)
            {
                return;
            }

            lock (cacheTrackingLock)
            {
                if (sourceByCacheKey.TryRemove(cacheKey, out var source) &&
                    cacheKeysBySource.TryGetValue(source, out var keys))
                {
                    keys.TryRemove(cacheKey, out _);
                    if (keys.IsEmpty)
                    {
                        cacheKeysBySource.TryRemove(source, out _);
                    }
                }
            }
        }

        internal static string BuildCacheKey(string key, BitmapLoadProperties loadProperties)
        {
            if (loadProperties == null)
            {
                return key;
            }

            return $"{key}\0{loadProperties.MaxDecodePixelWidth}x{loadProperties.MaxDecodePixelHeight};{loadProperties.DpiScale?.DpiScaleX}x{loadProperties.DpiScale?.DpiScaleY};{loadProperties.Source};{loadProperties.Scaling}";
        }

        private static string BuildResourceCacheKey(string resourceKey, BitmapLoadProperties loadProperties)
        {
            return BuildCacheKey(ResourceKeyPrefix + resourceKey, loadProperties);
        }

        public static void SetDatabase(GameDatabase db)
        {
            if (database != null)
            {
                database.DatabaseFileChanged -= Database_DatabaseFileChanged;
            }

            database = db;
            database.DatabaseFileChanged += Database_DatabaseFileChanged;
        }

        private static void Database_DatabaseFileChanged(object sender, DatabaseFileEventArgs args)
        {
            if (args.EventType == FileEvent.Removed)
            {
                var cache = EnsureCacheSubscription();
                if (cache == null)
                {
                    return;
                }

                List<string> keysToRemove = null;
                lock (cacheTrackingLock)
                {
                    if (cache.CurrentSize == 0 && (!cacheKeysBySource.IsEmpty || !sourceByCacheKey.IsEmpty))
                    {
                        cacheKeysBySource.Clear();
                        sourceByCacheKey.Clear();
                        return;
                    }

                    if (cacheKeysBySource.TryRemove(args.FileId, out var keys))
                    {
                        keysToRemove = new List<string>(keys.Keys);
                        foreach (var cacheKey in keysToRemove)
                        {
                            sourceByCacheKey.TryRemove(cacheKey, out _);
                        }
                    }
                }

                if (keysToRemove != null)
                {
                    foreach (var cacheKey in keysToRemove)
                    {
                        cache.TryRemove(cacheKey, out _);
                    }
                }

                cache.TryRemove(args.FileId, out _);
            }
        }

        public static bool TryGetCachedImage(string source, BitmapLoadProperties loadProperties, out BitmapSource image)
        {
            if (DesignerTools.IsInDesignMode || source.IsNullOrEmpty())
            {
                image = null;
                return false;
            }

            var cache = EnsureCacheSubscription();
            var cacheKey = BuildCacheKey(source, loadProperties);
            if (cache != null && cache.TryGet(cacheKey, out var item) && item?.CacheObject is BitmapSource bitmap)
            {
                image = bitmap;
                return true;
            }

            image = null;
            return false;
        }

        public static bool TryGetCachedResourceImage(string resourceKey, BitmapLoadProperties loadProperties, out BitmapSource image)
        {
            if (DesignerTools.IsInDesignMode || resourceKey.IsNullOrEmpty())
            {
                image = null;
                return false;
            }

            var cache = EnsureCacheSubscription();
            var cacheKey = BuildResourceCacheKey(resourceKey, loadProperties);
            if (cache != null && cache.TryGet(cacheKey, out var item) && item?.CacheObject is BitmapSource bitmap)
            {
                image = bitmap;
                return true;
            }

            image = null;
            return false;
        }

        private static void AddToCache(string source, string cacheKey, BitmapSource imageData, BitmapLoadProperties loadProperties)
        {
            if (imageData == null)
            {
                return;
            }

            var cache = EnsureCacheSubscription();
            if (cache == null)
            {
                return;
            }

            long imageSize = 0;
            try
            {
                imageSize = imageData.GetSizeInMemory();
            }
            catch (Exception e)
            {
                logger.Error(e, $"Failed to get image memory size: {source}");
            }

            if (imageSize <= 0)
            {
                return;
            }

            if (cache.CurrentSize == 0 && (!cacheKeysBySource.IsEmpty || !sourceByCacheKey.IsEmpty))
            {
                lock (cacheTrackingLock)
                {
                    if (cache.CurrentSize == 0)
                    {
                        cacheKeysBySource.Clear();
                        sourceByCacheKey.Clear();
                    }
                }
            }

            if (cache.TryAdd(cacheKey, imageData, imageSize, new Dictionary<string, object>
            {
                { btmpPropsFld, loadProperties }
            }))
            {
                lock (cacheTrackingLock)
                {
                    if (cache.Contains(cacheKey))
                    {
                        sourceByCacheKey[cacheKey] = source;
                        var keys = cacheKeysBySource.GetOrAdd(source, _ => new ConcurrentDictionary<string, byte>());
                        keys.TryAdd(cacheKey, 0);
                    }
                }
            }
        }

        public static string GetImagePath(string source)
        {
            if (source.IsNullOrEmpty())
            {
                return null;
            }

            if (source.StartsWith("resources:") || source.StartsWith("pack://"))
            {
                try
                {
                    var imagePath = source;
                    if (source.StartsWith("resources:"))
                    {
                        imagePath = source.Replace("resources:", "pack://application:,,,");
                    }

                    return imagePath;
                }
                catch (Exception e) when (!PlayniteEnvironment.ThrowAllErrors)
                {
                    logger.Error(e, "Failed to create bitmap from resources " + source);
                    return null;
                }
            }

            if (StringExtensions.IsHttpUrl(source))
            {
                try
                {
                    var cachedFile = HttpFileCache.GetWebFile(source);
                    if (string.IsNullOrEmpty(cachedFile))
                    {
                        logger.Warn("Web file not found: " + source);
                        return null;
                    }

                    return cachedFile;
                }
                catch (Exception exc) when (!PlayniteEnvironment.ThrowAllErrors)
                {
                    logger.Error(exc, $"Failed to create bitmap from {source} file.");
                    return null;
                }
            }

            if (File.Exists(source))
            {
                return source;
            }

            if (database == null)
            {
                logger.Error("Cannot load database image, database not found.");
                return null;
            }

            try
            {
                return database.GetFullFilePath(source);
            }
            catch (Exception exc) when (!PlayniteEnvironment.ThrowAllErrors)
            {
                logger.Error(exc, $"Failed to get bitmap from {source} database file.");
                return null;
            }
        }

        public static BitmapSource GetResourceImage(string resourceKey, bool cached, BitmapLoadProperties loadProperties = null)
        {
            if (resourceKey.IsNullOrEmpty())
            {
                return null;
            }

            var cache = EnsureCacheSubscription();
            var cacheKey = BuildResourceCacheKey(resourceKey, loadProperties);
            if (cached && cache != null && cache.TryGet(cacheKey, out var image) && image?.CacheObject is BitmapSource cachedBitmap)
            {
                return cachedBitmap;
            }

            var resource = ResourceProvider.GetResource(resourceKey) as BitmapSource;
            if (loadProperties?.MaxDecodePixelWidth > 0 && resource?.PixelWidth > loadProperties?.MaxDecodePixelWidth)
            {
                resource = resource.GetClone(loadProperties);
            }

            if (cached && resource != null)
            {
                AddToCache(ResourceKeyPrefix + resourceKey, cacheKey, resource, loadProperties);
            }

            return resource;
        }

        public static BitmapSource GetImage(string source, bool cached, BitmapLoadProperties loadProperties = null)
        {
            if (DesignerTools.IsInDesignMode)
            {
                cached = false;
            }

            if (source.IsNullOrEmpty())
            {
                return null;
            }

            var cache = EnsureCacheSubscription();
            var cacheKey = BuildCacheKey(source, loadProperties);
            if (cached && cache != null && cache.TryGet(cacheKey, out var image) && image?.CacheObject is BitmapSource cachedBitmap)
            {
                return cachedBitmap;
            }

            if (DesignerTools.IsInDesignMode)
            {
                return LoadImageUncached(source, false, cacheKey, loadProperties);
            }

            var lazyDecode = new Lazy<BitmapSource>(
                () => LoadImageUncached(source, cached, cacheKey, loadProperties),
                LazyThreadSafetyMode.ExecutionAndPublication);
            var active = inFlightDecodes.GetOrAdd(cacheKey, lazyDecode);
            if (ReferenceEquals(active, lazyDecode))
            {
                try
                {
                    return active.Value;
                }
                finally
                {
                    inFlightDecodes.TryRemove(cacheKey, out _);
                }
            }
            else
            {
                var result = active.Value;
                if (cached && result != null)
                {
                    AddToCache(source, cacheKey, result, loadProperties);
                }

                return result;
            }
        }

        private static BitmapSource LoadImageUncached(string source, bool cached, string cacheKey, BitmapLoadProperties loadProperties)
        {
            if (source.StartsWith("resources:") || source.StartsWith("pack://"))
            {
                try
                {
                    var imagePath = source;
                    if (source.StartsWith("resources:"))
                    {
                        imagePath = source.Replace("resources:", "pack://application:,,,");
                    }

                    var streamInfo = Application.GetResourceStream(new Uri(imagePath));
                    using (var stream = streamInfo.Stream)
                    {
                        var imageData = BitmapExtensions.BitmapFromStream(stream, loadProperties);
                        if (imageData != null)
                        {
                            if (cached)
                            {
                                AddToCache(source, cacheKey, imageData, loadProperties);
                            }

                            return imageData;
                        }
                    }
                }
                catch (Exception e) when (!PlayniteEnvironment.ThrowAllErrors)
                {
                    logger.Error(e, "Failed to create bitmap from resources " + source);
                    return null;
                }
            }

            if (StringExtensions.IsHttpUrl(source))
            {
                try
                {
                    var cachedFile = HttpFileCache.GetWebFile(source);
                    if (string.IsNullOrEmpty(cachedFile))
                    {
                        logger.Warn("Web file not found: " + source);
                        return null;
                    }

                    return BitmapExtensions.BitmapFromFile(cachedFile, loadProperties);
                }
                catch (Exception exc) when (!PlayniteEnvironment.ThrowAllErrors)
                {
                    logger.Error(exc, $"Failed to create bitmap from {source} file.");
                    return null;
                }
            }

            bool isRooted = false;
            try
            {
                isRooted = Path.IsPathRooted(source);
            }
            catch (ArgumentException)
            {
            }

            if (isRooted)
            {
                if (FileSystem.FileExists(source))
                {
                    return LoadFromFile(source, cached, cacheKey, loadProperties);
                }

                if (database == null)
                {
                    logger.Error("Cannot load database image, database not found.");
                    return null;
                }

                LogMissingImage(source);
                return null;
            }
            else
            {
                if (database != null)
                {
                    try
                    {
                        var imageData = database.GetFileAsImage(source, loadProperties);
                        if (imageData != null)
                        {
                            if (cached)
                            {
                                AddToCache(source, cacheKey, imageData, loadProperties);
                            }

                            return imageData;
                        }
                    }
                    catch (Exception exc) when (!PlayniteEnvironment.ThrowAllErrors)
                    {
                        logger.Error(exc, $"Failed to get bitmap from {source} database file.");
                        return null;
                    }
                }

                if (File.Exists(source))
                {
                    return LoadFromFile(source, cached, cacheKey, loadProperties);
                }

                if (database == null)
                {
                    logger.Error("Cannot load database image, database not found.");
                    return null;
                }

                LogMissingImage(source);
                return null;
            }
        }

        // Themes are looking for optional files, which don't have to exist, every time some game is selected.
        private static void LogMissingImage(string source)
        {
            if (missingImages.Count >= MaxMissingImages)
            {
                missingImages.Clear();
            }

            if (missingImages.TryAdd(source, 0))
            {
                logger.Warn("Image not found in database: " + source);
            }
        }

        private static BitmapSource LoadFromFile(string source, bool cached, string cacheKey, BitmapLoadProperties loadProperties)
        {
            try
            {
                var imageData = BitmapExtensions.BitmapFromFile(source, loadProperties);
                if (imageData != null && cached)
                {
                    AddToCache(source, cacheKey, imageData, loadProperties);
                }

                return imageData;
            }
            catch (Exception e) when (!PlayniteEnvironment.ThrowAllErrors)
            {
                logger.Error(e, "Failed to create bitmap from " + source);
                return null;
            }
        }
    }
}
