using System;
using System.Collections.Generic;
using System.Linq;
using LogGrokCore.Data.IndexTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Data.Tests
{
    [TestClass]
    public class LongsLeafTests
    {
        [TestMethod]
        public void Add_ValueSpanExceedingIntMaxValue_SplitsAndReadsBackCorrectValues()
        {
            var firstLeaf = new LongsLeaf(0L, 0);
            var expected = new[]
            {
                0L,
                1_000_000_000L,
                int.MaxValue,
                (long)int.MaxValue + 1,
                5_000_000_000L,
                5_000_000_123L
            };

            Assert.IsNull(firstLeaf.Add(expected[1], 1));
            Assert.IsNull(firstLeaf.Add(expected[2], 2));

            var secondLeaf = firstLeaf.Add(expected[3], 3);
            Assert.IsNotNull(secondLeaf);
            Assert.AreSame(secondLeaf, firstLeaf.Next);
            Assert.AreEqual(3, firstLeaf.Count);
            Assert.AreEqual(3, secondLeaf!.MinIndex);
            Assert.AreEqual(expected[3], secondLeaf.FirstValue);

            var thirdLeaf = secondLeaf.Add(expected[4], 4);
            Assert.IsNotNull(thirdLeaf);
            Assert.AreSame(thirdLeaf, secondLeaf.Next);
            Assert.AreEqual(1, secondLeaf.Count);
            Assert.AreEqual(4, thirdLeaf!.MinIndex);
            Assert.AreEqual(expected[4], thirdLeaf.FirstValue);

            Assert.IsNull(thirdLeaf.Add(expected[5], 5));
            Assert.AreEqual(2, thirdLeaf.Count);

            Assert.AreEqual(expected[0], firstLeaf[0]);
            Assert.AreEqual(expected[1], firstLeaf[1]);
            Assert.AreEqual(expected[2], firstLeaf[2]);
            Assert.AreEqual(expected[3], secondLeaf[0]);
            Assert.AreEqual(expected[4], thirdLeaf[0]);
            Assert.AreEqual(expected[5], thirdLeaf[1]);

            CollectionAssert.AreEqual(expected, firstLeaf.GetEnumerableFromIndex(0).ToArray());
            CollectionAssert.AreEqual(new[] { expected[0], expected[1], expected[2] }, firstLeaf.ToArray());
            CollectionAssert.AreEqual(new[] { expected[3] }, secondLeaf.ToArray());
            CollectionAssert.AreEqual(new[] { expected[4], expected[5] }, thirdLeaf.ToArray());
        }

        [TestMethod]
        public void Add_NegativeAndExtremeLongDeltas_PreservesAllValues()
        {
            var values = new[]
            {
                0L,
                -50L,
                int.MinValue,
                (long)int.MinValue - 1,
                long.MinValue,
                long.MaxValue,
                long.MaxValue - 10,
                long.MinValue
            };

            var firstLeaf = new LongsLeaf(values[0], 0);
            var currentLeaf = firstLeaf;

            for (var i = 1; i < values.Length; i++)
            {
                var nextLeaf = currentLeaf.Add(values[i], i);
                if (nextLeaf != null)
                {
                    currentLeaf = nextLeaf;
                }
            }

            CollectionAssert.AreEqual(values, firstLeaf.GetEnumerableFromIndex(0).ToArray());
        }

        [TestMethod]
        public void GetEnumerator_NonZeroFirstValue_YieldsActualValues()
        {
            var leaf = new LongsLeaf(5_000_000_000L, 42);
            Assert.IsNull(leaf.Add(5_000_000_100L, 43));
            Assert.IsNull(leaf.Add(5_000_000_250L, 44));

            var expected = new[] { 5_000_000_000L, 5_000_000_100L, 5_000_000_250L };
            CollectionAssert.AreEqual(expected, leaf.ToArray());
        }

        [TestMethod]
        public void FindByValue_NonZeroFirstValueAndOutOfIntRangeQueries_ReturnsExpectedIndex()
        {
            const long baseValue = 10_000_000_000L;
            var leaf = new LongsLeaf(baseValue, 100);
            Assert.IsNull(leaf.Add(baseValue + 500L, 101));
            Assert.IsNull(leaf.Add(baseValue + int.MaxValue, 102));

            Assert.AreEqual((100, leaf), leaf.FindByValue(baseValue));
            Assert.AreEqual((101, leaf), leaf.FindByValue(baseValue + 250L));
            Assert.AreEqual((101, leaf), leaf.FindByValue(baseValue + 500L));
            Assert.AreEqual((102, leaf), leaf.FindByValue(baseValue + int.MaxValue));
            Assert.AreEqual((103, leaf), leaf.FindByValue(baseValue + int.MaxValue + 1L));

            Assert.AreEqual((100, leaf), leaf.FindByValue(baseValue - 10));
            Assert.AreEqual((100, leaf), leaf.FindByValue(baseValue + int.MinValue));
            Assert.AreEqual((100, leaf), leaf.FindByValue(baseValue + int.MinValue - 1L));
            Assert.AreEqual((100, leaf), leaf.FindByValue(0L));
            Assert.AreEqual((100, leaf), leaf.FindByValue(long.MinValue));

            Assert.AreEqual((103, leaf), leaf.FindByValue(baseValue + 5_000_000_000L));
            Assert.AreEqual((103, leaf), leaf.FindByValue(long.MaxValue));
        }

        [TestMethod]
        public void IndexTree_ManyDeltaSplitsExceedingNodeCapacity_BuildsMultiLevelTreeCorrectly()
        {
            const int count = 40; // Exceeds nodeCapacity=16 so TreeNode also splits
            const long step = 3_000_000_000L;
            var tree = new IndexTree<long, LongsLeaf>(16, l => new LongsLeaf(l, 0));
            var expected = new long[count];

            for (var i = 0; i < count; i++)
            {
                expected[i] = i * step;
                tree.Add(expected[i]);
            }

            Assert.AreEqual(count, tree.Count);
            for (var i = 0; i < count; i++)
            {
                Assert.AreEqual(expected[i], tree[i], $"Mismatch at index {i}.");
                Assert.AreEqual(i, tree.FindIndexByValue(expected[i]), $"Lookup mismatch at index {i}.");
            }

            CollectionAssert.AreEqual(expected, tree.GetEnumerableFromIndex(0).ToArray());

            var midGap = expected[20] + 2_500_000_000L;
            Assert.AreEqual(21, tree.FindIndexByValue(midGap));
            CollectionAssert.AreEqual(expected.Skip(21).ToArray(), tree.GetEnumerableFromValue(midGap).ToArray());
        }

        [TestMethod]
        public void IndexTree_SpanExceedingIntMaxValue_ReadsAndSearchesCorrectly()
        {
            var tree = new IndexTree<long, LongsLeaf>(16, l => new LongsLeaf(l, 0));
            var expected = new List<long>();

            for (var i = 0; i < 100; i++)
            {
                var value = i * 100_000_000L;
                expected.Add(value);
                tree.Add(value);
            }

            // Add a > int.MaxValue gap between adjacent entries to verify cross-leaf search
            var afterLargeGap = expected[^1] + 5_000_000_000L;
            expected.Add(afterLargeGap);
            tree.Add(afterLargeGap);

            expected.Add(afterLargeGap + 42L);
            tree.Add(afterLargeGap + 42L);

            Assert.AreEqual(expected.Count, tree.Count);

            for (var i = 0; i < expected.Count; i++)
            {
                Assert.AreEqual(expected[i], tree[i], $"Mismatch at index {i}.");
            }

            CollectionAssert.AreEqual(expected, tree.GetEnumerableFromIndex(0).ToList());
            CollectionAssert.AreEqual(expected.Skip(50).ToList(), tree.GetEnumerableFromIndex(50).ToList());

            Assert.AreEqual(0, tree.FindIndexByValue(0L));
            Assert.AreEqual(25, tree.FindIndexByValue(2_500_000_000L));
            Assert.AreEqual(26, tree.FindIndexByValue(2_500_000_001L));

            var midLargeGap = expected[99] + 3_000_000_000L;
            Assert.AreEqual(100, tree.FindIndexByValue(midLargeGap));
            CollectionAssert.AreEqual(
                new[] { afterLargeGap, afterLargeGap + 42L },
                tree.GetEnumerableFromValue(midLargeGap).ToList());
        }

        [TestMethod]
        public void IndexTree_MoreThanLeafCapacityEntries_SplitsByCapacityAndReadsBack()
        {
            const int totalCount = 64 * 1024 + 100;
            const long step = 100L;
            var tree = new IndexTree<long, LongsLeaf>(16, l => new LongsLeaf(l, 0));

            for (var i = 0; i < totalCount; i++)
            {
                tree.Add(i * step);
            }

            Assert.AreEqual(totalCount, tree.Count);
            Assert.AreEqual(0L, tree[0]);
            Assert.AreEqual((64 * 1024 - 1) * step, tree[64 * 1024 - 1]);
            Assert.AreEqual((64 * 1024) * step, tree[64 * 1024]);
            Assert.AreEqual((totalCount - 1) * step, tree[totalCount - 1]);

            var sliceStart = 64 * 1024 - 5;
            var slice = tree.GetEnumerableFromIndex(sliceStart).Take(10).ToArray();
            var expectedSlice = Enumerable.Range(sliceStart, 10).Select(i => i * step).ToArray();
            CollectionAssert.AreEqual(expectedSlice, slice);
        }

        [TestMethod]
        public void LineIndex_OffsetsSpanningMoreThanTwoGigabytes_ReturnsCorrectOffsetsAndLengths()
        {
            const int lineLength = 1_048_576; // 1 MiB
            const int lineCount = 3000;       // ~3 GiB total, fewer than 64K lines
            var lineIndex = new LineIndex();

            for (var i = 0; i < lineCount; i++)
            {
                lineIndex.Add((long)i * lineLength);
            }

            lineIndex.Finish(lineLength);

            Assert.AreEqual(lineCount, lineIndex.Count);

            var checkIndices = new[] { 0, 1, 2047, 2048, 2049, lineCount - 1 };
            foreach (var i in checkIndices)
            {
                var (offset, length) = lineIndex.GetLine(i);
                Assert.AreEqual((long)i * lineLength, offset, $"Wrong offset at line {i}.");
                Assert.AreEqual(lineLength, length, $"Wrong length at line {i}.");
            }

            Span<(long offset, int length)> buffer = stackalloc (long offset, int length)[10];
            lineIndex.Fetch(2045, buffer);
            for (var i = 0; i < buffer.Length; i++)
            {
                var lineNum = 2045 + i;
                Assert.AreEqual((long)lineNum * lineLength, buffer[i].offset, $"Wrong fetched offset at line {lineNum}.");
                Assert.AreEqual(lineLength, buffer[i].length, $"Wrong fetched length at line {lineNum}.");
            }
        }
    }
}
