using System;
using LogGrokCore.Controls;
using LogGrokCore.Data;
using LogGrokCore.Data.Monikers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Tests;

[TestClass]
public class LineViewModelCacheTests
{
    private const string LineText = "INFO test message";

    private sealed class CountingLineParser : ILineParser
    {
        private readonly RegexBasedLineParser _parser;

        public CountingLineParser(RegexBasedLineParser parser)
        {
            _parser = parser;
        }

        public int ParseCallCount { get; private set; }

        public bool TryParse(string input, int beginning, int length, in ParsedLineComponents components)
            => _parser.TryParse(input, beginning, length, in components);

        public ParseResult Parse(string input)
        {
            ParseCallCount++;
            return _parser.Parse(input);
        }
    }

    private static CountingLineParser CreateCountingParser()
    {
        var logFormat = new LogFormat
        {
            Regex = @"^(?'Level'[A-Z]+)\s(?'Message'.*)",
            IndexedFields = new[] { "Level" },
            Transformations = Array.Empty<string>(),
            XorMask = 0
        };

        return new CountingLineParser(new RegexBasedLineParser(new LogMetaInformation(logFormat)));
    }

    private static LineViewModel CreateLineViewModel(ILineParser parser, int index)
    {
        return new LineViewModel(index, LineText, parser, new Selection(),
            new TransformationPerformer(Array.Empty<string>()));
    }

    [TestMethod]
    public void Constructor_DoesNotParse_FirstColumnAccessParsesOnce()
    {
        var parser = CreateCountingParser();
        var lineViewModel = CreateLineViewModel(parser, 7);

        Assert.AreEqual(0, parser.ParseCallCount);

        _ = lineViewModel[0];
        Assert.AreEqual(1, parser.ParseCallCount);

        _ = lineViewModel[0];
        _ = lineViewModel[1];
        Assert.AreEqual(1, parser.ParseCallCount);
    }

    [TestMethod]
    public void RepeatedAccessOfSameColumn_ReturnsSameLinePartViewModelInstance()
    {
        var lineViewModel = CreateLineViewModel(CreateCountingParser(), 7);

        var first = lineViewModel[0];
        var second = lineViewModel[0];

        Assert.AreSame(first, second);
    }

    [TestMethod]
    public void AccessOfDifferentColumns_ReturnsDifferentInstances()
    {
        var lineViewModel = CreateLineViewModel(CreateCountingParser(), 7);

        Assert.AreNotSame(lineViewModel[0], lineViewModel[1]);
    }

    [TestMethod]
    public void LinePartUniqueId_IsHashCodeOfLineIndexAndColumnIndex()
    {
        var lineViewModel = CreateLineViewModel(CreateCountingParser(), 7);

        Assert.AreEqual(HashCode.Combine(7, 1), lineViewModel[1].TextModel.UniqueId);
        Assert.AreEqual(HashCode.Combine(7, 1), lineViewModel[1].TextModel.UniqueId);
    }

    [TestMethod]
    public void EqualsGetHashCodeAndToString_BehaveAsBefore()
    {
        var first = CreateLineViewModel(CreateCountingParser(), 7);
        var second = CreateLineViewModel(CreateCountingParser(), 7);
        var other = CreateLineViewModel(CreateCountingParser(), 8);

        Assert.AreEqual(first, second);
        Assert.AreEqual(first.GetHashCode(), second.GetHashCode());
        Assert.AreNotEqual(first, other);
        Assert.AreEqual(LineText, first.ToString());
    }
}
