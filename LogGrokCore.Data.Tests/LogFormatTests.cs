using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Data.Tests
{
    [TestClass]
    public class LogFormatTests
    {
        private const string RegexString = @"^(?'Date'\S+) (?'Level'\S+) (?'Text'.*)";
        private const string SwappedRegexString = @"^(?'Level'\S+) (?'Date'\S+) (?'Text'.*)";

        // A name from IndexedFields that is not a named group of the regex rejects the format.
        [TestMethod]
        public void UnknownIndexedFieldIsRejected()
        {
            var format = CreateFormat();
            format.IndexedFields = new[] { "Missing" };
            Assert.IsFalse(format.IsCorrect());
        }

        // The positive anchor: a format with known indexed fields stays correct.
        [TestMethod]
        public void FormatWithKnownIndexedFieldsIsCorrect()
        {
            var format = CreateFormat();
            Assert.IsTrue(format.IsCorrect());
        }

        // A format with no indexed fields is not affected by the validation.
        [TestMethod]
        public void FormatWithoutIndexedFieldsIsCorrect()
        {
            var format = new LogFormat { Regex = RegexString };
            Assert.IsTrue(format.IsCorrect());
        }

        // An invalid regex rejects the format.
        [TestMethod]
        public void InvalidRegexIsRejected()
        {
            var format = new LogFormat { Regex = "((", IndexedFields = Array.Empty<string>() };
            Assert.IsFalse(format.IsCorrect());
        }

        // The numbers of the indexed fields follow the group order
        // and the cache resets on a change of the regex.
        [TestMethod]
        public void IndexedFieldNumbersFollowTheGroupOrderAndResetOnRegexChange()
        {
            var format = CreateFormat();
            CollectionAssert.AreEqual(new[] { 1, 0 }, format.IndexedFieldNumbers);
            CollectionAssert.AreEqual(new[] { 1, 0 }, format.IndexedFieldNumbers);
            format.Regex = SwappedRegexString;
            CollectionAssert.AreEqual(new[] { 0, 1 }, format.IndexedFieldNumbers);
        }

        private static LogFormat CreateFormat()
        {
            return new LogFormat
            {
                Regex = RegexString,
                IndexedFields = new[] { "Level", "Date" },
                Transformations = Array.Empty<string>()
            };
        }
    }
}
