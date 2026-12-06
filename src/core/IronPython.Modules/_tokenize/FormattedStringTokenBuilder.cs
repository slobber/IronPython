// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Text;

using IronPython.Compiler;
using IronPython.Runtime;
using IronPython.Runtime.Operations;

using Microsoft.Scripting;

using CompilerToken = IronPython.Compiler.Token;
using TokenKind = IronPython.Compiler.TokenKind;

namespace IronPython.Modules {
    /// <summary>
    /// Expands a parsed formatted string into the token stream emitted by
    /// CPython's tokenizer. The compiler intentionally keeps the complete
    /// f-string as one token, so this adapter performs the source-preserving
    /// split only for the public tokenization API.
    /// </summary>
    internal sealed class FormattedStringTokenBuilder {
        private const int FStringStart = 59;
        private const int FStringMiddle = 60;
        private const int FStringEnd = 61;
        private const int TStringStart = 62;
        private const int TStringMiddle = 63;
        private const int TStringEnd = 64;
        private static readonly SearchValues<char> QuoteCharacters =
            SearchValues.Create("'\"");

        private readonly CodeContext _context;
        private readonly Tokenizer _mainTokenizer;
        private readonly string _source;
        private readonly string[] _lines;
        private readonly List<PythonTuple> _tokens;
        private readonly bool _extraTokens;
        private readonly bool _isTemplate;
        private readonly string _image;
        private readonly int _baseIndex;
        private readonly int _contentStart;
        private readonly int _contentEnd;
        private readonly int _quoteLength;
        private readonly int _middleType;

        private FormattedStringTokenBuilder(
            CodeContext context,
            Tokenizer mainTokenizer,
            string source,
            string[] lines,
            List<PythonTuple> tokens,
            bool extraTokens,
            FormattedStringToken token,
            int baseIndex,
            int imageLength) {
            _context = context;
            _mainTokenizer = mainTokenizer;
            _source = source;
            _lines = lines;
            _tokens = tokens;
            _extraTokens = extraTokens;
            _image = source.Substring(baseIndex, imageLength);
            _baseIndex = baseIndex;
            _isTemplate = token.IsTemplate;

            int quoteIndex = _image.AsSpan().IndexOfAny(QuoteCharacters);
            if (quoteIndex < 0) {
                throw new InvalidOperationException(
                    "Formatted string token has no quote.");
            }

            char quote = _image[quoteIndex];
            _quoteLength =
                quoteIndex + 3 <= _image.Length
                && _image[quoteIndex + 1] == quote
                && _image[quoteIndex + 2] == quote
                    ? 3
                    : 1;
            _contentStart = quoteIndex + _quoteLength;
            _contentEnd = Math.Max(
                _contentStart,
                _image.Length - _quoteLength);
            _middleType = _isTemplate
                ? TStringMiddle
                : FStringMiddle;

            if (_quoteLength == 1) {
                ValidateSingleLineContent();
            }
        }

        internal static void Append(
            CodeContext context,
            Tokenizer mainTokenizer,
            string source,
            string[] lines,
            List<PythonTuple> tokens,
            bool extraTokens,
            FormattedStringToken token,
            IndexSpan span) {
            new FormattedStringTokenBuilder(
                context,
                mainTokenizer,
                source,
                lines,
                tokens,
                extraTokens,
                token,
                span.Start,
                span.Length).Append();
        }

        private void Append() {
            int startType = _isTemplate ? TStringStart : FStringStart;
            int endType = _isTemplate ? TStringEnd : FStringEnd;

            AddToken(startType, _image[.._contentStart], 0, _contentStart);
            AppendContent(_contentStart, _contentEnd, stopAtRightBrace: false);
            AddToken(
                endType,
                _image.Substring(_contentEnd),
                _contentEnd,
                _image.Length);
        }

        private int AppendContent(
            int position,
            int end,
            bool stopAtRightBrace) {
            int textStart = position;
            var text = new StringBuilder();

            while (position < end) {
                char ch = _image[position];
                if (ch == '{' && position + 1 < end
                    && _image[position + 1] == '{') {
                    text.Append('{');
                    AddToken(
                        _middleType,
                        text.ToString(),
                        textStart,
                        position + 1);
                    text.Clear();
                    position += 2;
                    textStart = position;
                    continue;
                }

                if (ch == '}' && position + 1 < end
                    && _image[position + 1] == '}') {
                    text.Append('}');
                    AddToken(
                        _middleType,
                        text.ToString(),
                        textStart,
                        position + 1);
                    text.Clear();
                    position += 2;
                    textStart = position;
                    continue;
                }

                if (ch == '{') {
                    FlushText(text, textStart, position);
                    position = AppendReplacement(position + 1, end);
                    textStart = position;
                    continue;
                }

                if (ch == '}') {
                    FlushText(text, textStart, position);
                    if (stopAtRightBrace) {
                        return position;
                    }

                    AddToken(
                        _extraTokens ? 55 : 26,
                        "}",
                        position,
                        position + 1);
                    position++;
                    textStart = position;
                    continue;
                }

                text.Append(ch);
                position++;
            }

            FlushText(text, textStart, Math.Min(position, end));
            return position;
        }

        private void ValidateSingleLineContent() {
            int position = _contentStart;
            int consecutiveBackslashes = 0;
            while (position < _contentEnd) {
                char ch = _image[position];
                if (ch == '{' && position + 1 < _contentEnd
                    && _image[position + 1] == '{') {
                    position += 2;
                    consecutiveBackslashes = 0;
                    continue;
                }

                if (ch == '{') {
                    int delimiter = FindReplacementDelimiter(
                        position + 1,
                        _contentEnd,
                        out char delimiterKind);
                    int close = FindReplacementEnd(
                        delimiterKind == ':' ? delimiter + 1 : delimiter,
                        _contentEnd);
                    if (delimiterKind == ':'
                        && HasUnescapedNewline(delimiter + 1, close)) {
                        throw PythonOps.SyntaxError(
                            "unterminated string literal");
                    }
                    position = Math.Min(close + 1, _contentEnd);
                    consecutiveBackslashes = 0;
                    continue;
                }

                if (ch is '\n' or '\r') {
                    if (consecutiveBackslashes % 2 == 0) {
                        throw PythonOps.SyntaxError(
                            "unterminated string literal");
                    }
                    consecutiveBackslashes = 0;
                    position++;
                    continue;
                }
                consecutiveBackslashes =
                    ch == '\\' ? consecutiveBackslashes + 1 : 0;
                position++;
            }
        }

        private int FindReplacementEnd(int start, int end) {
            var brackets = new Stack<char>();
            int position = start;
            while (position < end) {
                char ch = _image[position];
                if (ch is '\'' or '"') {
                    position = SkipString(position, end);
                    continue;
                }
                if (ch is '(' or '[' or '{') {
                    brackets.Push(ch);
                    position++;
                    continue;
                }
                if (ch == '}' && brackets.Count == 0) {
                    return position;
                }
                if ((ch is ')' or ']' or '}')
                    && brackets.Count > 0) {
                    brackets.Pop();
                }
                position++;
            }
            return end;
        }

        private bool HasUnescapedNewline(int start, int end) {
            int consecutiveBackslashes = 0;
            for (int position = start; position < end; position++) {
                char ch = _image[position];
                if (ch is '\n' or '\r') {
                    if (consecutiveBackslashes % 2 == 0) {
                        return true;
                    }
                    consecutiveBackslashes = 0;
                    continue;
                }
                consecutiveBackslashes =
                    ch == '\\' ? consecutiveBackslashes + 1 : 0;
            }
            return false;
        }

        private int AppendReplacement(int expressionStart, int end) {
            int delimiter = FindReplacementDelimiter(
                expressionStart,
                end,
                out char delimiterKind);
            int expressionEnd = delimiter;

            AddToken(
                _extraTokens ? 55 : 25,
                "{",
                expressionStart - 1,
                expressionStart);
            AppendExpressionTokens(expressionStart, expressionEnd);

            int position = delimiter;
            if (delimiterKind == '!') {
                AddToken(
                    _extraTokens ? 55 : 54,
                    "!",
                    position,
                    position + 1);
                position++;
                if (position < end
                    && _image[position] is 's' or 'r' or 'a') {
                    AddToken(1, _image[position].ToString(), position, position + 1);
                    position++;
                }
                while (position < end
                    && _image[position] is ' ' or '\t' or '\f') {
                    position++;
                }
                if (position < end && _image[position] == ':') {
                    delimiterKind = ':';
                } else {
                    delimiterKind = '}';
                }
            }

            if (delimiterKind == ':') {
                AddToken(
                    _extraTokens ? 55 : 11,
                    ":",
                    position,
                    position + 1);
                position++;
                position = AppendContent(
                    position,
                    end,
                    stopAtRightBrace: true);
            }

            if (position < end && _image[position] == '}') {
                AddToken(
                    _extraTokens ? 55 : 26,
                    "}",
                    position,
                    position + 1);
                return position + 1;
            }

            return Math.Min(position, end);
        }

        private int FindReplacementDelimiter(
            int start,
            int end,
            out char delimiter) {
            var brackets = new Stack<char>();
            int position = start;

            while (position < end) {
                char ch = _image[position];
                if (ch is '\'' or '"') {
                    position = SkipString(position, end);
                    continue;
                }

                if (ch is '(' or '[' or '{') {
                    brackets.Push(ch);
                    position++;
                    continue;
                }

                if (ch is ')' or ']' or '}') {
                    if (brackets.Count == 0) {
                        delimiter = '}';
                        return position;
                    }

                    char open = brackets.Pop();
                    if (!IsMatching(open, ch)) {
                        delimiter = ch;
                        return position;
                    }
                    position++;
                    continue;
                }

                if (brackets.Count == 0) {
                    if (ch == ':') {
                        delimiter = ':';
                        return position;
                    }
                    if (ch == '!'
                        && (position + 1 >= end || _image[position + 1] != '=')) {
                        delimiter = '!';
                        return position;
                    }
                }

                position++;
            }

            delimiter = '\0';
            return end;
        }

        private int SkipString(int start, int end) {
            char quote = _image[start];
            bool triple =
                start + 3 <= end
                && _image[start + 1] == quote
                && _image[start + 2] == quote;
            int position = start + (triple ? 3 : 1);

            while (position < end) {
                char ch = _image[position++];
                if (ch == '\\' && position < end) {
                    position++;
                    continue;
                }
                if (ch != quote) {
                    continue;
                }
                if (!triple) {
                    return position;
                }
                if (position + 1 < end
                    && _image[position] == quote
                    && _image[position + 1] == quote) {
                    return position + 2;
                }
            }

            return end;
        }

        private void AppendExpressionTokens(int start, int end) {
            if (end <= start) {
                return;
            }

            string expression = _image.Substring(start, end - start);
            string wrapped = "(" + expression + ")";
            SourceUnit sourceUnit = _context.LanguageContext.CreateSnippet(
                wrapped,
                "<fstring-expression>",
                SourceCodeKind.Statements);
            var tokenizer = new Tokenizer();
            tokenizer.Initialize(sourceUnit);
            List<int> newlines = CollectNewlines(start, end);
            int newlineIndex = 0;

            while (true) {
                CompilerToken token = tokenizer.GetNextToken();
                IndexSpan span = tokenizer.TokenSpan;
                if (token.Kind == TokenKind.EndOfFile) {
                    break;
                }

                // The wrapper delimiters are not part of the public token stream.
                if (span.Start == 0
                    || span.Start == expression.Length + 1) {
                    continue;
                }

                int absoluteStart = _baseIndex + start + span.Start - 1;
                while (newlineIndex < newlines.Count
                    && newlines[newlineIndex] < absoluteStart) {
                    AddNewline(newlines[newlineIndex++]);
                }

                if (token is FormattedStringToken formatted) {
                    FormattedStringTokenBuilder.Append(
                        _context,
                        _mainTokenizer,
                        _source,
                        _lines,
                        _tokens,
                        _extraTokens,
                        formatted,
                        new IndexSpan(
                            absoluteStart,
                            span.Length));
                    continue;
                }

                if (token.Kind is TokenKind.NewLine
                    or TokenKind.Indent
                    or TokenKind.Dedent
                    or TokenKind.NLToken) {
                    continue;
                }

                int relativeStart = start + span.Start - 1;
                int relativeEnd = relativeStart + span.Length;
                string image = span.Start >= 0
                    && span.End <= wrapped.Length
                    ? wrapped.Substring(span.Start, span.Length)
                    : token.Image;
                AddToken(
                    TokenizerIter.GetTokenType(token, _extraTokens),
                    image,
                    relativeStart,
                    relativeEnd);
            }

            while (newlineIndex < newlines.Count) {
                AddNewline(newlines[newlineIndex++]);
            }
        }

        private List<int> CollectNewlines(int start, int end) {
            var result = new List<int>();
            if (!_extraTokens) {
                return result;
            }
            int position = start;
            while (position < end) {
                char ch = _image[position];
                if (ch is '\'' or '"') {
                    position = SkipString(position, end);
                    continue;
                }
                if (ch == '\\' && position + 1 < end) {
                    position += 2;
                    continue;
                }
                if (ch == '\n') {
                    result.Add(_baseIndex + position);
                }
                position++;
            }
            return result;
        }

        private void AddNewline(int absolutePosition) {
            int newlineStart = absolutePosition;
            if (newlineStart > 0 && _source[newlineStart - 1] == '\r') {
                newlineStart--;
            }
            int relative = newlineStart - _baseIndex;
            SourceLocation start =
                _mainTokenizer.IndexToLocation(newlineStart);
            string line = start.Line > 0 && start.Line <= _lines.Length
                ? _lines[start.Line - 1]
                : string.Empty;
            int startColumn = TokenizerIter.ToPythonColumn(
                _lines,
                start.Line,
                Math.Max(0, start.Column - 1));
            _tokens.Add(
                PythonTuple.MakeTuple(
                    66,
                    newlineStart < absolutePosition ? "\r\n" : "\n",
                    PythonTuple.MakeTuple(start.Line, startColumn),
                    PythonTuple.MakeTuple(
                        start.Line,
                        startColumn
                            + (newlineStart < absolutePosition ? 2 : 1)),
                    line));
        }

        private void FlushText(
            StringBuilder text,
            int start,
            int end) {
            if (text.Length == 0 || end <= start) {
                text.Clear();
                return;
            }

            AddToken(_middleType, text.ToString(), start, end);
            text.Clear();
        }

        private void AddToken(
            int type,
            string text,
            int relativeStart,
            int relativeEnd) {
            int absoluteStart = _baseIndex + relativeStart;
            int absoluteEnd = _baseIndex + relativeEnd;
            SourceLocation start = _mainTokenizer.IndexToLocation(absoluteStart);
            SourceLocation end = _mainTokenizer.IndexToLocation(absoluteEnd);
            string line = start.Line > 0 && start.Line <= _lines.Length
                ? _lines[start.Line - 1]
                : string.Empty;
            _tokens.Add(
                PythonTuple.MakeTuple(
                    type,
                    text,
                    PythonTuple.MakeTuple(
                        start.Line,
                        TokenizerIter.ToPythonColumn(
                            _lines,
                            start.Line,
                            Math.Max(0, start.Column - 1))),
                    PythonTuple.MakeTuple(
                        end.Line,
                        TokenizerIter.ToPythonColumn(
                            _lines,
                            end.Line,
                            Math.Max(0, end.Column - 1))),
                    line));
        }

        private static bool IsMatching(char open, char close)
            => open switch {
                '(' => close == ')',
                '[' => close == ']',
                '{' => close == '}',
                _ => false,
            };
    }
}
