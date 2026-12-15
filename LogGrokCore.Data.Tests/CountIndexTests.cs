using System.Collections.Generic;
using System.Linq;
using LogGrokCore.Data.Index;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Data.Tests
{
    [TestClass]
    public class CountIndexTests
    {
        private sealed class CountingIndex : IIndex<int>
        {
            private int _count;

            public int CountReads { get; private set; }

            public int Count
            {
                get
                {
                    CountReads++;
                    return _count;
                }
            }

            public void Add(int value)
            {
                _count++;
            }

            public IEnumerable<int> GetEnumerableFromValue(int value)
            {
                return Enumerable.Empty<int>();
            }

            public void ResetReadCounter()
            {
                CountReads = 0;
            }
        }

        [TestMethod]
        public void CountsIsEmptyBeforeFirstGranuleBoundary()
        {
            var key = new IndexKeyNum { KeyNum = 1 };
            var index = new CountingIndex();
            var indices = new Dictionary<IndexKeyNum, CountingIndex> { [key] = index };
            var countIndex = new CountIndex<CountingIndex>(indices);

            for (var lineNumber = 0; lineNumber < CountIndex<CountingIndex>.Granularity; lineNumber++)
            {
                index.Add(lineNumber);
                countIndex.Add(lineNumber, indices);
            }

            var counts = countIndex.Counts;

            Assert.AreEqual(0, counts.Count);
            Assert.AreEqual(0, index.CountReads);
        }

        [TestMethod]
        public void AddCreatesSnapshotOnlyAtGranuleBoundaries()
        {
            var keyA = new IndexKeyNum { KeyNum = 1 };
            var keyB = new IndexKeyNum { KeyNum = 2 };
            var indexA = new CountingIndex();
            var indexB = new CountingIndex();
            var indices = new Dictionary<IndexKeyNum, CountingIndex>
            {
                [keyA] = indexA,
                [keyB] = indexB
            };
            var countIndex = new CountIndex<CountingIndex>(indices);
            const int granularity = CountIndex<CountingIndex>.Granularity;

            for (var lineNumber = 0; lineNumber <= granularity * 2 + 5; lineNumber++)
            {
                if (lineNumber % 2 == 0)
                    indexA.Add(lineNumber);
                else
                    indexB.Add(lineNumber);

                countIndex.Add(lineNumber, indices);

                if (lineNumber == 0 || lineNumber == granularity - 1)
                {
                    Assert.AreEqual(0, countIndex.Counts.Count, $"Unexpected snapshot at line {lineNumber}.");
                }
                else if (lineNumber == granularity || lineNumber == granularity + 1 || lineNumber == granularity * 2 - 1)
                {
                    Assert.AreEqual(1, countIndex.Counts.Count, $"Expected 1 snapshot at line {lineNumber}.");
                }
                else if (lineNumber == granularity * 2 || lineNumber == granularity * 2 + 5)
                {
                    Assert.AreEqual(2, countIndex.Counts.Count, $"Expected 2 snapshots at line {lineNumber}.");
                }
            }

            var snapshots = countIndex.Counts;
            var firstSnapshot = snapshots[0].ToDictionary(item => item.Item1, item => item.Item2);
            var secondSnapshot = snapshots[1].ToDictionary(item => item.Item1, item => item.Item2);

            Assert.AreEqual(granularity / 2 + 1, firstSnapshot[keyA]);
            Assert.AreEqual(granularity / 2, firstSnapshot[keyB]);
            Assert.AreEqual(granularity + 1, secondSnapshot[keyA]);
            Assert.AreEqual(granularity, secondSnapshot[keyB]);
        }

        [TestMethod]
        public void CountsReturnsSameInstanceAndDoesNotRescanBetweenGranuleBoundaries()
        {
            const int keyCount = 64;
            var indices = new Dictionary<IndexKeyNum, CountingIndex>(keyCount);
            for (var i = 0; i < keyCount; i++)
            {
                indices[new IndexKeyNum { KeyNum = i + 1 }] = new CountingIndex();
            }

            var countIndex = new CountIndex<CountingIndex>(indices);
            const int granularity = CountIndex<CountingIndex>.Granularity;

            for (var lineNumber = 0; lineNumber <= granularity; lineNumber++)
            {
                var key = new IndexKeyNum { KeyNum = (lineNumber % keyCount) + 1 };
                indices[key].Add(lineNumber);
                countIndex.Add(lineNumber, indices);
            }

            foreach (var index in indices.Values)
            {
                index.ResetReadCounter();
            }

            var initialCounts = countIndex.Counts;

            for (var lineNumber = granularity + 1; lineNumber <= granularity + 100; lineNumber++)
            {
                var key = new IndexKeyNum { KeyNum = (lineNumber % keyCount) + 1 };
                indices[key].Add(lineNumber);
                countIndex.Add(lineNumber, indices);

                var currentCounts = countIndex.Counts;
                Assert.AreSame(initialCounts, currentCounts);
            }

            Assert.AreEqual(1, initialCounts.Count);
            Assert.AreEqual(0, indices.Values.Sum(index => index.CountReads));
        }

        [TestMethod]
        public void FinishCapturesRemainingItemsAfterLastGranuleBoundary()
        {
            var key = new IndexKeyNum { KeyNum = 1 };
            var index = new CountingIndex();
            var indices = new Dictionary<IndexKeyNum, CountingIndex> { [key] = index };
            var countIndex = new CountIndex<CountingIndex>(indices);
            const int granularity = CountIndex<CountingIndex>.Granularity;
            const int totalLines = granularity + 51;

            for (var lineNumber = 0; lineNumber < totalLines; lineNumber++)
            {
                index.Add(lineNumber);
                countIndex.Add(lineNumber, indices);
            }

            Assert.AreEqual(1, countIndex.Counts.Count);

            countIndex.Finish(indices);
            index.ResetReadCounter();

            var countsAfterFinish = countIndex.Counts;
            var repeatedCounts = countIndex.Counts;

            Assert.AreSame(countsAfterFinish, repeatedCounts);
            Assert.AreEqual(0, index.CountReads);
            Assert.AreEqual(2, countsAfterFinish.Count);
            Assert.AreEqual(granularity + 1, countsAfterFinish[0].Single().Item2);
            Assert.AreEqual(totalLines, countsAfterFinish[1].Single().Item2);
        }

        [TestMethod]
        public void FinishCapturesAllItemsWhenTotalBelowGranularity()
        {
            var keyA = new IndexKeyNum { KeyNum = 1 };
            var keyB = new IndexKeyNum { KeyNum = 2 };
            var indexA = new CountingIndex();
            var indexB = new CountingIndex();
            var indices = new Dictionary<IndexKeyNum, CountingIndex>
            {
                [keyA] = indexA,
                [keyB] = indexB
            };
            var countIndex = new CountIndex<CountingIndex>(indices);

            for (var lineNumber = 0; lineNumber < 10; lineNumber++)
            {
                if (lineNumber < 7)
                    indexA.Add(lineNumber);
                else
                    indexB.Add(lineNumber);

                countIndex.Add(lineNumber, indices);
            }

            Assert.AreEqual(0, countIndex.Counts.Count);

            countIndex.Finish(indices);

            var snapshots = countIndex.Counts;
            Assert.AreEqual(1, snapshots.Count);
            var countsByKey = snapshots[0].ToDictionary(item => item.Item1, item => item.Item2);
            Assert.AreEqual(7, countsByKey[keyA]);
            Assert.AreEqual(3, countsByKey[keyB]);
        }

        [TestMethod]
        public void FinishOnEmptyIndicesCreatesSingleEmptySnapshot()
        {
            var indices = new Dictionary<IndexKeyNum, CountingIndex>();
            var countIndex = new CountIndex<CountingIndex>(indices);

            Assert.AreEqual(0, countIndex.Counts.Count);

            countIndex.Finish(indices);

            Assert.AreEqual(1, countIndex.Counts.Count);
            Assert.AreEqual(0, countIndex.Counts[0].Count);
        }

        [TestMethod]
        public void IndexedLinesProviderHandlesEmptyGranuleAndFinishedStates()
        {
            using var indexer = new Indexer();
            using var subIndexer = indexer.CreateSubIndexer();
            var provider = subIndexer.GetIndexedLinesProvider(new Dictionary<int, IEnumerable<string>>());
            var key = new IndexKeyNum { KeyNum = 1 };
            const int granularity = CountIndex<CountingIndex>.Granularity;

            for (var lineNumber = 0; lineNumber < 100; lineNumber++)
            {
                subIndexer.Add(key, lineNumber);
            }

            Assert.AreEqual(0, provider.Count);
            var emptyFetchBuffer = new int[4];
            provider.Fetch(0, emptyFetchBuffer);

            for (var lineNumber = 100; lineNumber <= granularity; lineNumber++)
            {
                subIndexer.Add(key, lineNumber);
            }

            Assert.AreEqual(granularity + 1, provider.Count);
            var boundaryBuffer = new int[3];
            provider.Fetch(granularity - 2, boundaryBuffer);
            CollectionAssert.AreEqual(new[] { granularity - 2, granularity - 1, granularity }, boundaryBuffer);

            for (var lineNumber = granularity + 1; lineNumber < granularity + 501; lineNumber++)
            {
                subIndexer.Add(key, lineNumber);
            }

            Assert.AreEqual(granularity + 1, provider.Count);

            subIndexer.Finish();

            Assert.AreEqual(granularity + 501, provider.Count);
            var finalBuffer = new int[3];
            provider.Fetch(granularity + 498, finalBuffer);
            CollectionAssert.AreEqual(new[] { granularity + 498, granularity + 499, granularity + 500 }, finalBuffer);
        }
    }
}
