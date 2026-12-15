using System;
using System.Collections.Generic;
using System.Linq;

namespace LogGrokCore.Correlator.Sigma
{
    /// <summary>
    /// The parsed content of a Sigma rule source: base rules, correlation rules, and defect lines.
    /// </summary>
    public sealed class SigmaRuleSet
    {
        public SigmaRuleSet(
            IReadOnlyList<SigmaRule> rules,
            IReadOnlyList<SigmaCorrelationRule> correlationRules,
            IReadOnlyList<string> errors)
        {
            Rules = rules;
            CorrelationRules = correlationRules;
            Errors = errors;
        }

        public IReadOnlyList<SigmaRule> Rules { get; }

        public IReadOnlyList<SigmaCorrelationRule> CorrelationRules { get; }

        /// <summary>One line per defect with the source name, the title of the rule, and the message.</summary>
        public IReadOnlyList<string> Errors { get; }

        /// <summary>Finds a base rule by its id or by its name. Returns null when no rule matches.</summary>
        public SigmaRule? FindRule(string idOrName)
        {
            var byId = Rules.FirstOrDefault(rule => rule.Id == idOrName);
            if (byId != null)
            {
                return byId;
            }

            return Rules.FirstOrDefault(rule => rule.Name == idOrName);
        }

        /// <summary>
        /// Gives a new rule set with the base rules and the errors of this set and without
        /// the correlation rules whose key is in the collection. A rule with an empty key stays.
        /// </summary>
        public SigmaRuleSet Excluding(IReadOnlyCollection<string> disabledKeys)
        {
            var disabledKeySet = new HashSet<string>(disabledKeys, StringComparer.Ordinal);
            var keptCorrelationRules = CorrelationRules
                .Where(rule => rule.Key.Length == 0 || !disabledKeySet.Contains(rule.Key))
                .ToList();
            return new SigmaRuleSet(Rules, keptCorrelationRules, Errors);
        }
    }

    /// <summary>A Sigma base rule that selects events.</summary>
    public sealed class SigmaRule
    {
        public SigmaRule(
            string? id,
            string? name,
            string? title,
            string? level,
            string? status,
            SigmaDetection detection)
        {
            Id = id;
            Name = name;
            Title = title;
            Level = level;
            Status = status;
            Detection = detection;
        }

        public string? Id { get; }

        public string? Name { get; }

        public string? Title { get; }

        public string? Level { get; }

        public string? Status { get; }

        public SigmaDetection Detection { get; }
    }

    /// <summary>The detection block of a base rule.</summary>
    public sealed class SigmaDetection
    {
        public SigmaDetection(
            IReadOnlyList<string> keywords,
            IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>> selections,
            string? condition)
        {
            Keywords = keywords;
            Selections = selections;
            Condition = condition;
        }

        public IReadOnlyList<string> Keywords { get; }

        /// <summary>The name of a selection, then the key of a field with its modifiers, then the values.</summary>
        public IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>> Selections { get; }

        public string? Condition { get; }
    }

    /// <summary>The type of a Sigma correlation rule (Sigma specification v2.1.0).</summary>
    public enum SigmaCorrelationType
    {
        EventCount,
        ValueCount,
        Temporal,
        TemporalOrdered
    }

    /// <summary>A Sigma correlation rule that correlates other rules.</summary>
    public sealed class SigmaCorrelationRule
    {
        public SigmaCorrelationRule(
            string? id,
            string? name,
            string? title,
            string? level,
            SigmaCorrelationType type,
            IReadOnlyList<string> rules,
            IReadOnlyList<string> groupBy,
            TimeSpan? timespan,
            string? conditionOperator,
            int? conditionCount,
            string? field,
            IReadOnlyList<string> resetRules)
        {
            Id = id;
            Name = name;
            Title = title;
            Level = level;
            Type = type;
            Rules = rules;
            GroupBy = groupBy;
            Timespan = timespan;
            ConditionOperator = conditionOperator;
            ConditionCount = conditionCount;
            Field = field;
            ResetRules = resetRules;
        }

        public string? Id { get; }

        public string? Name { get; }

        public string? Title { get; }

        /// <summary>The id, else the name, else the title, else an empty string.</summary>
        public string Key => Id ?? Name ?? Title ?? string.Empty;

        public string? Level { get; }

        public SigmaCorrelationType Type { get; }

        /// <summary>The references to the base rules and correlation rules that this rule correlates.</summary>
        public IReadOnlyList<string> Rules { get; }

        public IReadOnlyList<string> GroupBy { get; }

        public TimeSpan? Timespan { get; }

        public string? ConditionOperator { get; }

        public int? ConditionCount { get; }

        public string? Field { get; }

        public IReadOnlyList<string> ResetRules { get; }
    }
}
