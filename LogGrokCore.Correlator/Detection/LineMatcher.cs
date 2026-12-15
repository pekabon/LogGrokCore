using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace LogGrokCore.Correlator.Detection
{
    public enum FieldMatchKind
    {
        Equals,
        Contains,
        StartsWith,
        EndsWith,
        Regex
    }

    public record FieldCondition(string Field, FieldMatchKind Kind, IReadOnlyList<string> Values);

    public record Selection(string Name, IReadOnlyList<FieldCondition> Fields);

    public interface ILineFields
    {
        bool TryGet(string fieldName, out string value);
    }

    public sealed class LineMatcher
    {
        private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);

        private readonly bool _useKeywords;
        private readonly IReadOnlyList<Func<string, bool>> _keywordMatchers;
        private readonly IReadOnlyList<Func<ILineFields?, bool>> _selectionMatchers;
        private readonly ConditionExpression? _condition;

        private LineMatcher(
            bool useKeywords,
            IReadOnlyList<Func<string, bool>> keywordMatchers,
            IReadOnlyList<Func<ILineFields?, bool>> selectionMatchers,
            ConditionExpression? condition)
        {
            _useKeywords = useKeywords;
            _keywordMatchers = keywordMatchers;
            _selectionMatchers = selectionMatchers;
            _condition = condition;
        }

        public static LineMatcher Create(
            IReadOnlyList<string>? keywords,
            IReadOnlyList<Selection>? selections,
            string? condition)
        {
            var keywordMatchers = (keywords ?? Array.Empty<string>())
                .Select(CompileKeyword)
                .ToArray();
            var selectionMatchers = (selections ?? Array.Empty<Selection>())
                .Select(CompileSelection)
                .ToArray();
            var parsedCondition = condition is null ? null : ConditionExpression.Parse(condition, selections);
            var useKeywords = condition is null && keywordMatchers.Length > 0;
            return new LineMatcher(useKeywords, keywordMatchers, selectionMatchers, parsedCondition);
        }

        public bool Matches(string line, ILineFields? fields)
        {
            if (_useKeywords)
                return _keywordMatchers.Any(matcher => matcher(line));

            var results = _selectionMatchers.Select(matcher => matcher(fields)).ToArray();
            return _condition?.Evaluate(results) ?? results.All(result => result);
        }

        private static Func<string, bool> CompileKeyword(string keyword)
        {
            var regex = new Regex(
                WildcardToRegexPattern(keyword),
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                RegexTimeout);
            return line => regex.IsMatch(line);
        }

        private static string WildcardToRegexPattern(string wildcard)
        {
            var builder = new StringBuilder(wildcard.Length + 8);
            builder.Append('^');
            foreach (var character in wildcard)
            {
                switch (character)
                {
                    case '*':
                        builder.Append(".*");
                        break;
                    case '?':
                        builder.Append('.');
                        break;
                    default:
                        builder.Append(Regex.Escape(character.ToString()));
                        break;
                }
            }

            builder.Append('$');
            return builder.ToString();
        }

        private static Func<ILineFields?, bool> CompileSelection(Selection selection)
        {
            var conditions = selection.Fields.Select(CompileFieldCondition).ToArray();
            return fields =>
            {
                if (fields is null)
                    return false;
                foreach (var condition in conditions)
                {
                    if (!condition(fields))
                        return false;
                }

                return true;
            };
        }

        private static Func<ILineFields, bool> CompileFieldCondition(FieldCondition fieldCondition)
        {
            var fieldName = fieldCondition.Field;
            var valueMatchers = fieldCondition.Values
                .Select(value => CompileValueMatcher(fieldCondition.Kind, value))
                .ToArray();
            return fields => fields.TryGet(fieldName, out var value)
                && valueMatchers.Any(matcher => matcher(value));
        }

        private static Func<string, bool> CompileValueMatcher(FieldMatchKind kind, string value) => kind switch
        {
            FieldMatchKind.Equals => actual => string.Equals(actual, value, StringComparison.OrdinalIgnoreCase),
            FieldMatchKind.Contains => actual => actual.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0,
            FieldMatchKind.StartsWith => actual => actual.StartsWith(value, StringComparison.OrdinalIgnoreCase),
            FieldMatchKind.EndsWith => actual => actual.EndsWith(value, StringComparison.OrdinalIgnoreCase),
            FieldMatchKind.Regex => CompileRegex(value),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown field match kind."),
        };

        private static Func<string, bool> CompileRegex(string pattern)
        {
            var regex = new Regex(
                pattern,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                RegexTimeout);
            return actual => regex.IsMatch(actual);
        }
    }
}
