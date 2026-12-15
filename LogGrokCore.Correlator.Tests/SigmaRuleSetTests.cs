using System;
using System.Collections.Generic;
using System.Linq;
using LogGrokCore.Correlator.Sigma;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Correlator.Tests
{
    // The key of a correlation rule and the filter of the disabled rule keys.
    [TestClass]
    public class SigmaRuleSetTests
    {
        [TestMethod]
        public void KeyIsTheIdThenTheNameThenTheTitleThenEmpty()
        {
            Assert.AreEqual("id-1", CreateRule("id-1", "name-1", "title-1").Key);
            Assert.AreEqual("name-2", CreateRule(null, "name-2", "title-2").Key);
            Assert.AreEqual("title-3", CreateRule(null, null, "title-3").Key);
            Assert.AreEqual(string.Empty, CreateRule(null, null, null).Key);
        }

        [TestMethod]
        public void ExcludingRemovesOneRuleAndKeepsTheOtherRules()
        {
            var set = CreateRuleSet(
                new[] { CreateRule("id-1", null, "title-1"), CreateRule("id-2", null, "title-2") });

            var filtered = set.Excluding(new[] { "id-1" });

            Assert.AreEqual(1, filtered.CorrelationRules.Count);
            Assert.AreEqual("id-2", filtered.CorrelationRules[0].Key);
        }

        [TestMethod]
        public void ExcludingKeepsTheBaseRulesAndTheErrors()
        {
            var set = new SigmaRuleSet(
                new[] { CreateBaseRule("base-1"), CreateBaseRule("base-2") },
                new[] { CreateRule("id-1", null, "title-1"), CreateRule("id-2", null, "title-2") },
                new[] { "defect-1", "defect-2" });

            var filtered = set.Excluding(new[] { "id-1" });

            Assert.AreEqual(2, filtered.Rules.Count);
            Assert.AreEqual("base-1", filtered.Rules[0].Id);
            Assert.AreEqual("base-2", filtered.Rules[1].Id);
            Assert.IsTrue(set.Errors.SequenceEqual(filtered.Errors), "The errors of the set did not stay.");
        }

        [TestMethod]
        public void ExcludingNeverRemovesARuleWithAnEmptyKey()
        {
            var unnamedRule = CreateRule(null, null, null);
            var set = CreateRuleSet(
                new[] { unnamedRule, CreateRule("id-1", null, "title-1") });

            var filtered = set.Excluding(new[] { "id-1" });
            Assert.AreEqual(1, filtered.CorrelationRules.Count);
            Assert.AreSame(unnamedRule, filtered.CorrelationRules[0]);

            filtered = set.Excluding(new[] { string.Empty });
            Assert.AreEqual(2, filtered.CorrelationRules.Count);
        }

        private static SigmaCorrelationRule CreateRule(string? id, string? name, string? title)
        {
            return new SigmaCorrelationRule(
                id,
                name,
                title,
                null,
                SigmaCorrelationType.EventCount,
                Array.Empty<string>(),
                Array.Empty<string>(),
                null,
                null,
                null,
                null,
                Array.Empty<string>());
        }

        private static SigmaRule CreateBaseRule(string id)
        {
            return new SigmaRule(
                id,
                null,
                null,
                null,
                null,
                new SigmaDetection(
                    Array.Empty<string>(),
                    new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>>(),
                    null));
        }

        private static SigmaRuleSet CreateRuleSet(IReadOnlyList<SigmaCorrelationRule> correlationRules)
        {
            return new SigmaRuleSet(
                Array.Empty<SigmaRule>(),
                correlationRules,
                Array.Empty<string>());
        }
    }
}
