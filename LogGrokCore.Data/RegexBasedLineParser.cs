using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using LogGrokCore.Data.Monikers;

namespace LogGrokCore.Data
{
    public class RegexBasedLineParser : ILineParser
    {
        private static readonly (char Min, char Max)[] DigitsRange = { ('0', '9') };

        private readonly Regex _regex;
        private readonly int _componentCount;
        private readonly int[] _fieldsToStore;
        // The ranges of the first characters that a match of the anchored pattern can start with.
        // Null when the set cannot be derived: no line is skipped then.
        private readonly (char Min, char Max)[]? _allowedFirstChars;

        public RegexBasedLineParser(LogMetaInformation logMetaInformation, 
            bool onlyIndexed = false)
        {
            _regex = new Regex(logMetaInformation.LineRegex, 
                onlyIndexed ? RegexOptions.Compiled : RegexOptions.Compiled | RegexOptions.Singleline);

            _allowedFirstChars = GetRequiredFirstChars(logMetaInformation.LineRegex);
            _componentCount = logMetaInformation.ComponentCount;
            _fieldsToStore = onlyIndexed
                ? logMetaInformation.IndexedFieldNumbers
                : Enumerable.Range(0, _componentCount).ToArray();
        }

        public ParseResult Parse(string input)
        {
            var placeholder = new int[LineMetaInformation.GetSizeInts(_componentCount)];
            if (!TryParse(input, 0, input.Length,
                new LineMetaInformation(placeholder.AsSpan(), _componentCount).ParsedLineComponents))
                throw new InvalidOperationException();
            return new ParseResult(_componentCount, placeholder);
        }

        public bool TryParse(string input, int beginning, int length,
            in ParsedLineComponents parsedLineComponents)
        {
            var allowedFirstChars = _allowedFirstChars;
            if (allowedFirstChars != null
                && (length == 0 || !IsCharAllowed(input[beginning], allowedFirstChars)))
            {
                // The anchored pattern cannot match a line with this first character.
                return false;
            }

            var match = _regex.Match(input, beginning, length);
            if (!match.Success)
                return false;

            var index = 0;
            
            var lastComponentStart = 0;
            var lastComponentLength = 0;

            var caps = MatchSurgery.GetCaptures(match);
            var matchCounts = MatchSurgery.GetMatchCounts(match);
            foreach (var fieldToStore in _fieldsToStore)
            {
                var cap = caps[fieldToStore + 1];
                var matchCount = matchCounts[fieldToStore + 1];
                if (cap != null && matchCount > 0)
                {
                    var componentStartIndex = cap[0];
                    var componentLength =  cap[1];

                    lastComponentStart = componentStartIndex - beginning;
                    lastComponentLength = componentLength;
                }
                else
                {
                    lastComponentStart += lastComponentLength;
                    lastComponentLength = 0;
                }

                parsedLineComponents.ComponentStart(index) = lastComponentStart;
                parsedLineComponents.ComponentLength(index) = lastComponentLength;
                index++;
            }

            return true;
        }

        private static bool IsCharAllowed(char c, (char Min, char Max)[] ranges)
        {
            foreach (var (min, max) in ranges)
            {
                if (c >= min && c <= max)
                    return true;
            }

            return false;
        }

        // Derives the first characters that a match of the pattern can start with.
        // The pattern must start with '^' and its first token (after mandatory
        // groups) must be a literal, a simple character class, or '\d'.
        // The method returns null in every other case and the parser skips no line.
        public static (char Min, char Max)[]? GetRequiredFirstChars(string pattern)
        {
            var start = 0;
            while (start < pattern.Length && char.IsWhiteSpace(pattern[start]))
                start++;
            if (start >= pattern.Length || pattern[start] != '^')
                return null;
            return GetFirstCharRanges(pattern, start + 1, pattern.Length, maxGroupDepth: 8);
        }

        private static (char Min, char Max)[]? GetFirstCharRanges(
            string pattern, int start, int end, int maxGroupDepth)
        {
            if (ContainsTopLevelAlternation(pattern, start, end) || start >= end)
                return null;
            var c = pattern[start];
            if (c == '(')
            {
                // The group is mandatory: its content defines the first character set.
                if (maxGroupDepth == 0
                    || !TryGetGroupContentBounds(pattern, start, end, out var contentStart, out var contentEnd)
                    || !IsTokenMandatory(pattern, contentEnd + 1, end))
                    return null;
                return GetFirstCharRanges(pattern, contentStart, contentEnd, maxGroupDepth - 1);
            }

            if (c == '\\')
            {
                if (start + 1 >= end)
                    return null;
                var escaped = pattern[start + 1];
                if (escaped == 'd')
                    return IsTokenMandatory(pattern, start + 2, end) ? DigitsRange : null;
                if (char.IsLetterOrDigit(escaped))
                    return null; // \w, \s, \b, \1 and similar escapes are not one character
                return IsTokenMandatory(pattern, start + 2, end)
                    ? new[] { (escaped, escaped) }
                    : null;
            }

            if (c == '[')
            {
                var ranges = ParseCharClass(pattern, start, end, out var classEnd);
                if (ranges == null || !IsTokenMandatory(pattern, classEnd, end))
                    return null;
                return ranges;
            }

            if (IsRegexMetaChar(c) || !IsTokenMandatory(pattern, start + 1, end))
                return null;
            return new[] { (c, c) };
        }

        // The token ends at tokenEnd. A following quantifier can make the token
        // optional: only a mandatory quantifier keeps the token required.
        private static bool IsTokenMandatory(string pattern, int tokenEnd, int end)
        {
            if (tokenEnd >= end)
                return true;
            var q = pattern[tokenEnd];
            if (q == '*' || q == '?')
                return false;
            if (q == '{')
                return IsMandatoryBracesQuantifier(pattern, tokenEnd, end);
            return true;
        }

        private static bool IsMandatoryBracesQuantifier(string pattern, int bracePos, int end)
        {
            var i = bracePos + 1;
            var low = 0;
            var hasDigits = false;
            while (i < end && char.IsDigit(pattern[i]))
            {
                hasDigits = true;
                low = low * 10 + (pattern[i] - '0');
                i++;
            }

            if (!hasDigits || low == 0)
                return false;
            if (i < end && pattern[i] == ',')
            {
                i++;
                while (i < end && char.IsDigit(pattern[i]))
                    i++;
            }

            return i < end && pattern[i] == '}';
        }

        private static bool TryGetGroupContentBounds(
            string pattern, int openPos, int end, out int contentStart, out int contentEnd)
        {
            contentStart = 0;
            contentEnd = 0;
            var i = openPos + 1;
            if (i < end && pattern[i] == '?')
            {
                i++;
                if (i >= end)
                    return false;
                var kind = pattern[i];
                if (kind == '\'' || kind == '<')
                {
                    var terminator = kind == '\'' ? '\'' : '>';
                    i++;
                    while (i < end && pattern[i] != terminator)
                        i++;
                    if (i >= end)
                        return false;
                    i++;
                }
                else if (kind == ':')
                {
                    i++;
                }
                else
                {
                    return false; // lookarounds, inline flags and other constructs
                }
            }

            contentStart = i;
            contentEnd = FindMatchingParen(pattern, openPos, end);
            return contentEnd >= 0;
        }

        private static int FindMatchingParen(string pattern, int openPos, int end)
        {
            var depth = 0;
            var i = openPos;
            while (i < end)
            {
                var c = pattern[i];
                if (c == '\\')
                {
                    i += 2;
                    continue;
                }

                if (c == '[')
                {
                    i = SkipCharClass(pattern, i, end);
                    if (i < 0)
                        return -1;
                    continue;
                }

                if (c == '(')
                    depth++;
                else if (c == ')')
                {
                    depth--;
                    if (depth == 0)
                        return i;
                }

                i++;
            }

            return -1;
        }

        private static bool ContainsTopLevelAlternation(string pattern, int start, int end)
        {
            var depth = 0;
            var i = start;
            while (i < end)
            {
                var c = pattern[i];
                if (c == '\\')
                {
                    i += 2;
                    continue;
                }

                if (c == '[')
                {
                    i = SkipCharClass(pattern, i, end);
                    if (i < 0)
                        return true; // an invalid pattern: skip no line
                    continue;
                }

                if (c == '(')
                    depth++;
                else if (c == ')')
                    depth--;
                else if (c == '|' && depth == 0)
                    return true;
                i++;
            }

            return false;
        }

        private static int SkipCharClass(string pattern, int openPos, int end)
        {
            var i = openPos + 1;
            if (i < end && pattern[i] == '^')
                i++;
            if (i < end && pattern[i] == ']')
                i++; // a ']' at the start of the class is a literal
            while (i < end)
            {
                var c = pattern[i];
                if (c == '\\')
                {
                    i += 2;
                    continue;
                }

                if (c == ']')
                    return i + 1;
                i++;
            }

            return -1;
        }

        private static (char Min, char Max)[]? ParseCharClass(
            string pattern, int openPos, int end, out int classEnd)
        {
            classEnd = -1;
            var ranges = new List<(char Min, char Max)>();
            var i = openPos + 1;
            if (i < end && pattern[i] == '^')
                return null; // a negated class has no finite first character set
            while (i < end && pattern[i] != ']')
            {
                if (!TryReadClassElement(pattern, end, ref i, out var low, out var digitShorthand))
                    return null;
                if (digitShorthand)
                {
                    ranges.Add(('0', '9'));
                    continue;
                }

                if (i < end && pattern[i] == '-' && i + 1 < end && pattern[i + 1] != ']')
                {
                    i++;
                    if (!TryReadClassElement(pattern, end, ref i, out var high, out var highShorthand)
                        || highShorthand || low > high)
                        return null;
                    ranges.Add((low, high));
                }
                else
                {
                    ranges.Add((low, low));
                }
            }

            if (i >= end || ranges.Count == 0)
                return null;
            classEnd = i + 1;
            return ranges.ToArray();
        }

        private static bool TryReadClassElement(
            string pattern, int end, ref int i, out char value, out bool digitShorthand)
        {
            digitShorthand = false;
            value = '\0';
            if (i >= end)
                return false;
            var c = pattern[i];
            if (c != '\\')
            {
                i++;
                value = c;
                return true;
            }

            i++;
            if (i >= end)
                return false;
            var escaped = pattern[i];
            i++;
            if (escaped == 'd')
            {
                digitShorthand = true;
                return true;
            }

            if (char.IsLetterOrDigit(escaped))
                return false; // \w, \s, \b, \1 and similar escapes are not one character
            value = escaped;
            return true;
        }

        private static bool IsRegexMetaChar(char c) =>
            c == '.' || c == '(' || c == ')' || c == '[' || c == ']'
            || c == '{' || c == '}' || c == '*' || c == '+' || c == '?'
            || c == '|' || c == '$' || c == '^';
    }
}
