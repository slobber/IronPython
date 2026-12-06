// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.Text;

using IronPython.Compiler;
using IronPython.Runtime;
using IronPython.Runtime.Operations;

using Microsoft.Scripting;

using CompilerToken = IronPython.Compiler.Token;
using TokenKind = IronPython.Compiler.TokenKind;

namespace IronPython.Modules {
    public sealed partial class TokenizerIter {
        private static void FlushPendingIndent(
            List<PythonTuple> tokens,
            string[] lines,
            Tokenizer tokenizer,
            int sourceIndex,
            ref bool pendingIndent,
            bool extraTokens,
            int fallbackLine = 0) {
            if (!pendingIndent) {
                return;
            }

            int line = fallbackLine;
            if (line == 0
                && sourceIndex >= 0) {
                line = tokenizer.IndexToLocation(sourceIndex).Line;
            }
            line = Math.Max(1, line);
            AppendIndentToken(
                tokens,
                lines,
                line,
                extraTokens);
            pendingIndent = false;
        }

        private static void AppendIndentToken(
            List<PythonTuple> tokens,
            string[] lines,
            int line,
            bool extraTokens) {
            string image = string.Empty;
            int endColumn = -1;
            if (extraTokens) {
                int indentLength = GetIndentColumn(lines, line);
                image = lines[line - 1][..indentLength];
                endColumn = indentLength;
            }
            tokens.Add(
                PythonTuple.MakeTuple(
                    5,
                    image,
                    PythonTuple.MakeTuple(line, extraTokens ? 0 : -1),
                    PythonTuple.MakeTuple(line, endColumn),
                    line <= lines.Length ? lines[line - 1] : string.Empty));
        }

        private static void AddSyntheticDedent(
            List<PythonTuple> tokens,
            string[] lines,
            string source,
            bool extraTokens) {
            int line = source.EndsWith('\n') || source.EndsWith('\r')
                ? lines.Length + 1
                : Math.Max(1, lines.Length);
            int column = extraTokens ? 0 : -1;
            tokens.Add(
                PythonTuple.MakeTuple(
                    6,
                    string.Empty,
                    PythonTuple.MakeTuple(line, column),
                    PythonTuple.MakeTuple(line, column),
                    line <= lines.Length
                        ? lines[line - 1]
                        : string.Empty));
        }

        private static void AppendSkippedPhysicalNewlines(
            List<PythonTuple> tokens,
            string[] lines,
            bool extraTokens,
            int currentLine,
            bool insideBrackets) {
            if (!extraTokens) {
                return;
            }

            int previousLine = 0;
            int previousType = -1;
            if (tokens.Count > 0) {
                if (tokens[^1][3] is not PythonTuple end
                    || end[0] is not int tokenLine
                    || tokens[^1][0] is not int tokenType) {
                    return;
                }
                previousLine = tokenLine;
                previousType = tokenType;
            }
            if (previousType == 65
                && previousLine > 0
                && previousLine < currentLine) {
                AddPhysicalNewline(
                    tokens,
                    lines,
                    previousLine,
                    66);
            }
            if (insideBrackets
                && previousLine > 0
                && previousLine < currentLine
                && previousType is not (4 or 65 or 66)
                && !HasEscapedLineEnding(lines[previousLine - 1])) {
                AddPhysicalNewline(
                    tokens,
                    lines,
                    previousLine,
                    66);
            }
            if (previousLine + 1 >= currentLine) {
                return;
            }

            for (int line = previousLine + 1;
                line < currentLine;
                line++) {
                if (!IsBlankLine(lines, line)) {
                    continue;
                }

                AddPhysicalNewline(
                    tokens,
                    lines,
                    line,
                    66);
            }
        }

        private static bool HasEscapedLineEnding(string line) {
            int position = line.Length - 1;
            while (position >= 0 && line[position] is '\n' or '\r') {
                position--;
            }
            if (position < 0 || line[position] != '\\') {
                return false;
            }

            int backslashes = 0;
            while (position >= 0 && line[position] == '\\') {
                backslashes++;
                position--;
            }
            return backslashes % 2 == 1;
        }

        private static void AddPhysicalNewline(
            List<PythonTuple> tokens,
            string[] lines,
            int line,
            int tokenType) {
            string lineText = lines[line - 1];
            int contentEnd = lineText.Length;
            while (contentEnd > 0
                && lineText[contentEnd - 1] is '\n' or '\r') {
                contentEnd--;
            }
            int newlineLength = lineText.Length - contentEnd;
            int pythonContentEnd = ToPythonColumn(
                lines,
                line,
                contentEnd);
            if (newlineLength == 0) {
                tokens.Add(
                    PythonTuple.MakeTuple(
                        tokenType,
                        string.Empty,
                        PythonTuple.MakeTuple(line, pythonContentEnd),
                        PythonTuple.MakeTuple(line, pythonContentEnd + 1),
                        lineText));
                return;
            }

            tokens.Add(
                PythonTuple.MakeTuple(
                    tokenType,
                    lineText.Substring(contentEnd),
                    PythonTuple.MakeTuple(line, pythonContentEnd),
                    PythonTuple.MakeTuple(
                        line,
                        pythonContentEnd + newlineLength),
                    lineText));
        }

        private static bool IsBlankLine(string[] lines, int line) {
            if (line <= 0 || line > lines.Length) {
                return false;
            }

            foreach (char ch in lines[line - 1]) {
                if (ch is not (
                    ' '
                    or '\t'
                    or '\f'
                    or '\r'
                    or '\n')) {
                    return false;
                }
            }
            return true;
        }

        private static int GetIndentColumn(string[] lines, int line) {
            if (line <= 0 || line > lines.Length) {
                return 0;
            }

            string text = lines[line - 1];
            int column = 0;
            while (column < text.Length
                && text[column] is ' ' or '\t' or '\f') {
                column++;
            }
            return column;
        }

        internal static int ToPythonColumn(
            string[] lines,
            int line,
            int utf16Column) {
            if (line <= 0
                || line > lines.Length
                || utf16Column <= 0) {
                return Math.Max(0, utf16Column);
            }

            string text = lines[line - 1];
            int length = Math.Min(utf16Column, text.Length);
            int pythonColumn = length;
            for (int i = 1; i < length; i++) {
                if (char.IsHighSurrogate(text[i - 1])
                    && char.IsLowSurrogate(text[i])) {
                    pythonColumn--;
                }
            }
            return pythonColumn;
        }

        private static void MatchNewlineSequence(
            string source,
            int start,
            ref string image,
            ref int endColumn) {
            if (!IsPhysicalNewline(source, start)) {
                image = string.Empty;
                return;
            }

            int length = source[start] == '\r'
                && start + 1 < source.Length
                && source[start + 1] == '\n'
                    ? 2
                    : 1;
            image = source.Substring(start, length);
            endColumn += length;
        }

        private static bool IsIgnorableLine(
            string source,
            string[] lines,
            Tokenizer tokenizer,
            int sourceIndex) {
            if (sourceIndex < 0 || sourceIndex > source.Length) {
                return false;
            }

            SourceLocation location = tokenizer.IndexToLocation(sourceIndex);
            return IsIgnorableLine(lines, location.Line);
        }

        private static bool IsIgnorableLine(
            string[] lines,
            int lineNumber) {
            if (lineNumber <= 0 || lineNumber > lines.Length) {
                return false;
            }

            string line = lines[lineNumber - 1];
            foreach (char ch in line) {
                if (ch is not (
                    ' '
                    or '\t'
                    or '\f'
                    or '\\'
                    or '\r'
                    or '\n')) {
                    return false;
                }
            }
            return true;
        }

        private static bool IsCommentOnlyLine(
            string source,
            string[] lines,
            Tokenizer tokenizer,
            int sourceIndex) {
            if (sourceIndex < 0 || sourceIndex > source.Length) {
                return false;
            }

            SourceLocation location = tokenizer.IndexToLocation(sourceIndex);
            if (location.Line <= 0 || location.Line > lines.Length) {
                return false;
            }

            return lines[location.Line - 1]
                .TrimStart(' ', '\t', '\f')
                .StartsWith('#');
        }

        private static int FindNextCodeLine(
            string source,
            string[] lines,
            Tokenizer tokenizer,
            int firstLine,
            int fallbackLine) {
            for (int line = Math.Max(1, firstLine);
                line <= lines.Length;
                line++) {
                if (!IsIgnorableLine(lines, line)) {
                    return line;
                }
            }
            return Math.Max(1, fallbackLine);
        }

        private static int FindPhysicalNewlineIndex(
            string source,
            string[] lines,
            int lineNumber) {
            if (lineNumber <= 0 || lineNumber > lines.Length) {
                return -1;
            }

            string line = lines[lineNumber - 1];
            if (line.Length == 0
                || line[^1] is not ('\n' or '\r')) {
                return -1;
            }

            int contentEnd = line.Length - 1;
            if (line[^1] == '\n'
                && contentEnd > 0
                && line[contentEnd - 1] == '\r') {
                contentEnd--;
            }
            return FindLineStart(source, lineNumber) + contentEnd;
        }

        private static int FindLineStart(string source, int lineNumber) {
            if (lineNumber <= 1) {
                return 0;
            }

            int line = 1;
            for (int i = 0; i < source.Length; i++) {
                if (source[i] is not ('\n' or '\r')) {
                    continue;
                }
                if (source[i] == '\r'
                    && i + 1 < source.Length
                    && source[i + 1] == '\n') {
                    i++;
                }
                if (++line == lineNumber) {
                    return i + 1;
                }
            }
            return source.Length;
        }

        private static void RememberCodeEnd(
            List<PythonTuple> tokens,
            ref int line,
            ref int column) {
            if (tokens.Count == 0) {
                return;
            }

            if (tokens[^1][3] is not PythonTuple end
                || end[0] is not int endLine
                || end[1] is not int endColumn) {
                return;
            }
            line = endLine;
            column = endColumn;
        }

        private static bool IsPhysicalNewline(string source, int index)
            => index >= 0
                && index < source.Length
                && source[index] is '\n' or '\r';

        private static bool NeedsSyntheticNewline(
            List<PythonTuple> tokens,
            string source) {
            if (source.Length == 0
                || source[^1] is '\n' or '\r'
                || tokens.Count == 0) {
                return false;
            }

            if (tokens[^1][0] is not int lastType) {
                return false;
            }
            return lastType is not (4 or 66);
        }

        private static void AddSyntheticNewline(
            List<PythonTuple> tokens,
            string[] lines,
            int line,
            int column) {
            line = Math.Max(1, line);
            int tokenType = tokens.Count > 0
                && tokens[^1][0] is int previousType
                && previousType == 65
                    ? 66
                    : 4;
            tokens.Add(
                PythonTuple.MakeTuple(
                    tokenType,
                    string.Empty,
                    PythonTuple.MakeTuple(line, column),
                    PythonTuple.MakeTuple(line, column + 1),
                    line <= lines.Length ? lines[line - 1] : string.Empty));
        }

        private static void AddEndMarker(
            List<PythonTuple> tokens,
            string[] lines,
            bool extraTokens) {
            int lineNumber;
            int column;
            string line;
            if (extraTokens) {
                lineNumber = lines.Length + 1;
                column = 0;
                line = string.Empty;
            } else {
                lineNumber = Math.Max(1, lines.Length);
                column = -1;
                line = lines.Length > 0
                    && lines[^1].Length > 0
                    && lines[^1][^1] is not ('\n' or '\r')
                        ? lines[^1]
                        : string.Empty;
            }

            tokens.Add(
                PythonTuple.MakeTuple(
                    0,
                    string.Empty,
                    PythonTuple.MakeTuple(lineNumber, column),
                    PythonTuple.MakeTuple(lineNumber, column),
                    line));
        }

        private static void TrackBracket(
            SourceUnit sourceUnit,
            Tokenizer tokenizer,
            Stack<(TokenKind Kind, IndexSpan Span)> brackets,
            CompilerToken token,
            bool strict) {
            if (token.Kind is TokenKind.LeftParenthesis
                or TokenKind.LeftBracket
                or TokenKind.LeftBrace) {
                brackets.Push((token.Kind, tokenizer.TokenSpan));
                if (strict && brackets.Count > MaximumBracketDepth) {
                    ThrowSyntaxError(
                        sourceUnit,
                        tokenizer,
                        tokenizer.TokenSpan,
                        "too many nested parentheses");
                }
                return;
            }

            if (token.Kind is not (
                TokenKind.RightParenthesis
                or TokenKind.RightBracket
                or TokenKind.RightBrace)) {
                return;
            }

            if (brackets.Count == 0
                || !IsMatching(
                    brackets.Peek().Kind,
                    token.Kind)) {
                if (strict) {
                    ThrowSyntaxError(
                        sourceUnit,
                        tokenizer,
                        tokenizer.TokenSpan,
                        "closing parenthesis does not match opening parenthesis");
                }
                return;
            }
            brackets.Pop();
        }

        private static bool IsMatching(TokenKind open, TokenKind close)
            => (open, close) switch {
                (TokenKind.LeftParenthesis, TokenKind.RightParenthesis) => true,
                (TokenKind.LeftBracket, TokenKind.RightBracket) => true,
                (TokenKind.LeftBrace, TokenKind.RightBrace) => true,
                _ => false,
            };

        private static void ThrowSyntaxError(
            SourceUnit sourceUnit,
            Tokenizer tokenizer,
            IndexSpan span,
            string message) {
            SourceLocation start = tokenizer.IndexToLocation(span.Start);
            SourceLocation end = tokenizer.IndexToLocation(span.End);
            throw PythonOps.SyntaxError(
                message,
                sourceUnit,
                new SourceSpan(start, end),
                ErrorCodes.SyntaxError);
        }

    }
}
