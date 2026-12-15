using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace LogGrokCore.Correlator.Sigma
{
    /// <summary>
    /// Parses a stream of YAML documents with Sigma rules (a subset of the Sigma specification v2.1.0).
    /// </summary>
    public static class SigmaRuleParser
    {
        private const string ResetRulesKey = "x-reset-rules";

        private static readonly Dictionary<string, SigmaCorrelationType> CorrelationTypes =
            new(StringComparer.Ordinal)
            {
                ["event_count"] = SigmaCorrelationType.EventCount,
                ["value_count"] = SigmaCorrelationType.ValueCount,
                ["temporal"] = SigmaCorrelationType.Temporal,
                ["temporal_ordered"] = SigmaCorrelationType.TemporalOrdered
            };

        private static readonly HashSet<string> ConditionOperators =
            new(StringComparer.Ordinal) { "gt", "gte", "lt", "lte", "eq", "neq" };

        private static readonly Regex TimespanPattern =
            new(@"^\s*(?<value>\d+)\s*(?<unit>[smhd])\s*$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

        public static SigmaRuleSet Parse(TextReader reader, string sourceName)
        {
            var context = new ParseContext(sourceName);
            var stream = new YamlStream();
            try
            {
                stream.Load(reader);
            }
            catch (YamlException exception)
            {
                // The message of the exception contains the position of the defect in the stream.
                context.AddError(null, exception.Message);
            }

            foreach (var document in stream.Documents)
            {
                context.ParseDocument(document);
            }

            context.ResolveReferences();

            return new SigmaRuleSet(context.Rules, context.CorrelationRules, context.Errors);
        }

        private sealed class ParseContext
        {
            private readonly string _sourceName;
            private readonly HashSet<string> _knownIds = new(StringComparer.Ordinal);

            public ParseContext(string sourceName)
            {
                _sourceName = sourceName;
            }

            public List<SigmaRule> Rules { get; } = new();

            public List<SigmaCorrelationRule> CorrelationRules { get; } = new();

            public List<string> Errors { get; } = new();

            public void ParseDocument(YamlDocument document)
            {
                if (!(document.RootNode is YamlMappingNode root))
                {
                    AddError(null, "The document root is not a mapping.");
                    return;
                }

                if (root.Children.TryGetValue("correlation", out var correlationNode))
                {
                    ParseCorrelation(root, correlationNode);
                }
                else if (root.Children.TryGetValue("detection", out var detectionNode))
                {
                    ParseBaseRule(root, detectionNode);
                }
                else
                {
                    AddError(GetScalarText(root, "title"), "The document has no detection and no correlation key.");
                }
            }

            public void ResolveReferences()
            {
                var knownNames = new HashSet<string>(StringComparer.Ordinal);
                CollectKnownNames(knownNames, Rules);
                CollectKnownNames(knownNames, CorrelationRules);

                var resolved = new List<SigmaCorrelationRule>();
                foreach (var correlation in CorrelationRules)
                {
                    var unknown = correlation.Rules.FirstOrDefault(reference => !knownNames.Contains(reference));
                    if (unknown != null)
                    {
                        AddError(correlation.Title, $"Unknown rule reference '{unknown}'.");
                        continue;
                    }

                    resolved.Add(correlation);
                }

                CorrelationRules.Clear();
                CorrelationRules.AddRange(resolved);
            }

            private static void CollectKnownNames(HashSet<string> knownNames, IEnumerable<SigmaRule> rules)
            {
                foreach (var rule in rules)
                {
                    if (rule.Id != null)
                    {
                        knownNames.Add(rule.Id);
                    }

                    if (rule.Name != null)
                    {
                        knownNames.Add(rule.Name);
                    }
                }
            }

            private static void CollectKnownNames(HashSet<string> knownNames, IEnumerable<SigmaCorrelationRule> rules)
            {
                foreach (var rule in rules)
                {
                    if (rule.Id != null)
                    {
                        knownNames.Add(rule.Id);
                    }

                    if (rule.Name != null)
                    {
                        knownNames.Add(rule.Name);
                    }
                }
            }

            private void ParseBaseRule(YamlMappingNode root, YamlNode detectionNode)
            {
                var title = GetScalarText(root, "title");
                if (!(detectionNode is YamlMappingNode detection))
                {
                    AddError(title, "The detection key is not a mapping.");
                    return;
                }

                var keywords = new List<string>();
                var selections = new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>>(StringComparer.Ordinal);
                string? condition = null;
                foreach (var entry in detection.Children)
                {
                    var key = NodeToText(entry.Key);
                    if (key.Length == 0)
                    {
                        AddError(title, "A key in the detection block is not a scalar.");
                        return;
                    }

                    switch (key)
                    {
                        case "keywords":
                            keywords.AddRange(GetStringList(entry.Value));
                            break;
                        case "condition":
                            condition = GetNonEmptyScalar(entry.Value);
                            break;
                        default:
                            var selection = ParseSelection(title, key, entry.Value);
                            if (selection == null)
                            {
                                return;
                            }

                            selections[key] = selection;
                            break;
                    }
                }

                var id = GetScalarText(root, "id");
                if (!RegisterId(id, title))
                {
                    return;
                }

                Rules.Add(
                    new SigmaRule(
                        id,
                        GetScalarText(root, "name"),
                        title,
                        GetScalarText(root, "level"),
                        GetScalarText(root, "status"),
                        new SigmaDetection(keywords, selections, condition)));
            }

            private IReadOnlyDictionary<string, IReadOnlyList<string>>? ParseSelection(
                string? title,
                string name,
                YamlNode node)
            {
                if (!(node is YamlMappingNode mapping))
                {
                    AddError(title, $"The selection '{name}' is not a mapping.");
                    return null;
                }

                var fields = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
                foreach (var entry in mapping.Children)
                {
                    var fieldKey = NodeToText(entry.Key);
                    var values = ParseSelectionValues(entry.Value);
                    if (values == null)
                    {
                        AddError(title, $"The value of field '{fieldKey}' in selection '{name}' is not a scalar or a list.");
                        return null;
                    }

                    fields[fieldKey] = values;
                }

                return fields;
            }

            private void ParseCorrelation(YamlMappingNode root, YamlNode correlationNode)
            {
                var title = GetScalarText(root, "title");
                if (!(correlationNode is YamlMappingNode correlation))
                {
                    AddError(title, "The correlation key is not a mapping.");
                    return;
                }

                var hasType = false;
                var type = SigmaCorrelationType.EventCount;
                var rules = new List<string>();
                var groupBy = new List<string>();
                TimeSpan? timespan = null;
                string? conditionOperator = null;
                int? conditionCount = null;
                string? field = null;
                var resetRules = new List<string>();
                var hasResetRules = false;

                foreach (var entry in correlation.Children)
                {
                    var key = NodeToText(entry.Key);
                    switch (key)
                    {
                        case "type":
                            var typeName = GetNonEmptyScalar(entry.Value);
                            if (typeName == null || !CorrelationTypes.TryGetValue(typeName, out type))
                            {
                                AddError(title, typeName == null
                                    ? "The correlation type is missing."
                                    : $"Unknown correlation type '{typeName}'.");
                                return;
                            }

                            hasType = true;
                            break;
                        case "rules":
                            rules.AddRange(GetStringList(entry.Value));
                            break;
                        case "group-by":
                            groupBy.AddRange(GetStringList(entry.Value));
                            break;
                        case "timespan":
                            var timespanText = GetNonEmptyScalar(entry.Value);
                            if (timespanText == null || !TryParseTimespan(timespanText, out var parsedTimespan))
                            {
                                AddError(title, $"Invalid timespan '{timespanText ?? string.Empty}'.");
                                return;
                            }

                            timespan = parsedTimespan;
                            break;
                        case "condition":
                            var conditionText = GetNonEmptyScalar(entry.Value);
                            if (conditionText == null
                                || !TryParseCondition(conditionText, out var parsedOperator, out var parsedCount))
                            {
                                AddError(title, $"Invalid condition '{conditionText ?? string.Empty}'.");
                                return;
                            }

                            conditionOperator = parsedOperator;
                            conditionCount = parsedCount;
                            break;
                        case "field":
                            field = GetNonEmptyScalar(entry.Value);
                            break;
                        default:
                            if (key.StartsWith("x-", StringComparison.Ordinal))
                            {
                                if (key == ResetRulesKey)
                                {
                                    hasResetRules = true;
                                    resetRules.AddRange(GetStringList(entry.Value));
                                }

                                // Other keys that start with x- are ignored.
                            }

                            break;
                    }
                }

                if (!hasType)
                {
                    AddError(title, "The correlation type is missing.");
                    return;
                }

                if (hasResetRules && type != SigmaCorrelationType.Temporal && type != SigmaCorrelationType.TemporalOrdered)
                {
                    AddError(title, $"{ResetRulesKey} is allowed only for temporal correlation rules.");
                    return;
                }

                if (rules.Count == 0)
                {
                    AddError(title, "The correlation rule has no rules.");
                    return;
                }

                if ((type == SigmaCorrelationType.EventCount || type == SigmaCorrelationType.ValueCount)
                    && conditionOperator == null)
                {
                    AddError(title, $"The correlation type '{TypeName(type)}' requires a condition.");
                    return;
                }

                if (type == SigmaCorrelationType.ValueCount && field == null)
                {
                    AddError(title, $"The correlation type '{TypeName(type)}' requires a field.");
                    return;
                }

                var id = GetScalarText(root, "id");
                if (!RegisterId(id, title))
                {
                    return;
                }

                CorrelationRules.Add(
                    new SigmaCorrelationRule(
                        id,
                        GetScalarText(root, "name"),
                        title,
                        GetScalarText(root, "level"),
                        type,
                        rules,
                        groupBy,
                        timespan,
                        conditionOperator,
                        conditionCount,
                        field,
                        resetRules));
            }

            private bool RegisterId(string? id, string? title)
            {
                if (id == null || id.Length == 0)
                {
                    return true;
                }

                if (!_knownIds.Add(id))
                {
                    AddError(title, $"Duplicate rule id '{id}'.");
                    return false;
                }

                return true;
            }

            public void AddError(string? title, string message)
            {
                Errors.Add(title != null && title.Length > 0
                    ? $"{_sourceName}: {title}: {message}"
                    : $"{_sourceName}: {message}");
            }

            private static string TypeName(SigmaCorrelationType type)
            {
                return CorrelationTypes.First(pair => pair.Value == type).Key;
            }
        }

        private static IReadOnlyList<string>? ParseSelectionValues(YamlNode node)
        {
            switch (node)
            {
                case YamlScalarNode scalar:
                    if (scalar.Value is not { Length: > 0 })
                    {
                        return Array.Empty<string>();
                    }

                    return new List<string> { ScalarToText(scalar) };
                case YamlSequenceNode sequence:
                    var values = new List<string>();
                    foreach (var child in sequence.Children)
                    {
                        if (!(child is YamlScalarNode item))
                        {
                            return null;
                        }

                        if (item.Value is { Length: > 0 })
                        {
                            values.Add(ScalarToText(item));
                        }
                    }

                    return values;
                default:
                    return null;
            }
        }

        private static List<string> GetStringList(YamlNode node)
        {
            var values = new List<string>();
            switch (node)
            {
                case YamlScalarNode scalar:
                    if (scalar.Value is { Length: > 0 })
                    {
                        values.Add(ScalarToText(scalar));
                    }

                    break;
                case YamlSequenceNode sequence:
                    foreach (var child in sequence.Children)
                    {
                        if (child is YamlScalarNode item && item.Value is { Length: > 0 })
                        {
                            values.Add(ScalarToText(item));
                        }
                    }

                    break;
            }

            return values;
        }

        private static string? GetScalarText(YamlMappingNode mapping, string key)
        {
            if (mapping.Children.TryGetValue(key, out var node)
                && node is YamlScalarNode scalar
                && scalar.Value is { Length: > 0 })
            {
                return ScalarToText(scalar);
            }

            return null;
        }

        private static string NodeToText(YamlNode node)
        {
            return node is YamlScalarNode scalar ? scalar.Value ?? string.Empty : string.Empty;
        }

        private static string? GetNonEmptyScalar(YamlNode node)
        {
            return node is YamlScalarNode scalar && scalar.Value is { Length: > 0 } text ? text : null;
        }

        /// <summary>
        /// A number becomes a string with the invariant culture. A quoted scalar stays as it is written.
        /// </summary>
        private static string ScalarToText(YamlScalarNode scalar)
        {
            var text = scalar.Value ?? string.Empty;
            if (scalar.Style != ScalarStyle.Plain)
            {
                return text;
            }

            if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var integerValue))
            {
                return integerValue.ToString(CultureInfo.InvariantCulture);
            }

            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var doubleValue))
            {
                return doubleValue.ToString("R", CultureInfo.InvariantCulture);
            }

            return text;
        }

        private static bool TryParseTimespan(string text, out TimeSpan timespan)
        {
            timespan = default;
            var match = TimespanPattern.Match(text);
            if (!match.Success)
            {
                return false;
            }

            var value = long.Parse(match.Groups["value"].Value, CultureInfo.InvariantCulture);
            try
            {
                switch (match.Groups["unit"].Value)
                {
                    case "s":
                        timespan = TimeSpan.FromSeconds(value);
                        break;
                    case "m":
                        timespan = TimeSpan.FromMinutes(value);
                        break;
                    case "h":
                        timespan = TimeSpan.FromHours(value);
                        break;
                    default:
                        timespan = TimeSpan.FromDays(value);
                        break;
                }

                return true;
            }
            catch (OverflowException)
            {
                return false;
            }
        }

        private static bool TryParseCondition(string text, out string conditionOperator, out int conditionCount)
        {
            conditionOperator = string.Empty;
            conditionCount = 0;
            var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2 || !ConditionOperators.Contains(parts[0]))
            {
                return false;
            }

            if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out conditionCount))
            {
                return false;
            }

            conditionOperator = parts[0];
            return true;
        }
    }
}
