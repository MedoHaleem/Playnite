using NUnit.Framework;
using Playnite.Common;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Playnite.Tests
{
    [TestFixture]
    public class MemoryCacheTests
    {
        [Test]
        public void SizeTracksAddAndRemoveTest()
        {
            var cache = new MemoryCache(1000);
            Assert.AreEqual(0, cache.CurrentSize);

            Assert.IsTrue(cache.TryAdd("a", new object(), 100));
            Assert.IsTrue(cache.TryAdd("b", new object(), 50));
            Assert.AreEqual(150, cache.CurrentSize);

            Assert.IsTrue(cache.TryRemove("a"));
            Assert.AreEqual(50, cache.CurrentSize);

            Assert.IsTrue(cache.TryRemove("b", out var removed));
            Assert.AreEqual(50, removed.Size);
            Assert.AreEqual(0, cache.CurrentSize);

            Assert.IsFalse(cache.TryRemove("b"));
            Assert.AreEqual(0, cache.CurrentSize);
        }

        [Test]
        public void DuplicateTryAddLeavesSizeUnchangedTest()
        {
            var cache = new MemoryCache(1000);
            Assert.IsTrue(cache.TryAdd("a", new object(), 100));
            Assert.IsFalse(cache.TryAdd("a", new object(), 100));
            Assert.AreEqual(100, cache.CurrentSize);
        }

        [Test]
        public void CrossingLimitEvictsLeastRecentlyAccessedDownToLowWaterMarkTest()
        {
            var cache = new MemoryCache(1000);
            for (int i = 0; i < 10; i++)
            {
                Assert.IsTrue(cache.TryAdd(i.ToString(), new object(), 100));
            }

            // Exactly at the limit: nothing evicted yet.
            Assert.AreEqual(1000, cache.CurrentSize);
            Assert.IsTrue(cache.TryGet("0", out _));

            Assert.IsTrue(cache.TryAdd("10", new object(), 100));

            // 1100 crosses the limit, eviction goes down to <= 850 (85 %).
            Assert.AreEqual(800, cache.CurrentSize);
            Assert.IsTrue(cache.TryGet("0", out _), "recently accessed item was evicted");
            Assert.IsTrue(cache.TryGet("10", out _), "newly added item was evicted");
            Assert.IsFalse(cache.TryGet("1", out _));
            Assert.IsFalse(cache.TryGet("2", out _));
            Assert.IsFalse(cache.TryGet("3", out _));
            Assert.IsTrue(cache.TryGet("4", out _));

            // Below the limit again: further adds don't evict.
            Assert.IsTrue(cache.TryAdd("11", new object(), 100));
            Assert.IsTrue(cache.TryAdd("12", new object(), 100));
            Assert.AreEqual(1000, cache.CurrentSize);
            Assert.IsTrue(cache.TryGet("5", out _));
        }

        [Test]
        public void ClearEmptiesCacheAndZeroesSizeTest()
        {
            var cache = new MemoryCache(1000);
            cache.TryAdd("a", new object(), 100);
            cache.TryAdd("b", new object(), 200);

            cache.Clear();

            Assert.AreEqual(0, cache.CurrentSize);
            Assert.IsFalse(cache.TryGet("a", out _));
            Assert.IsFalse(cache.TryGet("b", out _));
            Assert.IsTrue(cache.TryAdd("a", new object(), 100));
            Assert.AreEqual(100, cache.CurrentSize);
        }

        [Test]
        public void ItemLargerThanLimitIsRejectedTest()
        {
            var cache = new MemoryCache(1000);
            cache.TryAdd("a", new object(), 100);

            Assert.IsFalse(cache.TryAdd("big", new object(), 1001));
            Assert.IsFalse(cache.TryGet("big", out _));
            Assert.IsTrue(cache.TryGet("a", out _));
            Assert.AreEqual(100, cache.CurrentSize);
        }
    }
}
