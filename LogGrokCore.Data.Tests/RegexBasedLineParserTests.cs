using System;
using System.Collections.Generic;
using LogGrokCore.Data;
using LogGrokCore.Data.Monikers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Data.Tests
{
    // The parser derives the first characters of the anchored format regex
    // once at construction. A line whose first character is outside the set
    // skips the regex match.
    [TestClass]
    public class RegexBasedLineParserTests
    {
        private const string DefaultFormatRegex =
            @"^(?<Time>\d{4}-\d{2}-\d{2}\s[^\s]+)\s+(?<Level>[^\s]+)\s+(?<Thread>[^\s]+)"
            + @"\s+(?<Component>[^\s]+)\s+(?<Message>.*)";

        private const string KlFormatRegex =
            @"^(?'Time'\d{2}\:\d{2}\:\d{2}\.\d{3})\t(?'Thread'0x[0-9a-fA-F]+)\t(?'Severity'\w+)"
            + @"\t(?:(?'Component'[^\t]+)?\t)?(?'Message'.*)";

        private const string LogGrokFormatRegex =
            @"^(?'Time'\d{2}\:\d{2}\:\d{2}\.\d{3})\t(?'Process'\d+)\t(?'Thread'0x[0-9a-fA-F]+)"
            + @"\t(?'Severity'\w+)\t(?'Component'[^\t]+\t)?(?'Message'.*)";

        private const string TestRunFormatRegex =
            @"^(?'time'\d{2}\:\d{2}\:\d{2}\.\d{3})\t(?'process_thread'\[\d+-\d+\])\t(?'severity'\w+)?"
            + @"\t(?:[\w|\d]+\.)*(?'component'[^-\s]+)\t(?'message'.*)";

        private const string DefaultFormatLine =
            "2024-01-02 12:00:00.123 INFO 42 App.Component Service started";

        // The shipped formats of LogGrokCore/appsettings.yaml with one valid line each.
        private static IEnumerable<(string Regex, string Line)> GetShippedFormats()
        {
            yield return (DefaultFormatRegex, DefaultFormatLine);
            yield return (KlFormatRegex, "12:00:00.123\t0x1A\tINF\tComponent\tMessage text");
            yield return (LogGrokFormatRegex,
                "00:07:08.703\t10144\t0x1\tINF\tDocumentContainer\tStart loading trace file");
            yield return (TestRunFormatRegex,
                "18:14:53.667\t[4720-16]\tINF\tKL.KsnMock.Client\tReceive packet body");
        }

        private static RegexBasedLineParser CreateParser(string regex)
        {
            return new RegexBasedLineParser(new LogMetaInformation(new LogFormat { Regex = regex }));
        }

        private static int GetComponentCount(string regex)
        {
            return new LogFormat { Regex = regex }.FieldNames.Length;
        }

        private static bool TryParseLine(RegexBasedLineParser parser, string line, int componentCount)
        {
            var placeholder = new int[LineMetaInformation.GetSizeInts(componentCount)];
            return parser.TryParse(line, 0, line.Length,
                new LineMetaInformation(placeholder.AsSpan(), componentCount).ParsedLineComponents);
        }

        // The derived first-character set of every shipped format is the digits.
        [TestMethod]
        public void ShippedFormatsDeriveTheDigitSet()
        {
            foreach (var (regex, _) in GetShippedFormats())
            {
                var ranges = RegexBasedLineParser.GetRequiredFirstChars(regex);
                Assert.IsNotNull(ranges, regex);
                Assert.AreEqual(1, ranges.Length, regex);
                Assert.AreEqual('0', ranges[0].Min, regex);
                Assert.AreEqual('9', ranges[0].Max, regex);
            }
        }

        // The shipped formats parse a valid line that starts with each digit.
        [TestMethod]
        public void ShippedFormatsParseLinesStartingWithADigit()
        {
            foreach (var (regex, line) in GetShippedFormats())
            {
                var parser = CreateParser(regex);
                Assert.IsTrue(TryParseLine(parser, line, GetComponentCount(regex)), regex);
            }
        }

        // A line whose first character is not a digit does not parse:
        // the derived set rejects it before the regex runs.
        [TestMethod]
        public void LinesWithFirstCharOutsideTheDigitSetDoNotParse()
        {
            var parser = CreateParser(DefaultFormatRegex);
            var componentCount = GetComponentCount(DefaultFormatRegex);
            foreach (var firstChar in new[] { ' ', '\t', 'a', 'Z', '#', '.', '[', '\\' })
            {
                var line = firstChar + DefaultFormatLine[1..];
                Assert.IsFalse(TryParseLine(parser, line, componentCount),
                    $"First char: {firstChar}.");
            }
        }

        // A continuation line does not start with the digit that the format requires
        // and does not parse.
        [TestMethod]
        public void ContinuationLinesDoNotParse()
        {
            var continuations = new (string Regex, string Line)[]
            {
                (DefaultFormatRegex,
                    "    at LogGrokCore.Data.LineProcessor.AddLineData() in D:\\src\\line.cs:line 79"),
                (KlFormatRegex, "Exception details without the time prefix"),
                (LogGrokFormatRegex, "    at Some.Component.Method()"),
                (TestRunFormatRegex, "Continuation of the previous message")
            };
            foreach (var (regex, line) in continuations)
            {
                var parser = CreateParser(regex);
                Assert.IsFalse(TryParseLine(parser, line, GetComponentCount(regex)), regex);
            }
        }

        // A boundary line parses and the components keep their positions.
        [TestMethod]
        public void BoundaryLineParsesWithExpectedComponents()
        {
            var parser = CreateParser(DefaultFormatRegex);
            var placeholder = new int[LineMetaInformation.GetSizeInts(5)];
            var parsed = new LineMetaInformation(placeholder.AsSpan(), 5).ParsedLineComponents;
            Assert.IsTrue(parser.TryParse(DefaultFormatLine, 0, DefaultFormatLine.Length, parsed));

            // Time: "2024-01-02 12:00:00.123", Level: "INFO",
            // Component: "App.Component", Message: "Service started"
            Assert.AreEqual(0, parsed.ComponentStart(0));
            Assert.AreEqual(23, parsed.ComponentLength(0));
            Assert.AreEqual(24, parsed.ComponentStart(1));
            Assert.AreEqual(4, parsed.ComponentLength(1));
            Assert.AreEqual(32, parsed.ComponentStart(3));
            Assert.AreEqual(13, parsed.ComponentLength(3));
            Assert.AreEqual(46, parsed.ComponentStart(4));
            Assert.AreEqual(15, parsed.ComponentLength(4));
        }

        // An empty line region does not parse.
        [TestMethod]
        public void EmptyLineRegionDoesNotParse()
        {
            var parser = CreateParser(DefaultFormatRegex);
            var placeholder = new int[LineMetaInformation.GetSizeInts(5)];
            Assert.IsFalse(parser.TryParse(DefaultFormatLine, 0, 0,
                new LineMetaInformation(placeholder.AsSpan(), 5).ParsedLineComponents));
        }

        // A pattern without the '^' anchor does not derive a set:
        // the parser must not skip any line and finds the match inside the line.
        [TestMethod]
        public void UnanchoredPatternDoesNotSkipAnyLine()
        {
            var parser = CreateParser(@"(?<Number>\d+)");
            // a naive first-character derivation would reject the letter 'a'
            Assert.IsTrue(TryParseLine(parser, "abc 123 def", 1));
            var ranges = RegexBasedLineParser.GetRequiredFirstChars(@"(?<Number>\d+)");
            Assert.IsNull(ranges);
        }

        // A pattern whose first token is a set escape ('\s') or a dot does not derive
        // a set: the parser must not skip any line.
        [TestMethod]
        public void NonClassFirstTokenDoesNotSkipAnyLine()
        {
            var whitespaceParser = CreateParser(@"^(?<Pad>\s*)(?<Rest>.*)");
            Assert.IsTrue(TryParseLine(whitespaceParser, "no leading space", 2));
            Assert.IsNull(RegexBasedLineParser.GetRequiredFirstChars(@"^(?<Pad>\s*)(?<Rest>.*)"));

            var dotParser = CreateParser(@"^(?<Any>.)(?<Rest>.*)");
            Assert.IsTrue(TryParseLine(dotParser, "?rest", 2));
            Assert.IsNull(RegexBasedLineParser.GetRequiredFirstChars(@"^(?<Any>.)(?<Rest>.*)"));
        }

        // A character class with a digit shorthand and a range derives both ranges.
        [TestMethod]
        public void CharacterClassWithDigitShorthandDerivesTheRanges()
        {
            var parser = CreateParser(@"^(?<Id>[\da-f]+)\s(?<Rest>.*)");
            Assert.IsTrue(TryParseLine(parser, "dead beef", 2));
            Assert.IsTrue(TryParseLine(parser, "12 34", 2));
            Assert.IsFalse(TryParseLine(parser, "xyz 12", 2));

            var ranges = RegexBasedLineParser.GetRequiredFirstChars(@"^(?<Id>[\da-f]+)\s(?<Rest>.*)");
            Assert.IsNotNull(ranges);
            Assert.AreEqual(2, ranges.Length);
            Assert.AreEqual(('0', '9'), ranges[0]);
            Assert.AreEqual(('a', 'f'), ranges[1]);
        }

        // An optional group or an optional first token does not derive a set.
        [TestMethod]
        public void OptionalFirstTokenDoesNotDeriveASet()
        {
            Assert.IsNull(RegexBasedLineParser.GetRequiredFirstChars(@"^(?'Time'\d{2})?: rest"));
            Assert.IsNull(RegexBasedLineParser.GetRequiredFirstChars(@"^\d*x"));
        }
    }
}
