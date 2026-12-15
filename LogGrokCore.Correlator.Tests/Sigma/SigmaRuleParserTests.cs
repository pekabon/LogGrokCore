using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using LogGrokCore.Correlator.Sigma;

namespace LogGrokCore.Correlator.Tests.Sigma
{
    [TestClass]
    public class SigmaRuleParserTests
    {
        private const string BaseRuleYaml = @"
title: Login Brute Force
id: 8c4f0e70-8b1d-4a1e-9b1f-2f5e6d7c8a9b
name: login_brute_force
status: stable
level: high
detection:
  keywords:
    - failed
    - 403
  selection:
    EventID: 4625
    User|endswith:
      - alice
      - bob
  condition: selection
";

        private const string BaseRuleReferenceYaml = @"
title: Base Rule
id: r1
detection:
  condition: selection
";

        [TestMethod]
        public void ParseBaseRuleReadsAllModelProperties()
        {
            var ruleSet = Parse(BaseRuleYaml);

            Assert.AreEqual(0, ruleSet.Errors.Count);
            Assert.AreEqual(1, ruleSet.Rules.Count);
            var rule = ruleSet.Rules[0];
            Assert.AreEqual("8c4f0e70-8b1d-4a1e-9b1f-2f5e6d7c8a9b", rule.Id);
            Assert.AreEqual("login_brute_force", rule.Name);
            Assert.AreEqual("Login Brute Force", rule.Title);
            Assert.AreEqual("stable", rule.Status);
            Assert.AreEqual("high", rule.Level);

            var detection = rule.Detection;
            Assert.IsTrue(detection.Keywords.SequenceEqual(new[] { "failed", "403" }));
            Assert.AreEqual("selection", detection.Condition);
            Assert.AreEqual(1, detection.Selections.Count);
            var selection = detection.Selections["selection"];
            Assert.IsTrue(selection["EventID"].SequenceEqual(new[] { "4625" }));
            Assert.IsTrue(selection["User|endswith"].SequenceEqual(new[] { "alice", "bob" }));
        }

        [TestMethod]
        public void FindRuleFindsByIdAndByName()
        {
            var ruleSet = Parse(BaseRuleYaml);

            var byId = ruleSet.FindRule("8c4f0e70-8b1d-4a1e-9b1f-2f5e6d7c8a9b");
            var byName = ruleSet.FindRule("login_brute_force");

            Assert.AreSame(ruleSet.Rules[0], byId);
            Assert.AreSame(ruleSet.Rules[0], byName);
            Assert.IsNull(ruleSet.FindRule("unknown"));
        }

        [TestMethod]
        public void ParseCorrelationRuleReadsAllModelProperties()
        {
            var yaml = BaseRuleYaml + @"
---
title: Brute Force Correlation
id: c0a3d758-1d20-4f7e-9f2b-3e4d5c6b7a80
name: brute_force_corr
level: medium
correlation:
  type: temporal
  rules:
    - 8c4f0e70-8b1d-4a1e-9b1f-2f5e6d7c8a9b
  group-by:
    - User
  timespan: 10m
  x-reset-rules:
    - login_brute_force
";
            var ruleSet = Parse(yaml);

            Assert.AreEqual(0, ruleSet.Errors.Count);
            Assert.AreEqual(1, ruleSet.Rules.Count);
            Assert.AreEqual(1, ruleSet.CorrelationRules.Count);
            var correlation = ruleSet.CorrelationRules[0];
            Assert.AreEqual("c0a3d758-1d20-4f7e-9f2b-3e4d5c6b7a80", correlation.Id);
            Assert.AreEqual("brute_force_corr", correlation.Name);
            Assert.AreEqual("Brute Force Correlation", correlation.Title);
            Assert.AreEqual("medium", correlation.Level);
            Assert.AreEqual(SigmaCorrelationType.Temporal, correlation.Type);
            Assert.IsTrue(correlation.Rules.SequenceEqual(new[] { "8c4f0e70-8b1d-4a1e-9b1f-2f5e6d7c8a9b" }));
            Assert.IsTrue(correlation.GroupBy.SequenceEqual(new[] { "User" }));
            Assert.AreEqual(TimeSpan.FromMinutes(10), correlation.Timespan);
            Assert.IsNull(correlation.ConditionOperator);
            Assert.IsNull(correlation.ConditionCount);
            Assert.IsNull(correlation.Field);
            Assert.IsTrue(correlation.ResetRules.SequenceEqual(new[] { "login_brute_force" }));
        }

        [TestMethod]
        public void ParseCorrelationTypeMapsAllTypesAndCondition()
        {
            var yaml = BaseRuleReferenceYaml + @"
---
title: Event Count
correlation:
  type: event_count
  rules: [r1]
  timespan: 5m
  condition: gt 3
---
title: Value Count
correlation:
  type: value_count
  rules: [r1]
  timespan: 5m
  condition: lt 2
  field: User
---
title: Temporal
correlation:
  type: temporal
  rules: [r1]
  timespan: 30m
---
title: Temporal Ordered
correlation:
  type: temporal_ordered
  rules: [r1]
  timespan: 1h
";
            var ruleSet = Parse(yaml);

            Assert.AreEqual(0, ruleSet.Errors.Count);
            Assert.AreEqual(4, ruleSet.CorrelationRules.Count);
            var eventCount = ruleSet.CorrelationRules[0];
            Assert.AreEqual(SigmaCorrelationType.EventCount, eventCount.Type);
            Assert.AreEqual("gt", eventCount.ConditionOperator);
            Assert.AreEqual(3, eventCount.ConditionCount);
            var valueCount = ruleSet.CorrelationRules[1];
            Assert.AreEqual(SigmaCorrelationType.ValueCount, valueCount.Type);
            Assert.AreEqual("lt", valueCount.ConditionOperator);
            Assert.AreEqual(2, valueCount.ConditionCount);
            Assert.AreEqual("User", valueCount.Field);
            var temporal = ruleSet.CorrelationRules[2];
            Assert.AreEqual(SigmaCorrelationType.Temporal, temporal.Type);
            Assert.AreEqual(TimeSpan.FromMinutes(30), temporal.Timespan);
            var temporalOrdered = ruleSet.CorrelationRules[3];
            Assert.AreEqual(SigmaCorrelationType.TemporalOrdered, temporalOrdered.Type);
            Assert.AreEqual(TimeSpan.FromHours(1), temporalOrdered.Timespan);
        }

        [TestMethod]
        public void NumbersBecomeStringsWithInvariantCulture()
        {
            var yaml = @"
title: Numbers
id: r1
detection:
  keywords:
    - 403
    - 4.5
    - 'quoted'
  selection:
    EventID: 4625
  condition: selection
";
            var ruleSet = Parse(yaml);

            Assert.AreEqual(0, ruleSet.Errors.Count);
            var detection = ruleSet.Rules[0].Detection;
            Assert.IsTrue(detection.Keywords.SequenceEqual(new[] { "403", "4.5", "quoted" }));
            Assert.IsTrue(detection.Selections["selection"]["EventID"].SequenceEqual(new[] { "4625" }));
        }

        [TestMethod]
        public void DocumentWithoutDetectionAndCorrelationIsAnError()
        {
            var yaml = BaseRuleYaml + @"
---
title: Neither
level: low
";
            var ruleSet = Parse(yaml);

            Assert.AreEqual(1, ruleSet.Errors.Count);
            StringAssert.StartsWith(ruleSet.Errors[0], "test.yaml: Neither: ");
            Assert.AreEqual(1, ruleSet.Rules.Count);
        }

        [TestMethod]
        public void UnknownCorrelationTypeIsAnError()
        {
            var yaml = BaseRuleReferenceYaml + @"
---
title: Wrong Type
correlation:
  type: unknown_type
  rules: [r1]
  timespan: 5m
";
            var ruleSet = Parse(yaml);

            Assert.AreEqual(1, ruleSet.Errors.Count);
            StringAssert.Contains(ruleSet.Errors[0], "unknown_type");
            StringAssert.StartsWith(ruleSet.Errors[0], "test.yaml: Wrong Type: ");
            Assert.AreEqual(0, ruleSet.CorrelationRules.Count);
        }

        [TestMethod]
        public void CorrelationWithoutRulesIsAnError()
        {
            var yaml = @"
title: No Rules
correlation:
  type: event_count
  timespan: 5m
  condition: gt 1
";
            var ruleSet = Parse(yaml);

            Assert.AreEqual(1, ruleSet.Errors.Count);
            Assert.AreEqual(0, ruleSet.CorrelationRules.Count);
        }

        [TestMethod]
        public void UnknownRuleReferenceIsAnError()
        {
            var yaml = BaseRuleReferenceYaml + @"
---
title: Bad Reference
correlation:
  type: temporal
  rules: [missing_rule]
  timespan: 5m
";
            var ruleSet = Parse(yaml);

            Assert.AreEqual(1, ruleSet.Errors.Count);
            StringAssert.Contains(ruleSet.Errors[0], "missing_rule");
            Assert.AreEqual(1, ruleSet.Rules.Count);
            Assert.AreEqual(0, ruleSet.CorrelationRules.Count);
        }

        [TestMethod]
        public void CountTypeWithoutConditionIsAnError()
        {
            var yaml = BaseRuleReferenceYaml + @"
---
title: No Condition
correlation:
  type: event_count
  rules: [r1]
  timespan: 5m
";
            var ruleSet = Parse(yaml);

            Assert.AreEqual(1, ruleSet.Errors.Count);
            Assert.AreEqual(0, ruleSet.CorrelationRules.Count);
        }

        [TestMethod]
        public void ConditionWithUnknownOperatorIsAnError()
        {
            var yaml = BaseRuleReferenceYaml + @"
---
title: Bad Operator
correlation:
  type: event_count
  rules: [r1]
  timespan: 5m
  condition: between 3
";
            var ruleSet = Parse(yaml);

            Assert.AreEqual(1, ruleSet.Errors.Count);
            StringAssert.Contains(ruleSet.Errors[0], "between 3");
            Assert.AreEqual(0, ruleSet.CorrelationRules.Count);
        }

        [TestMethod]
        public void ConditionWithNonIntegerCountIsAnError()
        {
            var yaml = BaseRuleReferenceYaml + @"
---
title: Bad Count
correlation:
  type: value_count
  rules: [r1]
  timespan: 5m
  condition: gt abc
  field: User
";
            var ruleSet = Parse(yaml);

            Assert.AreEqual(1, ruleSet.Errors.Count);
            Assert.AreEqual(0, ruleSet.CorrelationRules.Count);
        }

        [TestMethod]
        public void ValueCountWithoutFieldIsAnError()
        {
            var yaml = BaseRuleReferenceYaml + @"
---
title: No Field
correlation:
  type: value_count
  rules: [r1]
  timespan: 5m
  condition: gt 1
";
            var ruleSet = Parse(yaml);

            Assert.AreEqual(1, ruleSet.Errors.Count);
            Assert.AreEqual(0, ruleSet.CorrelationRules.Count);
        }

        [TestMethod]
        public void InvalidTimespanIsAnError()
        {
            var withoutUnit = @"
title: Bad Timespan
correlation:
  type: temporal
  rules: [r1]
  timespan: 10x
";
            var unitFirst = @"
title: Bad Timespan Order
correlation:
  type: temporal
  rules: [r1]
  timespan: m10
";
            Assert.AreEqual(1, Parse(withoutUnit).Errors.Count);
            Assert.AreEqual(1, Parse(unitFirst).Errors.Count);
        }

        [TestMethod]
        public void ResetRulesOnNonTemporalTypeIsAnError()
        {
            var yaml = BaseRuleReferenceYaml + @"
---
title: Reset On Count
correlation:
  type: event_count
  rules: [r1]
  timespan: 5m
  condition: gt 1
  x-reset-rules: [r1]
";
            var ruleSet = Parse(yaml);

            Assert.AreEqual(1, ruleSet.Errors.Count);
            StringAssert.Contains(ruleSet.Errors[0], "x-reset-rules");
            Assert.AreEqual(0, ruleSet.CorrelationRules.Count);
        }

        [TestMethod]
        public void DuplicateIdDropsTheSecondRule()
        {
            var yaml = BaseRuleYaml + @"
---
title: Login Brute Force Copy
id: 8c4f0e70-8b1d-4a1e-9b1f-2f5e6d7c8a9b
detection:
  condition: selection
";
            var ruleSet = Parse(yaml);

            Assert.AreEqual(1, ruleSet.Errors.Count);
            StringAssert.Contains(ruleSet.Errors[0], "Duplicate rule id");
            StringAssert.StartsWith(ruleSet.Errors[0], "test.yaml: Login Brute Force Copy: ");
            Assert.AreEqual(1, ruleSet.Rules.Count);
            Assert.AreEqual("Login Brute Force", ruleSet.Rules[0].Title);
            Assert.AreSame(ruleSet.Rules[0], ruleSet.FindRule("8c4f0e70-8b1d-4a1e-9b1f-2f5e6d7c8a9b"));
        }

        [TestMethod]
        public void InvalidYamlDocumentGivesOneErrorWithPosition()
        {
            var yaml = @"title: Base
id: r1
detection:
  condition: selection
---
title: [broken
";
            var ruleSet = Parse(yaml);

            Assert.AreEqual(1, ruleSet.Errors.Count);
            StringAssert.StartsWith(ruleSet.Errors[0], "test.yaml: ");
            StringAssert.Contains(ruleSet.Errors[0], "Line:");
            Assert.AreEqual(1, ruleSet.Rules.Count);
        }

        [TestMethod]
        public void UnknownExtensionKeysAreIgnored()
        {
            var yaml = @"
title: With Extensions
id: r1
x-custom: value
detection:
  condition: selection
---
title: Correlation With Extensions
correlation:
  type: temporal
  rules: [r1]
  timespan: 5m
  x-info: value
";
            var ruleSet = Parse(yaml);

            Assert.AreEqual(0, ruleSet.Errors.Count);
            Assert.AreEqual(1, ruleSet.Rules.Count);
            Assert.AreEqual(1, ruleSet.CorrelationRules.Count);
        }

        [TestMethod]
        public void DefectiveRulesAreDroppedAndValidRulesAreKept()
        {
            var yaml = BaseRuleYaml + @"
---
title: Defective
correlation:
  type: no_such_type
  rules: [unknown]
---
title: Valid Correlation
correlation:
  type: temporal
  rules: [login_brute_force]
  timespan: 5m
";
            var ruleSet = Parse(yaml);

            Assert.AreEqual(1, ruleSet.Errors.Count);
            Assert.AreEqual(1, ruleSet.Rules.Count);
            Assert.AreEqual("Login Brute Force", ruleSet.Rules[0].Title);
            Assert.AreEqual(1, ruleSet.CorrelationRules.Count);
            Assert.AreEqual("Valid Correlation", ruleSet.CorrelationRules[0].Title);
        }

        private static SigmaRuleSet Parse(string yaml)
        {
            return SigmaRuleParser.Parse(new StringReader(yaml), "test.yaml");
        }
    }
}
