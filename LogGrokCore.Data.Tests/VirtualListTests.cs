using System;
using System.Collections.Generic;
using LogGrokCore.Data.Virtualization;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Data.Tests
{
    [TestClass]
    public class VirtualListTests
    {
        private const int PageSize = 128;
        private const int MaxCacheSize = 32;

        [TestMethod]
        public void CacheHitBumpsGenerationAndEvictsOldestTouchedPage()
        {
            var provider = new RecordingItemProvider((MaxCacheSize + 2) * PageSize);
            var list = new VirtualList<int, string>(provider, i => i.ToString());

            // Fill cache with pages 0..31
            for (var page = 0; page < MaxCacheSize; page++)
            {
                Assert.AreEqual((page * PageSize).ToString(), list[page * PageSize]);
            }

            Assert.AreEqual(1, provider.GetFetchCount(0));
            Assert.AreEqual(1, provider.GetFetchCount(1));

            // Touch page 0 so page 1 becomes the least recently used page
            Assert.AreEqual("0", list[0]);
            Assert.AreEqual(1, provider.GetFetchCount(0));

            // Load page 32, triggering eviction of page 1
            Assert.AreEqual((MaxCacheSize * PageSize).ToString(), list[MaxCacheSize * PageSize]);

            // Page 0 must still be cached (no additional fetch)
            Assert.AreEqual("0", list[0]);
            Assert.AreEqual(1, provider.GetFetchCount(0));

            // Page 1 must have been evicted (requires a second fetch)
            Assert.AreEqual(PageSize.ToString(), list[PageSize]);
            Assert.AreEqual(2, provider.GetFetchCount(1));
        }

        [TestMethod]
        public void CacheHoldsUpToMaxCacheSizePagesWithoutEviction()
        {
            var provider = new RecordingItemProvider(MaxCacheSize * PageSize);
            var list = new VirtualList<int, string>(provider, i => i.ToString());

            for (var page = 0; page < MaxCacheSize; page++)
            {
                _ = list[page * PageSize];
            }

            var fetchesAfterFill = provider.TotalFetches;
            Assert.AreEqual(MaxCacheSize, fetchesAfterFill);

            // Re-access all 32 pages in reverse order: all must hit cache
            for (var page = MaxCacheSize - 1; page >= 0; page--)
            {
                Assert.AreEqual((page * PageSize).ToString(), list[page * PageSize]);
            }

            Assert.AreEqual(fetchesAfterFill, provider.TotalFetches);
        }

        [TestMethod]
        public void CacheStaysBoundedAtMaxCacheSize()
        {
            const int extraPages = 10;
            const int totalPages = MaxCacheSize + extraPages;
            var provider = new RecordingItemProvider(totalPages * PageSize);
            var list = new VirtualList<int, string>(provider, i => i.ToString());

            // Sequentially access 42 pages; pages 0..9 should be evicted, 10..41 cached
            for (var page = 0; page < totalPages; page++)
            {
                _ = list[page * PageSize];
            }

            var fetchesBeforeCheck = provider.TotalFetches;
            Assert.AreEqual(totalPages, fetchesBeforeCheck);

            // Pages 10..41 must still be in cache
            for (var page = extraPages; page < totalPages; page++)
            {
                _ = list[page * PageSize];
            }

            Assert.AreEqual(fetchesBeforeCheck, provider.TotalFetches);

            // Page 9 must have been evicted
            _ = list[(extraPages - 1) * PageSize];
            Assert.AreEqual(2, provider.GetFetchCount(extraPages - 1));
        }

        private sealed class RecordingItemProvider : IItemProvider<int>
        {
            private readonly Dictionary<int, int> _fetchesByPage = new();

            public RecordingItemProvider(int count)
            {
                Count = count;
            }

            public int Count { get; }

            public int TotalFetches { get; private set; }

            public int GetFetchCount(int pageIndex) =>
                _fetchesByPage.TryGetValue(pageIndex, out var count) ? count : 0;

            public void Fetch(int start, Span<int> values)
            {
                var pageIndex = start / PageSize;
                _fetchesByPage[pageIndex] = GetFetchCount(pageIndex) + 1;
                TotalFetches++;

                for (var i = 0; i < values.Length; i++)
                {
                    values[i] = start + i;
                }
            }
        }
    }
}
