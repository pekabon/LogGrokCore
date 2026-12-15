using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace LogGrokCore.Correlator.Detection
{
    /// <summary>
    /// Parses and evaluates the boolean condition of a detection over its selections.
    /// </summary>
    public sealed class ConditionExpression
    {
        private readonly Func<IReadOnlyList<bool>, bool> _root;

        private ConditionExpression(Func<IReadOnlyList<bool>, bool> root)
        {
            _root = root;
        }

        /// <summary>
        /// Parses the condition text. Selection names must exist in <paramref name="selections"/>.
        /// </summary>
        /// <exception cref="FormatException">The condition has a syntax error or names an unknown selection.</exception>
        public static ConditionExpression Parse(string condition, IReadOnlyList<Selection>? selections)
        {
            var selectionNames = selections?.Select(selection => selection.Name).ToArray()
                ?? Array.Empty<string>();
            var parser = new Parser(condition, selectionNames);
            var root = parser.ParseExpression();
            parser.ExpectEnd();
            return new ConditionExpression(root);
        }

        public bool Evaluate(IReadOnlyList<bool> selectionResults)
        {
            return _root(selectionResults);
        }

        private enum TokenKind
        {
            Word,
            Number,
            LeftParen,
            RightParen,
            End
        }

        private readonly struct Token
        {
            public Token(TokenKind kind, string text, int position)
            {
                Kind = kind;
                Text = text;
                Position = position;
            }

            public TokenKind Kind { get; }
            public string Text { get; }
            public int Position { get; }
        }

        private sealed class Parser
        {
            private const string NotKeyword = "not";
            private const string AndKeyword = "and";
            private const string OrKeyword = "or";
            private const string AllKeyword = "all";
            private const string OfKeyword = "of";
            private const string ThemKeyword = "them";

            private readonly List<Token> _tokens;
            private readonly string[] _selectionNames;
            private int _index;

            public Parser(string condition, string[] selectionNames)
            {
                _tokens = Tokenize(condition);
                _selectionNames = selectionNames;
            }

            public Func<IReadOnlyList<bool>, bool> ParseExpression()
            {
                return ParseOr();
            }

            public void ExpectEnd()
            {
                var token = _tokens[_index];
                if (token.Kind != TokenKind.End)
                    throw SyntaxError(token.Position, "end of condition expected");
            }

            private static List<Token> Tokenize(string condition)
            {
                var tokens = new List<Token>();
                var index = 0;
                while (index < condition.Length)
                {
                    var character = condition[index];
                    if (char.IsWhiteSpace(character))
                    {
                        index++;
                        continue;
                    }

                    if (character == '(' || character == ')')
                    {
                        var kind = character == '(' ? TokenKind.LeftParen : TokenKind.RightParen;
                        tokens.Add(new Token(kind, character.ToString(), index));
                        index++;
                        continue;
                    }

                    var start = index;
                    while (index < condition.Length
                        && !char.IsWhiteSpace(condition[index])
                        && condition[index] != '('
                        && condition[index] != ')')
                    {
                        index++;
                    }

                    var word = condition.Substring(start, index - start);
                    tokens.Add(new Token(IsNumber(word) ? TokenKind.Number : TokenKind.Word, word, start));
                }

                tokens.Add(new Token(TokenKind.End, string.Empty, condition.Length));
                return tokens;
            }

            private static bool IsNumber(string word)
            {
                return word.Length > 0 && word.All(char.IsDigit);
            }

            private static bool IsKeywordWord(Token token, string keyword)
            {
                return token.Kind == TokenKind.Word
                    && string.Equals(token.Text, keyword, StringComparison.OrdinalIgnoreCase);
            }

            private static bool IsReservedWord(string word)
            {
                return string.Equals(word, NotKeyword, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(word, AndKeyword, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(word, OrKeyword, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(word, AllKeyword, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(word, OfKeyword, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(word, ThemKeyword, StringComparison.OrdinalIgnoreCase);
            }

            private static FormatException SyntaxError(int position, string problem)
            {
                return new FormatException($"Syntax error at position {position}: {problem}.");
            }

            private Func<IReadOnlyList<bool>, bool> ParseOr()
            {
                var left = ParseAnd();
                while (IsKeywordWord(Current, OrKeyword))
                {
                    _index++;
                    var right = ParseAnd();
                    var capturedLeft = left;
                    left = results => capturedLeft(results) || right(results);
                }

                return left;
            }

            private Func<IReadOnlyList<bool>, bool> ParseAnd()
            {
                var left = ParseUnary();
                while (IsKeywordWord(Current, AndKeyword))
                {
                    _index++;
                    var right = ParseUnary();
                    var capturedLeft = left;
                    left = results => capturedLeft(results) && right(results);
                }

                return left;
            }

            private Func<IReadOnlyList<bool>, bool> ParseUnary()
            {
                if (IsKeywordWord(Current, NotKeyword))
                {
                    _index++;
                    var operand = ParseUnary();
                    return results => !operand(results);
                }

                return ParsePrimary();
            }

            private Func<IReadOnlyList<bool>, bool> ParsePrimary()
            {
                var token = Current;
                switch (token.Kind)
                {
                    case TokenKind.LeftParen:
                        _index++;
                        var grouped = ParseOr();
                        if (Current.Kind != TokenKind.RightParen)
                            throw SyntaxError(Current.Position, "closing parenthesis expected");
                        _index++;
                        return grouped;
                    case TokenKind.Word when IsKeywordWord(token, AllKeyword):
                        _index++;
                        ExpectKeyword(OfKeyword);
                        ExpectKeyword(ThemKeyword);
                        return results => results.All(result => result);
                    case TokenKind.Number:
                        _index++;
                        var required = ParseNumber(token);
                        ExpectKeyword(OfKeyword);
                        ExpectKeyword(ThemKeyword);
                        return results => results.Count(result => result) >= required;
                    case TokenKind.Word:
                        if (IsReservedWord(token.Text))
                            throw SyntaxError(token.Position, "selection name expected");
                        var selectionIndex = FindSelection(token.Text);
                        if (selectionIndex < 0)
                            throw new FormatException(
                                $"Unknown selection '{token.Text}' at position {token.Position}.");
                        _index++;
                        return results => results[selectionIndex];
                    default:
                        throw SyntaxError(token.Position, "selection name expected");
                }
            }

            private Token Current => _tokens[_index];

            private void ExpectKeyword(string keyword)
            {
                if (!IsKeywordWord(Current, keyword))
                    throw SyntaxError(Current.Position, $"'{keyword}' expected");
                _index++;
            }

            private int ParseNumber(Token token)
            {
                if (!int.TryParse(token.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
                    || number < 0)
                {
                    throw SyntaxError(token.Position, "a number of selections expected");
                }

                return number;
            }

            private int FindSelection(string name)
            {
                for (var index = 0; index < _selectionNames.Length; index++)
                {
                    if (string.Equals(_selectionNames[index], name, StringComparison.OrdinalIgnoreCase))
                        return index;
                }

                return -1;
            }
        }
    }
}
