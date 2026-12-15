using LogGrokCore.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Tests;

[TestClass]
public class TextOperationsGetWordSelectionRangeTests
{
    [DataTestMethod]
    [DataRow("hello", 2, 0, 5, "hello")]
    [DataRow("foo bar baz", 5, 4, 3, "bar")]
    [DataRow("alpha beta gamma", 13, 11, 5, "gamma")]
    public void GetWordSelectionRange_MiddleOfWord_SelectsWholeWord(
        string line, int position, int expectedStart, int expectedLength, string expectedWord)
    {
        var range = StringRange.FromString(line);

        var (start, length) = TextOperations.GetWordSelectionRange(range, position);

        Assert.AreEqual(expectedStart, start);
        Assert.AreEqual(expectedLength, length);
        Assert.AreEqual(expectedWord, range.Span.Slice(start, length).ToString());
    }

    [DataTestMethod]
    [DataRow("hello world", 0, 0, 5, "hello")]
    [DataRow("a b", 0, 0, 1, "a")]
    [DataRow("_id42 rest", 0, 0, 5, "_id42")]
    public void GetWordSelectionRange_PositionZero_SelectsFirstWord(
        string line, int position, int expectedStart, int expectedLength, string expectedWord)
    {
        var range = StringRange.FromString(line);

        var (start, length) = TextOperations.GetWordSelectionRange(range, position);

        Assert.AreEqual(expectedStart, start);
        Assert.AreEqual(expectedLength, length);
        Assert.AreEqual(expectedWord, range.Span.Slice(start, length).ToString());
    }

    [DataTestMethod]
    [DataRow("foo bar", 7, 4, 3, "bar")]
    [DataRow("single", 6, 0, 6, "single")]
    [DataRow("foo ", 4, 4, 0, "")]
    [DataRow("---", 3, 3, 0, "")]
    public void GetWordSelectionRange_PositionEqualToLength_SelectsTrailingWordOrEmpty(
        string line, int position, int expectedStart, int expectedLength, string expectedWord)
    {
        var range = StringRange.FromString(line);

        var (start, length) = TextOperations.GetWordSelectionRange(range, position);

        Assert.AreEqual(expectedStart, start);
        Assert.AreEqual(expectedLength, length);
        Assert.AreEqual(expectedWord, range.Span.Slice(start, length).ToString());
    }

    [DataTestMethod]
    [DataRow("foo bar", 8, 4, 3, "bar")]
    [DataRow("foo bar", 100, 4, 3, "bar")]
    [DataRow("foo ", 50, 4, 0, "")]
    public void GetWordSelectionRange_PositionMoreThanLength_ClampsToLength(
        string line, int position, int expectedStart, int expectedLength, string expectedWord)
    {
        var range = StringRange.FromString(line);

        var (start, length) = TextOperations.GetWordSelectionRange(range, position);

        Assert.AreEqual(expectedStart, start);
        Assert.AreEqual(expectedLength, length);
        Assert.AreEqual(expectedWord, range.Span.Slice(start, length).ToString());
    }

    [DataTestMethod]
    [DataRow("hello world", -1, 0, 5, "hello")]
    [DataRow("hello world", -100, 0, 5, "hello")]
    public void GetWordSelectionRange_NegativePosition_ClampsToZero(
        string line, int position, int expectedStart, int expectedLength, string expectedWord)
    {
        var range = StringRange.FromString(line);

        var (start, length) = TextOperations.GetWordSelectionRange(range, position);

        Assert.AreEqual(expectedStart, start);
        Assert.AreEqual(expectedLength, length);
        Assert.AreEqual(expectedWord, range.Span.Slice(start, length).ToString());
    }

    [DataTestMethod]
    [DataRow(-5)]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(50)]
    public void GetWordSelectionRange_EmptyLine_ReturnsZeroRange(int position)
    {
        var range = StringRange.Empty;

        var (start, length) = TextOperations.GetWordSelectionRange(range, position);

        Assert.AreEqual(0, start);
        Assert.AreEqual(0, length);
        Assert.AreEqual(string.Empty, range.Span.Slice(start, length).ToString());
    }

    [DataTestMethod]
    [DataRow("prefix var_123_name suffix", 12, 7, 12, "var_123_name")]
    [DataRow("prefix var_123_name suffix", 10, 7, 12, "var_123_name")]
    [DataRow("__init_01__()", 0, 0, 11, "__init_01__")]
    [DataRow("__init_01__()", 6, 0, 11, "__init_01__")]
    [DataRow("id=4209;", 4, 3, 4, "4209")]
    [DataRow("a_b 1_2", 1, 0, 3, "a_b")]
    [DataRow("a_b 1_2", 5, 4, 3, "1_2")]
    public void GetWordSelectionRange_UnderscoresAndDigits_TreatsAsWordParts(
        string line, int position, int expectedStart, int expectedLength, string expectedWord)
    {
        var range = StringRange.FromString(line);

        var (start, length) = TextOperations.GetWordSelectionRange(range, position);

        Assert.AreEqual(expectedStart, start);
        Assert.AreEqual(expectedLength, length);
        Assert.AreEqual(expectedWord, range.Span.Slice(start, length).ToString());
    }

    [DataTestMethod]
    [DataRow("a---b", 2, 2, 1, "-")]
    [DataRow("foo   bar", 4, 4, 1, " ")]
    public void GetWordSelectionRange_SeparatorBetweenSeparators_SelectsSingleCharacter(
        string line, int position, int expectedStart, int expectedLength, string expectedText)
    {
        var range = StringRange.FromString(line);

        var (start, length) = TextOperations.GetWordSelectionRange(range, position);

        Assert.AreEqual(expectedStart, start);
        Assert.AreEqual(expectedLength, length);
        Assert.AreEqual(expectedText, range.Span.Slice(start, length).ToString());
    }

    [DataTestMethod]
    [DataRow(3, 0, 6, "foo_12")]
    [DataRow(6, 0, 6, "foo_12")]
    [DataRow(20, 0, 6, "foo_12")]
    [DataRow(-3, 0, 6, "foo_12")]
    public void GetWordSelectionRange_SubRangeOfSourceString_UsesSliceBounds(
        int position, int expectedStart, int expectedLength, string expectedWord)
    {
        var range = new StringRange
        {
            SourceString = "xxx foo_12 yyy",
            Start = 4,
            Length = 6
        };

        var (start, length) = TextOperations.GetWordSelectionRange(range, position);

        Assert.AreEqual(expectedStart, start);
        Assert.AreEqual(expectedLength, length);
        Assert.AreEqual(expectedWord, range.Span.Slice(start, length).ToString());
    }
}
