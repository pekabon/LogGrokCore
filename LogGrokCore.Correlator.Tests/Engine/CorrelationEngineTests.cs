using System;
using System.Collections.Generic;
using System.Linq;
using LogGrokCore.Correlator.Engine;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Correlator.Tests
{
    [TestClass]
    public class CorrelationEngineTests
    {
        private static long T(int seconds)
        {
            return TimeSpan.FromSeconds(seconds).Ticks;
        }

        private static LogEvent Line(int lineNumber, long ticks, string[] matchedRules, params (string Name, string Value)[] fields)
        {
            var dictionary = new Dictionary<string, string>();
            foreach (var (name, value) in fields)
                dictionary[name] = value;
            return new LogEvent(lineNumber, ticks, matchedRules, dictionary);
        }

        private static void AssertLines(Alert alert, params int[] expected)
        {
            CollectionAssert.AreEqual(expected, alert.Lines.ToArray());
        }

        [TestMethod]
        public void EventCountAlertsWhenCountIsAboveConditionThenRestarts()
        {
            var rule = new CorrelationRule("r1", "Three failures", "high", CorrelationType.EventCount,
                new[] { "A" }, Array.Empty<string>(), null, "gt", 2, null, Array.Empty<string>());
            var engine = new CorrelationEngine(new[] { rule });

            Assert.AreEqual(0, engine.Process(Line(1, T(0), new[] { "A" })).Count);
            Assert.AreEqual(0, engine.Process(Line(2, T(1), new[] { "A" })).Count);

            var alerts = engine.Process(Line(3, T(2), new[] { "A" }));
            Assert.AreEqual(1, alerts.Count);
            Assert.AreEqual("r1", alerts[0].RuleId);
            Assert.AreEqual("Three failures", alerts[0].Title);
            Assert.AreEqual("high", alerts[0].Level);
            Assert.AreEqual(string.Empty, alerts[0].GroupKey);
            AssertLines(alerts[0], 1, 2, 3);
            Assert.AreEqual(T(0), alerts[0].StartTicks);
            Assert.AreEqual(T(2), alerts[0].EndTicks);

            Assert.AreEqual(0, engine.Process(Line(4, T(3), new[] { "A" })).Count);
        }

        [TestMethod]
        public void EventCountWithoutTimespanIgnoresTime()
        {
            var rule = new CorrelationRule("r1", "t", "high", CorrelationType.EventCount,
                new[] { "A" }, Array.Empty<string>(), null, "gt", 1, null, Array.Empty<string>());
            var engine = new CorrelationEngine(new[] { rule });

            Assert.AreEqual(0, engine.Process(Line(1, T(0), new[] { "A" })).Count);
            var alerts = engine.Process(Line(2, T(600), new[] { "A" }));
            Assert.AreEqual(1, alerts.Count);
            AssertLines(alerts[0], 1, 2);
        }

        [TestMethod]
        public void EventCountStateRestartsWhenOlderThanTimespan()
        {
            var rule = new CorrelationRule("r1", "t", "high", CorrelationType.EventCount,
                new[] { "A" }, Array.Empty<string>(), TimeSpan.FromSeconds(60), "gt", 1, null, Array.Empty<string>());
            var engine = new CorrelationEngine(new[] { rule });

            Assert.AreEqual(0, engine.Process(Line(1, T(0), new[] { "A" })).Count);
            Assert.AreEqual(0, engine.Process(Line(2, T(120), new[] { "A" })).Count);

            var alerts = engine.Process(Line(3, T(121), new[] { "A" }));
            Assert.AreEqual(1, alerts.Count);
            AssertLines(alerts[0], 2, 3);
            Assert.AreEqual(T(120), alerts[0].StartTicks);
        }

        [TestMethod]
        public void ValueCountCountsDistinctValuesOnly()
        {
            var rule = new CorrelationRule("r1", "t", "high", CorrelationType.ValueCount,
                new[] { "A" }, Array.Empty<string>(), null, "gte", 2, new[] { "user" }, Array.Empty<string>());
            var engine = new CorrelationEngine(new[] { rule });

            Assert.AreEqual(0, engine.Process(Line(1, T(0), new[] { "A" }, ("user", "alice"))).Count);
            Assert.AreEqual(0, engine.Process(Line(2, T(1), new[] { "A" }, ("user", "alice"))).Count);

            var alerts = engine.Process(Line(3, T(2), new[] { "A" }, ("user", "bob")));
            Assert.AreEqual(1, alerts.Count);
            AssertLines(alerts[0], 1, 2, 3);
        }

        [TestMethod]
        public void TemporalOrderedAlertsOnlyOnOrderedSequence()
        {
            var rule = new CorrelationRule("r1", "t", "high", CorrelationType.TemporalOrdered,
                new[] { "A", "B", "C" }, Array.Empty<string>(), null, null, null, null, Array.Empty<string>());
            var engine = new CorrelationEngine(new[] { rule });

            Assert.AreEqual(0, engine.Process(Line(1, T(0), new[] { "A" })).Count);
            Assert.AreEqual(0, engine.Process(Line(2, T(1), new[] { "C" })).Count);
            Assert.AreEqual(0, engine.Process(Line(3, T(2), new[] { "B" })).Count);

            var alerts = engine.Process(Line(4, T(3), new[] { "C" }));
            Assert.AreEqual(1, alerts.Count);
            AssertLines(alerts[0], 1, 3, 4);
        }

        [TestMethod]
        public void TemporalOrderedChainEndsAfterTimespan()
        {
            var rule = new CorrelationRule("r1", "t", "high", CorrelationType.TemporalOrdered,
                new[] { "A", "B" }, Array.Empty<string>(), TimeSpan.FromSeconds(60), null, null, null, Array.Empty<string>());
            var engine = new CorrelationEngine(new[] { rule });

            Assert.AreEqual(0, engine.Process(Line(1, T(0), new[] { "A" })).Count);
            Assert.AreEqual(0, engine.Process(Line(2, T(120), new[] { "B" })).Count);
            Assert.AreEqual(0, engine.Process(Line(3, T(121), new[] { "B" })).Count);
        }

        [TestMethod]
        public void TemporalOrderedResetRuleEndsPendingChain()
        {
            var rule = new CorrelationRule("r1", "t", "high", CorrelationType.TemporalOrdered,
                new[] { "A", "B" }, Array.Empty<string>(), null, null, null, null, new[] { "X" });
            var engine = new CorrelationEngine(new[] { rule });

            Assert.AreEqual(0, engine.Process(Line(1, T(0), new[] { "A" })).Count);
            Assert.AreEqual(0, engine.Process(Line(2, T(1), new[] { "X" })).Count);
            Assert.AreEqual(0, engine.Process(Line(3, T(2), new[] { "B" })).Count);

            Assert.AreEqual(0, engine.Process(Line(4, T(3), new[] { "A" })).Count);
            var alerts = engine.Process(Line(5, T(4), new[] { "B" }));
            Assert.AreEqual(1, alerts.Count);
            AssertLines(alerts[0], 4, 5);
        }

        [TestMethod]
        public void ResetEventWithoutPendingStateDoesNothing()
        {
            var rule = new CorrelationRule("r1", "t", "high", CorrelationType.TemporalOrdered,
                new[] { "A", "B" }, Array.Empty<string>(), null, null, null, null, new[] { "X" });
            var engine = new CorrelationEngine(new[] { rule });

            Assert.AreEqual(0, engine.Process(Line(1, T(0), new[] { "X" })).Count);
            Assert.AreEqual(0, engine.Process(Line(2, T(1), new[] { "A" })).Count);

            var alerts = engine.Process(Line(3, T(2), new[] { "B" }));
            Assert.AreEqual(1, alerts.Count);
            AssertLines(alerts[0], 2, 3);
        }

        [TestMethod]
        public void TemporalAlertsWhenAllRulesMatchInAnyOrder()
        {
            var rule = new CorrelationRule("r1", "t", "high", CorrelationType.Temporal,
                new[] { "A", "B" }, Array.Empty<string>(), null, null, null, null, Array.Empty<string>());
            var engine = new CorrelationEngine(new[] { rule });

            Assert.AreEqual(0, engine.Process(Line(1, T(0), new[] { "B" })).Count);
            Assert.AreEqual(0, engine.Process(Line(2, T(1), new[] { "B" })).Count);

            var alerts = engine.Process(Line(3, T(2), new[] { "A" }));
            Assert.AreEqual(1, alerts.Count);
            AssertLines(alerts[0], 1, 3);
        }

        [TestMethod]
        public void TemporalStateEndsAfterTimespan()
        {
            var rule = new CorrelationRule("r1", "t", "high", CorrelationType.Temporal,
                new[] { "A", "B" }, Array.Empty<string>(), TimeSpan.FromSeconds(60), null, null, null, Array.Empty<string>());
            var engine = new CorrelationEngine(new[] { rule });

            Assert.AreEqual(0, engine.Process(Line(1, T(0), new[] { "A" })).Count);
            Assert.AreEqual(0, engine.Process(Line(2, T(120), new[] { "B" })).Count);

            var alerts = engine.Process(Line(3, T(130), new[] { "A" }));
            Assert.AreEqual(1, alerts.Count);
            AssertLines(alerts[0], 2, 3);
            Assert.AreEqual(T(120), alerts[0].StartTicks);
        }

        [TestMethod]
        public void GroupsDoNotMix()
        {
            var rule = new CorrelationRule("r1", "t", "high", CorrelationType.EventCount,
                new[] { "A" }, new[] { "user" }, null, "gte", 2, null, Array.Empty<string>());
            var engine = new CorrelationEngine(new[] { rule });

            Assert.AreEqual(0, engine.Process(Line(1, T(0), new[] { "A" }, ("user", "alice"))).Count);
            Assert.AreEqual(0, engine.Process(Line(2, T(1), new[] { "A" }, ("user", "bob"))).Count);

            var alerts = engine.Process(Line(3, T(2), new[] { "A" }, ("user", "alice")));
            Assert.AreEqual(1, alerts.Count);
            Assert.AreEqual("alice", alerts[0].GroupKey);
            AssertLines(alerts[0], 1, 3);
        }

        [TestMethod]
        public void FieldNamesCompareWithoutRegardForCase()
        {
            var rule = new CorrelationRule("r1", "t", "high", CorrelationType.EventCount,
                new[] { "A" }, new[] { "User" }, null, "gte", 2, null, Array.Empty<string>());
            var engine = new CorrelationEngine(new[] { rule });

            Assert.AreEqual(0, engine.Process(Line(1, T(0), new[] { "A" }, ("user", "alice"))).Count);

            var alerts = engine.Process(Line(2, T(1), new[] { "A" }, ("USER", "alice")));
            Assert.AreEqual(1, alerts.Count);
            Assert.AreEqual("alice", alerts[0].GroupKey);
            AssertLines(alerts[0], 1, 2);
        }

        [DataTestMethod]
        [DataRow("gt", 3)]
        [DataRow("gte", 2)]
        [DataRow("eq", 2)]
        public void CountConditionOperatorFiresAtExpectedEvent(string conditionOperator, int expectedLineCount)
        {
            var rule = new CorrelationRule("r1", "t", "high", CorrelationType.EventCount,
                new[] { "A" }, Array.Empty<string>(), null, conditionOperator, 2, null, Array.Empty<string>());
            var engine = new CorrelationEngine(new[] { rule });

            Assert.AreEqual(0, engine.Process(Line(1, T(0), new[] { "A" })).Count);
            var alerts = engine.Process(Line(2, T(1), new[] { "A" }));
            if (expectedLineCount == 3)
            {
                Assert.AreEqual(0, alerts.Count);
                alerts = engine.Process(Line(3, T(2), new[] { "A" }));
            }

            Assert.AreEqual(1, alerts.Count);
            Assert.AreEqual(expectedLineCount, alerts[0].Lines.Count);
        }

        [TestMethod]
        public void LessThanOperatorAlertsWhileCountStaysBelowCondition()
        {
            var rule = new CorrelationRule("r1", "t", "high", CorrelationType.EventCount,
                new[] { "A" }, Array.Empty<string>(), null, "lt", 2, null, Array.Empty<string>());
            var engine = new CorrelationEngine(new[] { rule });

            Assert.AreEqual(1, engine.Process(Line(1, T(0), new[] { "A" })).Count);
            Assert.AreEqual(1, engine.Process(Line(2, T(1), new[] { "A" })).Count);
            Assert.AreEqual(1, engine.Process(Line(3, T(2), new[] { "A" })).Count);
        }

        [TestMethod]
        public void LessThanOperatorDoesNotAlertAtCountEqualToCondition()
        {
            var rule = new CorrelationRule("r1", "t", "high", CorrelationType.EventCount,
                new[] { "A" }, Array.Empty<string>(), null, "lt", 1, null, Array.Empty<string>());
            var engine = new CorrelationEngine(new[] { rule });

            Assert.AreEqual(0, engine.Process(Line(1, T(0), new[] { "A" })).Count);
            Assert.AreEqual(0, engine.Process(Line(2, T(1), new[] { "A" })).Count);
            Assert.AreEqual(0, engine.Process(Line(3, T(2), new[] { "A" })).Count);
        }

        [TestMethod]
        public void LessThanOrEqualOperatorAlertsAtCountEqualToCondition()
        {
            var rule = new CorrelationRule("r1", "t", "high", CorrelationType.EventCount,
                new[] { "A" }, Array.Empty<string>(), null, "lte", 1, null, Array.Empty<string>());
            var engine = new CorrelationEngine(new[] { rule });

            Assert.AreEqual(1, engine.Process(Line(1, T(0), new[] { "A" })).Count);
            Assert.AreEqual(1, engine.Process(Line(2, T(1), new[] { "A" })).Count);
            Assert.AreEqual(1, engine.Process(Line(3, T(2), new[] { "A" })).Count);
        }

        [TestMethod]
        public void NotEqualOperatorAlertsWhenCountDiffersFromCondition()
        {
            var rule = new CorrelationRule("r1", "t", "high", CorrelationType.EventCount,
                new[] { "A" }, Array.Empty<string>(), null, "neq", 1, null, Array.Empty<string>());
            var engine = new CorrelationEngine(new[] { rule });

            Assert.AreEqual(0, engine.Process(Line(1, T(0), new[] { "A" })).Count);

            var alerts = engine.Process(Line(2, T(1), new[] { "A" }));
            Assert.AreEqual(1, alerts.Count);
            AssertLines(alerts[0], 1, 2);

            Assert.AreEqual(0, engine.Process(Line(3, T(2), new[] { "A" })).Count);
        }

        [TestMethod]
        public void NullOperatorMeansGreaterThan()
        {
            var rule = new CorrelationRule("r1", "t", "high", CorrelationType.EventCount,
                new[] { "A" }, Array.Empty<string>(), null, null, 2, null, Array.Empty<string>());
            var engine = new CorrelationEngine(new[] { rule });

            Assert.AreEqual(0, engine.Process(Line(1, T(0), new[] { "A" })).Count);
            Assert.AreEqual(0, engine.Process(Line(2, T(1), new[] { "A" })).Count);

            var alerts = engine.Process(Line(3, T(2), new[] { "A" }));
            Assert.AreEqual(1, alerts.Count);
            AssertLines(alerts[0], 1, 2, 3);
        }

        [TestMethod]
        public void CountTypeIgnoresResetRules()
        {
            var rule = new CorrelationRule("r1", "t", "high", CorrelationType.EventCount,
                new[] { "A" }, Array.Empty<string>(), null, "gte", 2, null, new[] { "X" });
            var engine = new CorrelationEngine(new[] { rule });

            Assert.AreEqual(0, engine.Process(Line(1, T(0), new[] { "A" })).Count);
            Assert.AreEqual(0, engine.Process(Line(2, T(1), new[] { "X" })).Count);

            var alerts = engine.Process(Line(3, T(2), new[] { "A" }));
            Assert.AreEqual(1, alerts.Count);
            AssertLines(alerts[0], 1, 3);
        }
    }
}
