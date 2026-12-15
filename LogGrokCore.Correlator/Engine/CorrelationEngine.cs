using System;
using System.Collections.Generic;

namespace LogGrokCore.Correlator.Engine
{
    /// <summary>
    /// Runs correlation rules on an ordered stream of events.
    /// The engine keeps one state for each rule and for each group key.
    /// The group key is the values of the GroupBy fields in their order, joined with '|'.
    /// A rule without GroupBy has one group.
    /// </summary>
    public sealed class CorrelationEngine
    {
        private readonly IReadOnlyList<CorrelationRule> _rules;
        private readonly Dictionary<(string RuleId, string GroupKey), State> _states = new();

        public CorrelationEngine(IReadOnlyList<CorrelationRule> rules)
        {
            _rules = rules ?? throw new ArgumentNullException(nameof(rules));
        }

        /// <summary>
        /// Processes one event and returns the alerts that this event completes.
        /// </summary>
        public IReadOnlyList<Alert> Process(LogEvent logEvent)
        {
            if (logEvent == null)
                throw new ArgumentNullException(nameof(logEvent));

            var alerts = new List<Alert>();
            foreach (var rule in _rules)
            {
                var groupKey = JoinFieldValues(rule.GroupBy, logEvent);
                var key = (rule.Id, groupKey);
                _states.TryGetValue(key, out var state);
                state = rule.Type switch
                {
                    CorrelationType.EventCount => ProcessCount(rule, logEvent, groupKey, state, alerts, countDistinctValues: false),
                    CorrelationType.ValueCount => ProcessCount(rule, logEvent, groupKey, state, alerts, countDistinctValues: true),
                    CorrelationType.Temporal => ProcessTemporal(rule, logEvent, groupKey, state, alerts),
                    CorrelationType.TemporalOrdered => ProcessTemporalOrdered(rule, logEvent, groupKey, state, alerts),
                    _ => state,
                };
                if (state != null && state.Lines.Count > 0)
                    _states[key] = state;
                else
                    _states.Remove(key);
            }
            return alerts;
        }

        private State? ProcessTemporalOrdered(CorrelationRule rule, LogEvent logEvent, string groupKey, State? state, List<Alert> alerts)
        {
            if (rule.Rules.Count == 0)
                return null;

            // (1) A pending chain that is older than the timespan ends.
            if (state != null && IsExpired(rule, state, logEvent))
                state = null;

            if (state != null)
            {
                // (2) An event that matches the next rule adds its line.
                if (Contains(logEvent.MatchedRules, rule.Rules[state.NextIndex]))
                {
                    state.Lines.Add(logEvent.LineNumber);
                    state.NextIndex++;
                    return FinishOrKeep(rule, groupKey, state, state.NextIndex == rule.Rules.Count, alerts, logEvent.Ticks);
                }
                // (3) An event that matches a reset rule ends the chain.
                return MatchesAny(logEvent, rule.ResetRules) ? null : state;
            }

            if (!Contains(logEvent.MatchedRules, rule.Rules[0]))
                return null;
            var started = new State { StartTicks = logEvent.Ticks, NextIndex = 1 };
            started.Lines.Add(logEvent.LineNumber);
            return FinishOrKeep(rule, groupKey, started, rule.Rules.Count == 1, alerts, logEvent.Ticks);
        }

        private State? ProcessTemporal(CorrelationRule rule, LogEvent logEvent, string groupKey, State? state, List<Alert> alerts)
        {
            if (rule.Rules.Count == 0)
                return null;

            // (1) A pending state that is older than the timespan ends.
            if (state != null && IsExpired(rule, state, logEvent))
                state = null;

            if (state != null)
            {
                // (2) An event that matches one more rule adds its line.
                var nextRuleId = FindUnmatchedRule(rule, logEvent, state);
                if (nextRuleId != null)
                {
                    state.MatchedRuleIds.Add(nextRuleId);
                    state.Lines.Add(logEvent.LineNumber);
                    return FinishOrKeep(rule, groupKey, state, state.MatchedRuleIds.Count == rule.Rules.Count, alerts, logEvent.Ticks);
                }
                // (3) An event that matches a reset rule ends the state.
                return MatchesAny(logEvent, rule.ResetRules) ? null : state;
            }

            var firstRuleId = FindMatchedRule(rule, logEvent);
            if (firstRuleId == null)
                return null;
            var started = new State { StartTicks = logEvent.Ticks };
            started.Lines.Add(logEvent.LineNumber);
            started.MatchedRuleIds.Add(firstRuleId);
            return FinishOrKeep(rule, groupKey, started, rule.Rules.Count == 1, alerts, logEvent.Ticks);
        }

        private State? ProcessCount(CorrelationRule rule, LogEvent logEvent, string groupKey, State? state, List<Alert> alerts, bool countDistinctValues)
        {
            // (1) A state that is older than the timespan starts again.
            if (state != null && IsExpired(rule, state, logEvent))
                state = null;
            if (state == null)
                state = new State { StartTicks = logEvent.Ticks };

            // (2) A rule of a count type ignores its reset rules.
            if (!MatchesAny(logEvent, rule.Rules))
                return state;

            state.Lines.Add(logEvent.LineNumber);
            if (countDistinctValues)
                state.Values.Add(JoinFieldValues(rule.Field, logEvent));

            var count = countDistinctValues ? state.Values.Count : state.Lines.Count;
            if (!IsConditionMet(rule, count))
                return state;

            // (3) The alert fires and the state starts again.
            alerts.Add(CreateAlert(rule, groupKey, state, logEvent.Ticks));
            return null;
        }

        private static State? FinishOrKeep(CorrelationRule rule, string groupKey, State state, bool complete, List<Alert> alerts, long endTicks)
        {
            if (!complete)
                return state;
            alerts.Add(CreateAlert(rule, groupKey, state, endTicks));
            return null;
        }

        private static bool IsExpired(CorrelationRule rule, State state, LogEvent logEvent)
        {
            return rule.Timespan is TimeSpan timespan
                && logEvent.Ticks - state.StartTicks > timespan.Ticks;
        }

        private static bool IsConditionMet(CorrelationRule rule, int count)
        {
            if (rule.ConditionCount is not int conditionCount)
                return false;
            var conditionOperator = rule.ConditionOperator?.Trim().ToLowerInvariant();
            return conditionOperator switch
            {
                "gt" or null => count > conditionCount,
                "gte" => count >= conditionCount,
                "lt" => count < conditionCount,
                "lte" => count <= conditionCount,
                "eq" => count == conditionCount,
                "neq" => count != conditionCount,
                _ => false,
            };
        }

        private static bool Contains(IReadOnlyList<string> values, string value)
        {
            for (var i = 0; i < values.Count; i++)
            {
                if (string.Equals(values[i], value, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        private static bool MatchesAny(LogEvent logEvent, IReadOnlyList<string> ruleIds)
        {
            for (var i = 0; i < ruleIds.Count; i++)
            {
                if (Contains(logEvent.MatchedRules, ruleIds[i]))
                    return true;
            }
            return false;
        }

        private static string? FindUnmatchedRule(CorrelationRule rule, LogEvent logEvent, State state)
        {
            foreach (var ruleId in rule.Rules)
            {
                if (!state.MatchedRuleIds.Contains(ruleId) && Contains(logEvent.MatchedRules, ruleId))
                    return ruleId;
            }
            return null;
        }

        private static string? FindMatchedRule(CorrelationRule rule, LogEvent logEvent)
        {
            foreach (var ruleId in rule.Rules)
            {
                if (Contains(logEvent.MatchedRules, ruleId))
                    return ruleId;
            }
            return null;
        }

        private static string JoinFieldValues(IReadOnlyList<string>? fieldNames, LogEvent logEvent)
        {
            if (fieldNames == null || fieldNames.Count == 0)
                return string.Empty;
            var values = new string[fieldNames.Count];
            for (var i = 0; i < fieldNames.Count; i++)
            {
                values[i] = logEvent.Fields.TryGetValue(fieldNames[i], out var value) ? value : string.Empty;
            }
            return string.Join("|", values);
        }

        private static Alert CreateAlert(CorrelationRule rule, string groupKey, State state, long endTicks)
        {
            return new Alert(rule.Id, rule.Title, rule.Level, groupKey, state.Lines.ToArray(), state.StartTicks, endTicks);
        }

        private sealed class State
        {
            public long StartTicks { get; init; }

            public int NextIndex { get; set; }

            public List<int> Lines { get; } = new();

            public HashSet<string> MatchedRuleIds { get; } = new(StringComparer.Ordinal);

            public HashSet<string> Values { get; } = new(StringComparer.Ordinal);
        }
    }
}
