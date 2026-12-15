using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Tests
{
    [TestClass]
    public class TextOperationsTests
    {
        private const string ThreeLines = "Hello\r\nworld\r\n!";
        private const string OneLine = "Hello";
        
        [TestMethod]
        public void TestCountLinesEmpty()
        {
            Assert.AreEqual(0, TextOperations.CountLines(""));
        }

        [TestMethod]
        public void TestCountLinesOne()
        {
            Assert.AreEqual(1, TextOperations.CountLines(OneLine));
        }

        [TestMethod]
        public void TestCountLinesThree()
        {
            Assert.AreEqual(3, TextOperations.CountLines(ThreeLines));
        }

        [TestMethod]
        public void TestTrimLinesEmpty()
        {
            var (resultString, linesTrimmed) = TextOperations.TrimLines("", 3);
            Assert.AreEqual("", resultString);
            Assert.AreEqual(0, linesTrimmed);
        }
        
        [TestMethod]
        public void TestDontTrimLines()
        {
            var (resultString, linesTrimmed) = TextOperations.TrimLines(ThreeLines, 3);
            Assert.AreEqual(ThreeLines, resultString);
            Assert.AreEqual(0, linesTrimmed);
        }
        
        [TestMethod]
        public void TestTrimLinesZero()
        {
            var (resultString, linesTrimmed) = TextOperations.TrimLines(ThreeLines, 0);
            Assert.AreEqual("", resultString);
            Assert.AreEqual(3, linesTrimmed);
        }

        [TestMethod]
        public void TestTrimSomeLines()
        {
            var (resultString, linesTrimmed) = TextOperations.TrimLines(ThreeLines, 1);
            Assert.AreEqual("Hello\r\n", resultString);
            Assert.AreEqual(2, linesTrimmed);
        }
        
        [TestMethod]
        public void TestTrimSomeLines2()
        {
            var (resultString, linesTrimmed) = TextOperations.TrimLines(ThreeLines, 2);
            Assert.AreEqual("Hello\r\nworld\r\n", resultString);
            Assert.AreEqual(1, linesTrimmed);
        }

        [TestMethod]
        public void TestGetJsonRangesTextWithoutBraces()
        {
            var ranges = TextOperations.GetJsonRanges("Hello world without braces").ToList();
            Assert.AreEqual(0, ranges.Count);
        }

        [TestMethod]
        public void TestGetJsonRangesPlaceholders()
        {
            var ranges = TextOperations.GetJsonRanges("Value {0} and {1} are placeholders").ToList();
            Assert.AreEqual(0, ranges.Count);
        }

        [TestMethod]
        public void TestGetJsonRangesIndexBrackets()
        {
            var ranges = TextOperations.GetJsonRanges("Component[3] failed").ToList();
            Assert.AreEqual(0, ranges.Count);
        }

        [TestMethod]
        public void TestGetJsonRangesRealJson()
        {
            var ranges = TextOperations.GetJsonRanges("{\"a\":1}").ToList();
            Assert.AreEqual(1, ranges.Count);
            Assert.AreEqual((0, 7), ranges[0]);
        }

        [TestMethod]
        public void TestGetJsonRangesRealJsonWithWhitespaceAfterOpenBrace()
        {
            var ranges = TextOperations.GetJsonRanges("prefix { \"a\": 1 } suffix").ToList();
            Assert.AreEqual(1, ranges.Count);
            Assert.AreEqual((7, 10), ranges[0]);
        }

        [TestMethod]
        public void TestGetJsonRangesMultilineIndentedJson()
        {
            var source = "{\r\n  \"a\": 1\r\n}";
            var ranges = TextOperations.GetJsonRanges(source).ToList();
            Assert.AreEqual(1, ranges.Count);
            Assert.AreEqual((0, source.Length), ranges[0]);
        }

        [TestMethod]
        public void TestGetJsonRangesRealJsonAfterPlaceholder()
        {
            var ranges = TextOperations.GetJsonRanges("Log {0} payload { \"a\": 1 }").ToList();
            Assert.AreEqual(1, ranges.Count);
            Assert.AreEqual((16, 10), ranges[0]);
        }

        [TestMethod]
        public void TestGetJsonRangesMultipleRealJsonObjects()
        {
            var ranges = TextOperations.GetJsonRanges("{\"a\":1} and { \"b\": 2 }").ToList();
            Assert.AreEqual(2, ranges.Count);
            Assert.AreEqual((0, 7), ranges[0]);
            Assert.AreEqual((12, 10), ranges[1]);
        }

        [TestMethod]
        public void TestGetJsonRangesSpaceBeforeCloseBrace()
        {
            var ranges = TextOperations.GetJsonRanges("{ }").ToList();
            Assert.AreEqual(1, ranges.Count);
            Assert.AreEqual((0, 3), ranges[0]);
        }

        [TestMethod]
        public void TestGetJsonRangesSpaceBeforeDigitIsNotJson()
        {
            var ranges = TextOperations.GetJsonRanges("{ 0 }").ToList();
            Assert.AreEqual(0, ranges.Count);
        }

        [TestMethod]
        public void TestGetJsonRangesEmptyAndTrailingOpenBrace()
        {
            Assert.AreEqual(0, TextOperations.GetJsonRanges("").ToList().Count);
            Assert.AreEqual(0, TextOperations.GetJsonRanges("prefix {").ToList().Count);
            Assert.AreEqual(0, TextOperations.GetJsonRanges("prefix {   ").ToList().Count);
        }
        }
}