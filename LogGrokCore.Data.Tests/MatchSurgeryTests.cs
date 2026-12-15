using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Data.Tests
{
    [TestClass]
    public class MatchSurgeryTests
    {
        // Both paths give equal results for a multi-capture group and the full-line group.
        [TestMethod]
        public void BothPathsGiveEqualCapturesForMultiCaptureGroup()
        {
            var regex = new Regex(@"(\w)+", RegexOptions.Compiled);
            var match = regex.Match("abc def");
            Assert.IsTrue(match.Success);

            AssertBothPathsAreEqual(match);
        }

        // Both paths give equal results when an optional group does not participate in the match.
        [TestMethod]
        public void BothPathsGiveEqualCapturesForNonParticipatingGroup()
        {
            var regex = new Regex(@"^(?'Level'INFO|WARN) (?'Thread'\[\d+\])?", RegexOptions.Compiled);
            var match = regex.Match("INFO message");
            Assert.IsTrue(match.Success);

            AssertBothPathsAreEqual(match);
        }

        // Both paths give equal results for a log line regex in the style of LogFormatTests.
        [TestMethod]
        public void BothPathsGiveEqualCapturesForLogLineRegex()
        {
            var regex = new Regex(@"^(?'Date'\S+) (?'Level'\S+) (?'Text'.*)",
                RegexOptions.Compiled | RegexOptions.Singleline);
            var match = regex.Match("2023-01-02 INFO text");
            Assert.IsTrue(match.Success);

            AssertBothPathsAreEqual(match);
        }

        // The public builder gives the flattened index and length pairs and the counts per group.
        [TestMethod]
        public void PublicBuilderProducesExpectedCaptureStructure()
        {
            var regex = new Regex(@"(\w)+", RegexOptions.Compiled);
            var match = regex.Match("abc");
            Assert.IsTrue(match.Success);

            var expectedCounts = new[] { 1, 3 };
            var expectedCaptures = new int[][]
            {
                new[] { 0, 3 },
                new[] { 0, 1, 1, 1, 2, 1 },
            };

            CollectionAssert.AreEqual(expectedCounts, MatchSurgery.BuildMatchCounts(match));
            AssertCapturesAreEqual(expectedCaptures, MatchSurgery.BuildCaptures(match));
        }

        // The private field arrays can hold extra slots beyond 2 * captureCount; compare the meaningful data.
        private static void AssertBothPathsAreEqual(Match match)
        {
            var fieldCaptures = MatchSurgery.GetCaptures(match);
            var builtCaptures = MatchSurgery.BuildCaptures(match);
            var fieldCounts = MatchSurgery.GetMatchCounts(match);
            var builtCounts = MatchSurgery.BuildMatchCounts(match);

            CollectionAssert.AreEqual(fieldCounts, builtCounts);
            Assert.AreEqual(fieldCounts.Length, fieldCaptures.Length);
            Assert.AreEqual(fieldCounts.Length, builtCaptures.Length);
            for (var groupIndex = 0; groupIndex < fieldCounts.Length; groupIndex++)
            {
                if (fieldCounts[groupIndex] == 0)
                {
                    Assert.IsNull(fieldCaptures[groupIndex]);
                    Assert.IsNull(builtCaptures[groupIndex]);
                    continue;
                }
                Assert.IsNotNull(fieldCaptures[groupIndex]);
                Assert.IsNotNull(builtCaptures[groupIndex]);
                var pairLength = fieldCounts[groupIndex] * 2;
                CollectionAssert.AreEqual(
                    fieldCaptures[groupIndex][..pairLength],
                    builtCaptures[groupIndex][..pairLength]);
            }
        }

        private static void AssertCapturesAreEqual(int[][] expected, int[][] actual)
        {
            Assert.AreEqual(expected.Length, actual.Length);
            for (var groupIndex = 0; groupIndex < expected.Length; groupIndex++)
            {
                if (expected[groupIndex] == null)
                {
                    Assert.IsNull(actual[groupIndex]);
                    continue;
                }
                Assert.IsNotNull(actual[groupIndex]);
                CollectionAssert.AreEqual(expected[groupIndex], actual[groupIndex]);
            }
        }
    }
}
