using Playnite.SDK;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization.Formatters.Binary;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace Playnite.Common
{
    public class CacheItem
    {
        private static long accessCounter = 0;

        public object CacheObject
        {
            get;
        }

        public DateTime LastAccess
        {
            get; internal set;
        }

        public DateTime CachedTime
        {
            get;
        }

        public long Size
        {
            get;
        }

        public Dictionary<string, object> Metadata
        {
            get;
        } = new Dictionary<string, object>();

        // Monotonic access order, DateTime.Now resolution is too coarse to order accesses reliably.
        internal long AccessStamp
        {
            get; private set;
        }

        public CacheItem(object item, long size)
        {
            CacheObject = item;
            CachedTime = DateTime.Now;
            LastAccess = CachedTime;
            Size = size;
            AccessStamp = Interlocked.Increment(ref accessCounter);
        }

        public CacheItem(object item, long size, Dictionary<string, object> metadata) : this (item, size)
        {
            Metadata = metadata;
        }

        internal void Touch()
        {
            LastAccess = DateTime.Now;
            AccessStamp = Interlocked.Increment(ref accessCounter);
        }
    }

    public class MemoryCache
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private ConcurrentDictionary<string, CacheItem> cache = new ConcurrentDictionary<string, CacheItem>();
        private readonly object evictionLock = new object();
        private long memorySizeLimit = 0;
        private long lowWaterMark = 0;
        private long currentSize = 0;

        internal event Action<string> ItemRemoved;

        public long CurrentSize => Interlocked.Read(ref currentSize);

        public MemoryCache(long memoryLimit)
        {
            memorySizeLimit = memoryLimit;
            lowWaterMark = memoryLimit * 85 / 100;
        }

        public void Clear()
        {
            // Remove items one by one so size accounting stays exact even with concurrent inserts.
            foreach (var key in cache.Keys)
            {
                TryRemove(key);
            }
        }

        private readonly struct CacheEntryStamp
        {
            public readonly string Key;
            public readonly long Stamp;

            public CacheEntryStamp(string key, long stamp)
            {
                Key = key;
                Stamp = stamp;
            }
        }

        private sealed class CacheEntryStampComparer : IComparer<CacheEntryStamp>
        {
            public static readonly CacheEntryStampComparer Instance = new CacheEntryStampComparer();

            public int Compare(CacheEntryStamp x, CacheEntryStamp y)
            {
                return x.Stamp.CompareTo(y.Stamp);
            }
        }

        private void ReleaseOldestItems(string keepId)
        {
            lock (evictionLock)
            {
                if (CurrentSize <= memorySizeLimit)
                {
                    return;
                }

                var items = new CacheEntryStamp[Math.Max(cache.Count + 8, 16)];
                int count = 0;
                foreach (var kvp in cache)
                {
                    if (count == items.Length)
                    {
                        Array.Resize(ref items, items.Length * 2);
                    }

                    items[count++] = new CacheEntryStamp(kvp.Key, kvp.Value.AccessStamp);
                }

                Array.Sort(items, 0, count, CacheEntryStampComparer.Instance);
                for (int i = 0; i < count; i++)
                {
                    if (CurrentSize <= lowWaterMark)
                    {
                        break;
                    }

                    var key = items[i].Key;
                    if (key == keepId)
                    {
                        continue;
                    }

                    TryRemove(key);
                }
            }
        }

        public bool TryAdd(string id, object item, long size, Dictionary<string, object> metadata = null)
        {
            if (size >= memorySizeLimit)
            {
                logger.Warn($"Cannot add item to memory cache. Size: {size}, cache limit: {memorySizeLimit}");
                return false;
            }

            var cacheItem = metadata == null ? new CacheItem(item, size) : new CacheItem(item, size, metadata);
            if (!cache.TryAdd(id, cacheItem))
            {
                return false;
            }

            if (Interlocked.Add(ref currentSize, size) > memorySizeLimit)
            {
                ReleaseOldestItems(id);
            }

            return true;
        }

        internal bool Contains(string id)
        {
            return cache.ContainsKey(id);
        }

        public bool TryRemove(string id, out CacheItem item)
        {
            if (cache.TryRemove(id, out var cacheItem))
            {
                item = cacheItem;
                Interlocked.Add(ref currentSize, -cacheItem.Size);
                ItemRemoved?.Invoke(id);
                return true;
            }
            else
            {
                item = null;
                return false;
            }
        }

        public bool TryRemove(string id)
        {
            if (cache.TryRemove(id, out var cacheItem))
            {
                Interlocked.Add(ref currentSize, -cacheItem.Size);
                ItemRemoved?.Invoke(id);
                return true;
            }
            else
            {
                return false;
            }
        }

        public bool TryGet(string id, out CacheItem item)
        {
            if (cache.TryGetValue(id, out var cacheItem))
            {
                cacheItem.Touch();
                item = cacheItem;
                return true;
            }
            else
            {
                item = null;
                return false;
            }
        }
    }
}

