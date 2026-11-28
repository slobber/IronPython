// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;

using IronPython.Runtime.Operations;

using Microsoft.Scripting;

namespace IronPython.Modules {
    public static partial class _ast {
        internal static void WarnSyntaxWarnings(
            SourceUnit sourceUnit,
            string source,
            string? moduleName) {
            WarnImplicitWord(
                sourceUnit,
                source,
                moduleName);
            WarnInvalidStringEscapes(
                sourceUnit,
                source,
                moduleName);
        }

        internal static void WarnCodeGenerationWarnings(
            SourceUnit sourceUnit,
            string source,
            string? moduleName) {
            WarnAssertTuple(
                sourceUnit,
                source,
                moduleName);
            WarnIsLiteral(
                sourceUnit,
                source,
                moduleName);
            WarnReturnInFinally(
                sourceUnit,
                source,
                moduleName);
            WarnFromLazyImport(
                sourceUnit,
                source,
                moduleName);
        }

        private static void WarnAssertTuple(
            SourceUnit sourceUnit,
            string source,
            string? moduleName) {
            string[] lines = source
                .Replace("\r\n", "\n")
                .Replace('\r', '\n')
                .Split('\n');
            for (int i = 0; i < lines.Length; i++) {
                string text = lines[i].TrimStart();
                if (text.StartsWith(
                        "assert(",
                        StringComparison.Ordinal)
                    && text.Contains(',')) {
                    ReportWarning(
                        sourceUnit,
                        GetLineStart(source, i),
                        i + 1,
                        "assertion is always true, perhaps remove parentheses?",
                        moduleName);
                }
            }
        }

        private static void WarnIsLiteral(
            SourceUnit sourceUnit,
            string source,
            string? moduleName) {
            string[] lines = source
                .Replace("\r\n", "\n")
                .Replace('\r', '\n')
                .Split('\n');
            for (int i = 0; i < lines.Length; i++) {
                int index = lines[i].IndexOf(
                    " is ",
                    StringComparison.Ordinal);
                if (index < 0) {
                    continue;
                }
                string right = lines[i]
                    .Substring(index + 4)
                    .TrimStart();
                if (right.StartsWith("not ", StringComparison.Ordinal)) {
                    continue;
                }
                if (right.Length == 0
                    || !(char.IsDigit(right[0])
                        || right[0] == '-'
                            && right.Length > 1
                            && char.IsDigit(right[1]))) {
                    continue;
                }
                ReportWarning(
                    sourceUnit,
                    GetLineStart(source, i),
                    i + 1,
                    "'is' with a literal is always false or true",
                    moduleName);
            }
        }

        private static void WarnReturnInFinally(
            SourceUnit sourceUnit,
            string source,
            string? moduleName) {
            string[] lines = source
                .Replace("\r\n", "\n")
                .Replace('\r', '\n')
                .Split('\n');
            var finallyIndents = new System.Collections.Generic.Stack<int>();
            for (int i = 0; i < lines.Length; i++) {
                string line = lines[i];
                string text = line.TrimStart();
                int indent = line.Length - text.Length;

                while (finallyIndents.Count > 0
                    && indent <= finallyIndents.Peek()
                    && !(text.StartsWith("finally:", StringComparison.Ordinal)
                        && indent == finallyIndents.Peek())) {
                    finallyIndents.Pop();
                }

                if (text.StartsWith("finally:", StringComparison.Ordinal)) {
                    finallyIndents.Push(indent);
                } else if (finallyIndents.Count > 0
                    && indent > finallyIndents.Peek()
                    && GetFinallyControlStatement(text) is { } keyword) {
                    ReportWarning(
                        sourceUnit,
                        GetLineStart(source, i) + indent,
                        i + 1,
                        $"'{keyword}' in a 'finally' block",
                        moduleName);
                }
            }
        }

        private static string? GetFinallyControlStatement(string text) {
            foreach (string keyword in new[] {
                "return",
                "break",
                "continue",
            }) {
                if (text.StartsWith(keyword, StringComparison.Ordinal)
                    && (text.Length == keyword.Length
                        || !char.IsLetterOrDigit(text[keyword.Length])
                            && text[keyword.Length] != '_')) {
                    return keyword;
                }
            }
            return null;
        }

        private static void WarnFromLazyImport(
            SourceUnit sourceUnit,
            string source,
            string? moduleName) {
            int index = 0;
            while ((index = source.IndexOf(
                    "from",
                    index,
                    StringComparison.Ordinal)) >= 0) {
                int fromEnd = index + 4;
                if (!IsStatementKeywordPosition(source, index)
                    || ((index > 0
                        && (char.IsLetterOrDigit(source[index - 1])
                            || source[index - 1] == '_'))
                    || (fromEnd < source.Length
                        && (char.IsLetterOrDigit(source[fromEnd])
                            || source[fromEnd] == '_')))) {
                    index = fromEnd;
                    continue;
                }

                int cursor = SkipHorizontalSpace(source, fromEnd);
                int dotsStart = cursor;
                while (cursor < source.Length && source[cursor] == '.') {
                    cursor++;
                }
                if (cursor == dotsStart) {
                    index = fromEnd;
                    continue;
                }
                string dots = source.Substring(
                    dotsStart,
                    cursor - dotsStart);

                int lazyStart = SkipImportSeparators(source, cursor);
                if (lazyStart == cursor
                    || !source.AsSpan(lazyStart).StartsWith(
                        "lazy",
                        StringComparison.Ordinal)
                    || lazyStart + 4 < source.Length
                    && (char.IsLetterOrDigit(source[lazyStart + 4])
                        || source[lazyStart + 4] == '_')) {
                    index = fromEnd;
                    continue;
                }

                int importStart = SkipImportSeparators(
                    source,
                    lazyStart + 4);
                if (importStart == lazyStart + 4
                    || !source.AsSpan(importStart).StartsWith(
                        "import",
                        StringComparison.Ordinal)
                    || importStart + 6 < source.Length
                    && (char.IsLetterOrDigit(source[importStart + 6])
                        || source[importStart + 6] == '_')) {
                    index = fromEnd;
                    continue;
                }

                int line = 1;
                for (int i = 0; i < lazyStart; i++) {
                    if (source[i] == '\n') {
                        line++;
                    }
                }
                ReportWarning(
                    sourceUnit,
                    lazyStart,
                    line,
                    $"did you mean 'lazy from {dots} import'?",
                    moduleName,
                    length: 4);
                index = importStart + 6;
            }
        }

        private static bool IsStatementKeywordPosition(
            string source,
            int index) {
            index--;
            while (index >= 0 && source[index] is ' ' or '\t' or '\f') {
                index--;
            }
            return index < 0
                || source[index] is '\n' or '\r' or ';';
        }

        private static int SkipHorizontalSpace(string source, int index) {
            while (index < source.Length
                && source[index] is ' ' or '\t' or '\f') {
                index++;
            }
            return index;
        }

        private static int SkipImportSeparators(string source, int index) {
            int cursor = index;
            while (true) {
                int next = SkipHorizontalSpace(source, cursor);
                if (next < source.Length && source[next] == '\\') {
                    next++;
                    if (next < source.Length
                        && source[next] == '\r') {
                        next++;
                    }
                    if (next < source.Length
                        && source[next] == '\n') {
                        next++;
                    }
                    cursor = next;
                    continue;
                }
                return next;
            }
        }

        private static int GetLineStart(string source, int lineIndex) {
            int index = 0;
            for (int i = 0; i < lineIndex; i++) {
                int newline = source.IndexOf('\n', index);
                if (newline < 0) {
                    return source.Length;
                }
                index = newline + 1;
            }
            return index;
        }

        private static void WarnImplicitWord(
            SourceUnit sourceUnit,
            string source,
            string? moduleName) {
            int line = 1;
            for (int i = 0; i < source.Length; i++) {
                char current = source[i];
                if (current == '\n') {
                    line++;
                    continue;
                }
                if (current == '#') {
                    while (i + 1 < source.Length
                        && source[i + 1] != '\n') {
                        i++;
                    }
                    continue;
                }
                if (current is '\'' or '"') {
                    int stringEnd = SkipStringLiteral(source, i);
                    for (int j = i; j < stringEnd; j++) {
                        if (source[j] == '\n') {
                            line++;
                        }
                    }
                    i = stringEnd - 1;
                    continue;
                }
                if (!char.IsDigit(current)
                    || i + 2 >= source.Length
                    || source[i + 1] != 'o'
                    || source[i + 2] != 'r') {
                    continue;
                }

                if (i > 0
                    && (char.IsLetterOrDigit(source[i - 1])
                        || source[i - 1] == '_')) {
                    continue;
                }

                ReportWarning(
                    sourceUnit,
                    i,
                    line,
                    "invalid decimal literal",
                    moduleName);
            }
        }

        private static int SkipStringLiteral(string source, int start) {
            char quote = source[start];
            bool triple = start + 2 < source.Length
                && source[start + 1] == quote
                && source[start + 2] == quote;
            int quoteLength = triple ? 3 : 1;
            int index = start + quoteLength;
            while (index < source.Length) {
                if (source[index] == '\\' && index + 1 < source.Length) {
                    index += 2;
                    continue;
                }
                if (source[index] == quote
                    && (!triple
                        || index + 2 < source.Length
                        && source[index + 1] == quote
                        && source[index + 2] == quote)) {
                    return index + quoteLength;
                }
                if (!triple && source[index] is '\r' or '\n') {
                    return index;
                }
                index++;
            }
            return source.Length;
        }

        private static void WarnInvalidStringEscapes(
            SourceUnit sourceUnit,
            string source,
            string? moduleName) {
            int line = 1;
            int column = 1;
            bool inComment = false;
            for (int i = 0; i < source.Length;) {
                char current = source[i];
                if (current == '\n') {
                    line++;
                    column = 1;
                    inComment = false;
                    i++;
                    continue;
                }
                if (inComment) {
                    i++;
                    column++;
                    continue;
                }
                if (current == '#') {
                    inComment = true;
                    i++;
                    column++;
                    continue;
                }
                if (current is not ('\'' or '"')) {
                    i++;
                    column++;
                    continue;
                }

                bool raw = IsRawStringPrefix(
                    source,
                    i);
                char quote = current;
                bool triple = i + 2 < source.Length
                    && source[i + 1] == quote
                    && source[i + 2] == quote;
                int quoteLength = triple ? 3 : 1;
                i += quoteLength;
                column += quoteLength;

                while (i < source.Length) {
                    current = source[i];
                    if (current == '\n') {
                        line++;
                        column = 1;
                        if (!triple) {
                            i++;
                            break;
                        }
                        i++;
                        continue;
                    }
                    if (current == '\\') {
                        int escapeStart = i;
                        int escapeLine = line;
                        i++;
                        column++;
                        if (i >= source.Length) {
                            break;
                        }

                        char escaped = source[i];
                        if (!raw
                            && !IsValidEscape(
                                source,
                                ref i,
                                ref column,
                                escaped)) {
                            ReportWarning(
                                sourceUnit,
                                escapeStart,
                                escapeLine,
                                "invalid escape sequence",
                                moduleName);
                        } else {
                            i++;
                            column++;
                        }
                        continue;
                    }
                    if (current == quote
                        && (!triple
                            || i + 2 < source.Length
                            && source[i + 1] == quote
                            && source[i + 2] == quote)) {
                        i += quoteLength;
                        column += quoteLength;
                        break;
                    }
                    i++;
                    column++;
                }
            }
        }

        private static bool IsValidEscape(
            string source,
            ref int index,
            ref int column,
            char escaped) {
            if (escaped is '\\' or '\'' or '"'
                or 'a' or 'b' or 'f' or 'n'
                or 'r' or 't' or 'v' or '\r' or '\n') {
                return true;
            }
            if (escaped == 'x'
                && HasHexDigits(source, index + 1, 2)) {
                index += 2;
                column += 2;
                return true;
            }
            if (escaped == 'u'
                && HasHexDigits(source, index + 1, 4)) {
                index += 4;
                column += 4;
                return true;
            }
            if (escaped == 'U'
                && HasHexDigits(source, index + 1, 8)) {
                index += 8;
                column += 8;
                return true;
            }
            if (escaped == 'N'
                && index + 2 < source.Length
                && source[index + 1] == '{') {
                int close = source.IndexOf(
                    '}',
                    index + 2);
                if (close >= 0) {
                    column += close - index;
                    index = close;
                    return true;
                }
            }
            if (escaped is >= '0' and <= '7') {
                int value = 0;
                int count = 0;
                while (count < 3
                    && index < source.Length
                    && source[index] is >= '0' and <= '7') {
                    value = value * 8
                        + (source[index] - '0');
                    count++;
                    if (count < 3) {
                        index++;
                        column++;
                    }
                }
                return value <= 0xff;
            }
            return false;
        }

        private static bool HasHexDigits(
            string source,
            int start,
            int count) {
            if (start + count > source.Length) {
                return false;
            }
            for (int i = start; i < start + count; i++) {
                if (!Uri.IsHexDigit(source[i])) {
                    return false;
                }
            }
            return true;
        }

        private static bool IsRawStringPrefix(
            string source,
            int quoteIndex) {
            int prefixStart = quoteIndex - 1;
            if (prefixStart < 0) {
                return false;
            }
            while (prefixStart >= 0
                && (source[prefixStart] is >= 'a' and <= 'z'
                    or >= 'A' and <= 'Z')) {
                prefixStart--;
            }
            for (int i = prefixStart + 1; i < quoteIndex; i++) {
                if (source[i] is 'r' or 'R') {
                    return true;
                }
            }
            return false;
        }

        private static void ReportWarning(
            SourceUnit sourceUnit,
            int index,
            int line,
            string message,
            string? moduleName,
            int length = 1) {
            int lineStart = GetLineStart(sourceUnit.GetCode(), line - 1);
            int column = index - lineStart + 1;
            var start = new SourceLocation(
                index,
                line,
                column);
            var end = new SourceLocation(
                index + length,
                line,
                column + length);
            PythonOps.SyntaxWarning(
                message,
                sourceUnit,
                new SourceSpan(start, end),
                0,
                moduleName);
        }
    }
}
