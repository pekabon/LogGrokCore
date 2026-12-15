using System;
using System.Collections.Generic;
using LogGrokCore.Correlator.Detection;
using LogGrokCore.Correlator.Engine;
using LogGrokCore.Correlator.Sigma;

namespace LogGrokCore.Correlator
{
    /// <summary>
    /// Compiles a rule set against the field names of a log format.
    /// A rule whose fields do not fit the format is not compiled and gives an error line.
    /// </summary>
    public static class SigmaRuleCompiler
    {
        private const string TimeFieldName = "time";

        public static CompiledRuleSet Compile(SigmaRuleSet ruleSet, IReadOnlyList<string> fieldNames)
        {
            if (ruleSet == null)
                throw new ArgumentNullException(nameof(ruleSet));
            if (fieldNames == null)
                throw new ArgumentNullException(nameof(fieldNames));

            var errors = new List<string>();
            var matchers = new List<CompiledMatcher>();
            // The engine compares the keys ordinal, so a reference by id or by name
            // must translate to the key of the referenced rule.
            var keyMap = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var rule in ruleSet.Rules)
            {
                CompileBaseRule(rule, fieldNames, matchers, errors, keyMap);
            }

            var correlationRules = new List<CorrelationRule>();
            foreach (var rule in ruleSet.CorrelationRules)
            {
                CompileCorrelationRule(rule, fieldNames, keyMap, correlationRules, errors);
            }

            return new CompiledRuleSet(matchers, correlationRules, errors);
        }

        private static void CompileBaseRule(
            SigmaRule rule,
            IReadOnlyList<string> fieldNames,
            List<CompiledMatcher> matchers,
            List<string> errors,
            IDictionary<string, string> keyMap)
        {
            var title = rule.Title ?? rule.Id ?? string.Empty;
            if (rule.Detection == null)
            {
                errors.Add($"{title}: The base rule has no detection.");
                return;
            }

            var detection = rule.Detection;
            var selections = new List<Selection>();
            var isCompilable = true;
            foreach (var selectionPair in detection.Selections)
            {
                var conditions = new List<FieldCondition>();
                foreach (var fieldPair in selectionPair.Value)
                {
                    var (fieldName, kind) = SplitFieldKey(fieldPair.Key);
                    if (kind == null)
                    {
                        errors.Add($"{title}: The field '{fieldPair.Key}' has an unknown modifier.");
                        isCompilable = false;
                        continue;
                    }

                    if (!ContainsField(fieldNames, fieldName))
                    {
                        errors.Add($"{title}: The field '{fieldName}' is not a field of the log.");
                        isCompilable = false;
                        continue;
                    }

                    conditions.Add(new FieldCondition(fieldName, kind.Value, fieldPair.Value));
                }

                selections.Add(new Selection(selectionPair.Key, conditions));
            }

            if (!isCompilable)
                return;

            var key = rule.Id ?? rule.Name ?? title;
            matchers.Add(new CompiledMatcher(
                key,
                LineMatcher.Create(detection.Keywords, selections, detection.Condition),
                UsesSelections: detection.Selections.Count > 0));
            AddKeys(keyMap, rule.Id, rule.Name, key);
        }

        private static void CompileCorrelationRule(
            SigmaCorrelationRule rule,
            IReadOnlyList<string> fieldNames,
            Dictionary<string, string> keyMap,
            List<CorrelationRule> correlationRules,
            List<string> errors)
        {
            var title = rule.Title ?? rule.Id ?? string.Empty;
            var isCompilable = true;
            foreach (var field in rule.GroupBy)
            {
                if (!ContainsField(fieldNames, field))
                {
                    errors.Add($"{title}: The group-by field '{field}' is not a field of the log.");
                    isCompilable = false;
                }
            }

            var countField = rule.Field;
            if (countField != null && !ContainsField(fieldNames, countField))
            {
                errors.Add($"{title}: The field '{countField}' is not a field of the log.");
                isCompilable = false;
            }

            if (rule.Timespan != null && !ContainsField(fieldNames, TimeFieldName))
            {
                errors.Add($"{title}: The rule has a timespan but the format of the log has no '{TimeFieldName}' field.");
                isCompilable = false;
            }

            var (rules, rulesAreResolved) = ResolveReferences(rule.Rules, keyMap, title, errors);
            var (resetRules, resetRulesAreResolved) = ResolveReferences(rule.ResetRules, keyMap, title, errors);
            if (!isCompilable || !rulesAreResolved || !resetRulesAreResolved)
                return;

            var key = rule.Key;
            correlationRules.Add(
                new CorrelationRule(
                    key,
                    rule.Title ?? string.Empty,
                    rule.Level ?? string.Empty,
                    ToCorrelationType(rule.Type),
                    rules,
                    rule.GroupBy,
                    rule.Timespan,
                    rule.ConditionOperator,
                    rule.ConditionCount,
                    countField != null ? new[] { countField } : null,
                    resetRules));
            AddKeys(keyMap, rule.Id, rule.Name, key);
        }

        // Each reference translates to the key of the referenced rule; a reference
        // that no compiled rule defines is a defect of the correlation rule.
        private static (IReadOnlyList<string> References, bool IsCompilable) ResolveReferences(
            IReadOnlyList<string> references,
            IReadOnlyDictionary<string, string> keyMap,
            string title,
            List<string> errors)
        {
            var resolved = new List<string>(references.Count);
            var isCompilable = true;
            foreach (var reference in references)
            {
                if (keyMap.TryGetValue(reference, out var key))
                {
                    resolved.Add(key);
                }
                else
                {
                    errors.Add($"{title}: Unknown rule reference '{reference}'.");
                    isCompilable = false;
                }
            }

            return (resolved, isCompilable);
        }

        private static void AddKeys(
            IDictionary<string, string> keyMap, string? id, string? name, string key)
        {
            if (id != null)
                keyMap[id] = key;
            if (name != null)
                keyMap[name] = key;
        }

        // The key of a field splits at '|' into the name and the modifiers.
        private static (string Name, FieldMatchKind? Kind) SplitFieldKey(string fieldKey)
        {
            var modifierStart = fieldKey.IndexOf('|');
            if (modifierStart < 0)
                return (fieldKey, FieldMatchKind.Equals);

            var name = fieldKey.Substring(0, modifierStart);
            FieldMatchKind? kind = FieldMatchKind.Equals;
            foreach (var modifier in fieldKey.Substring(modifierStart + 1).Split('|'))
            {
                var modifierKind = ToMatchKind(modifier);
                if (modifierKind == null)
                    return (name, null);
                kind = modifierKind;
            }

            return (name, kind);
        }

        private static FieldMatchKind? ToMatchKind(string modifier) => modifier switch
        {
            "contains" => FieldMatchKind.Contains,
            "startswith" => FieldMatchKind.StartsWith,
            "endswith" => FieldMatchKind.EndsWith,
            "re" => FieldMatchKind.Regex,
            _ => null,
        };

        private static CorrelationType ToCorrelationType(SigmaCorrelationType type) => type switch
        {
            SigmaCorrelationType.EventCount => CorrelationType.EventCount,
            SigmaCorrelationType.ValueCount => CorrelationType.ValueCount,
            SigmaCorrelationType.Temporal => CorrelationType.Temporal,
            SigmaCorrelationType.TemporalOrdered => CorrelationType.TemporalOrdered,
            _ => CorrelationType.EventCount,
        };

        private static bool ContainsField(IReadOnlyList<string> fieldNames, string fieldName)
        {
            foreach (var name in fieldNames)
            {
                if (string.Equals(name, fieldName, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }
    }

    /// <summary>The key of a base rule and its line matcher. UsesSelections tells whether the matcher reads fields.</summary>
    public sealed record CompiledMatcher(string Key, LineMatcher Matcher, bool UsesSelections);

    /// <summary>The compiled content of a rule set: the matchers of the base rules, the rules of the engine, and the defect lines.</summary>
    public sealed class CompiledRuleSet
    {
        public CompiledRuleSet(
            IReadOnlyList<CompiledMatcher> matchers,
            IReadOnlyList<CorrelationRule> correlationRules,
            IReadOnlyList<string> errors)
        {
            Matchers = matchers;
            CorrelationRules = correlationRules;
            Errors = errors;
        }

        public IReadOnlyList<CompiledMatcher> Matchers { get; }

        public IReadOnlyList<CorrelationRule> CorrelationRules { get; }

        /// <summary>One line per defect with the title of the rule and the message.</summary>
        public IReadOnlyList<string> Errors { get; }
    }
}
