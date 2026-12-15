using System;
using System.Collections.Generic;
using System.Linq;
using LogGrokCore.Correlator.Detection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Correlator.Tests.Detection
{
    [TestClass]
    public class LineMatcherTests
    {
        private static Selection MakeSelection(string name, params FieldCondition[] conditions)
        {
            return new Selection(name, conditions);
        }

        private static FieldCondition MakeCondition(string field, FieldMatchKind kind, params string[] values)
        {
            return new FieldCondition(field, kind, values);
        }

        private static ILineFields Fields(params (string Name, string Value)[] entries)
        {
            return new TestFields(entries);
        }

        private sealed class TestFields : ILineFields
        {
            private readonly (string Name, string Value)[] _entries;

            public TestFields((string Name, string Value)[] entries)
            {
                _entries = entries;
            }

            public bool TryGet(string fieldName, out string value)
            {
                foreach (var entry in _entries)
                {
                    if (string.Equals(entry.Name, fieldName, StringComparison.OrdinalIgnoreCase))
                    {
                        value = entry.Value;
                        return true;
                    }
                }

                value = string.Empty;
                return false;
            }
        }

        [TestMethod]
        public void PlainKeywordMatchesWholeLineCaseInsensitively()
        {
            var matcher = LineMatcher.Create(new[] { "ACCESS VIOLATION" }, null, null);
            Assert.IsTrue(matcher.Matches("access violation", null));
            Assert.IsFalse(matcher.Matches("access violation detected", null));
        }

        [TestMethod]
        public void StarWildcardMatchesAnyPartOfTheLine()
        {
            var matcher = LineMatcher.Create(new[] { "*access violation*" }, null, null);
            Assert.IsTrue(matcher.Matches("An ACCESS VIOLATION happened", null));
            Assert.IsFalse(matcher.Matches("An access denied event", null));
        }

        [TestMethod]
        public void QuestionMarkMatchesSingleCharacter()
        {
            var matcher = LineMatcher.Create(new[] { "file?.log" }, null, null);
            Assert.IsTrue(matcher.Matches("FILE1.LOG", null));
            Assert.IsFalse(matcher.Matches("file12.log", null));
        }

        [TestMethod]
        public void KeywordWithoutAMatchReturnsFalse()
        {
            var matcher = LineMatcher.Create(new[] { "denied" }, null, null);
            Assert.IsFalse(matcher.Matches("access granted", null));
        }

        [TestMethod]
        public void AnyOfSeveralKeywordsMatchesTheLine()
        {
            var matcher = LineMatcher.Create(new[] { "denied", "failure" }, null, null);
            Assert.IsTrue(matcher.Matches("DENIED", null));
            Assert.IsTrue(matcher.Matches("Failure", null));
            Assert.IsFalse(matcher.Matches("access denied", null));
        }

        [TestMethod]
        public void EqualsConditionMatchesValueCaseInsensitively()
        {
            var selection = MakeSelection("suspicious", MakeCondition("User", FieldMatchKind.Equals, "Admin"));
            var matcher = LineMatcher.Create(null, new[] { selection }, null);
            Assert.IsTrue(matcher.Matches("line", Fields(("USER", "ADMIN"))));
            Assert.IsFalse(matcher.Matches("line", Fields(("USER", "guest"))));
        }

        [TestMethod]
        public void ContainsConditionMatchesPartOfTheValue()
        {
            var selection = MakeSelection("shell", MakeCondition("CommandLine", FieldMatchKind.Contains, "powershell"));
            var matcher = LineMatcher.Create(null, new[] { selection }, null);
            Assert.IsTrue(matcher.Matches("line", Fields(("CommandLine", "-nop -Exec POWERSHELL -enc xx"))));
            Assert.IsFalse(matcher.Matches("line", Fields(("CommandLine", "cmd /c dir"))));
        }

        [TestMethod]
        public void StartsWithConditionMatchesThePrefix()
        {
            var selection = MakeSelection("windows", MakeCondition("Path", FieldMatchKind.StartsWith, "c:\\windows"));
            var matcher = LineMatcher.Create(null, new[] { selection }, null);
            Assert.IsTrue(matcher.Matches("line", Fields(("Path", "C:\\Windows\\system32\\cmd.exe"))));
            Assert.IsFalse(matcher.Matches("line", Fields(("Path", "D:\\tools\\cmd.exe"))));
        }

        [TestMethod]
        public void EndsWithConditionMatchesTheSuffix()
        {
            var selection = MakeSelection("executable", MakeCondition("Path", FieldMatchKind.EndsWith, ".exe"));
            var matcher = LineMatcher.Create(null, new[] { selection }, null);
            Assert.IsTrue(matcher.Matches("line", Fields(("Path", "cmd.EXE"))));
            Assert.IsFalse(matcher.Matches("line", Fields(("Path", "cmd.bat"))));
        }

        [TestMethod]
        public void RegexConditionMatchesCaseInsensitively()
        {
            var selection = MakeSelection("failed", MakeCondition("Message", FieldMatchKind.Regex, "^failed.*logon"));
            var matcher = LineMatcher.Create(null, new[] { selection }, null);
            Assert.IsTrue(matcher.Matches("line", Fields(("Message", "FAILED logon attempt for user"))));
            Assert.IsFalse(matcher.Matches("line", Fields(("Message", "user failed the logon"))));
        }

        [TestMethod]
        public void FieldConditionMatchesWhenAnyValueMatches()
        {
            var selection = MakeSelection("privileged", MakeCondition("User", FieldMatchKind.Equals, "admin", "root"));
            var matcher = LineMatcher.Create(null, new[] { selection }, null);
            Assert.IsTrue(matcher.Matches("line", Fields(("User", "ROOT"))));
            Assert.IsFalse(matcher.Matches("line", Fields(("User", "guest"))));
        }

        [TestMethod]
        public void SelectionMatchesOnlyWhenAllItsConditionsMatch()
        {
            var selection = MakeSelection(
                "suspicious",
                MakeCondition("User", FieldMatchKind.Equals, "admin"),
                MakeCondition("EventID", FieldMatchKind.Equals, "4625"));
            var matcher = LineMatcher.Create(null, new[] { selection }, null);
            Assert.IsTrue(matcher.Matches("line", Fields(("User", "admin"), ("EventID", "4625"))));
            Assert.IsFalse(matcher.Matches("line", Fields(("User", "admin"), ("EventID", "4624"))));
        }

        [TestMethod]
        public void MissingFieldMakesTheConditionFail()
        {
            var selection = MakeSelection("byEvent", MakeCondition("EventID", FieldMatchKind.Equals, "4625"));
            var matcher = LineMatcher.Create(null, new[] { selection }, null);
            Assert.IsFalse(matcher.Matches("line", Fields(("User", "admin"))));
        }

        [TestMethod]
        public void NullFieldsMakeEverySelectionFalse()
        {
            var selection = MakeSelection("byUser", MakeCondition("User", FieldMatchKind.Equals, "admin"));
            var matcher = LineMatcher.Create(null, new[] { selection }, null);
            Assert.IsFalse(matcher.Matches("admin did something", null));
        }

        [TestMethod]
        public void FieldNameIsComparedWithoutRegardForCase()
        {
            var selection = MakeSelection("byUser", MakeCondition("user", FieldMatchKind.Equals, "admin"));
            var matcher = LineMatcher.Create(null, new[] { selection }, null);
            Assert.IsTrue(matcher.Matches("line", Fields(("USER", "admin"))));
        }

        [TestMethod]
        public void NullConditionUsesKeywordsEvenWhenSelectionsExist()
        {
            var selection = MakeSelection("neverTrue", MakeCondition("EventID", FieldMatchKind.Equals, "1"));
            var matcher = LineMatcher.Create(new[] { "*denied*" }, new[] { selection }, null);
            Assert.IsTrue(matcher.Matches("ACCESS DENIED", Fields(("EventID", "2"))));
        }

        [TestMethod]
        public void NullConditionWithOnlySelectionsRequiresAllOfThem()
        {
            var byUser = MakeSelection("byUser", MakeCondition("User", FieldMatchKind.Equals, "admin"));
            var byEvent = MakeSelection("byEvent", MakeCondition("EventID", FieldMatchKind.Equals, "4625"));
            var matcher = LineMatcher.Create(null, new[] { byUser, byEvent }, null);
            Assert.IsTrue(matcher.Matches("line", Fields(("User", "admin"), ("EventID", "4625"))));
            Assert.IsFalse(matcher.Matches("line", Fields(("User", "admin"), ("EventID", "4624"))));
        }

        [TestMethod]
        public void MatcherWithoutAnyCriteriaMatchesEveryLine()
        {
            var matcher = LineMatcher.Create(null, null, null);
            Assert.IsTrue(matcher.Matches("anything", null));
        }

        [TestMethod]
        public void ConditionSelectsNamedSelections()
        {
            var byUser = MakeSelection("byUser", MakeCondition("User", FieldMatchKind.Equals, "admin"));
            var byEvent = MakeSelection("byEvent", MakeCondition("EventID", FieldMatchKind.Equals, "4625"));
            var matcher = LineMatcher.Create(null, new[] { byUser, byEvent }, "byUser or byEvent");
            Assert.IsTrue(matcher.Matches("line", Fields(("User", "admin"))));
            Assert.IsTrue(matcher.Matches("line", Fields(("EventID", "4625"))));
            Assert.IsFalse(matcher.Matches("line", Fields(("User", "guest"))));
        }
    }
}
