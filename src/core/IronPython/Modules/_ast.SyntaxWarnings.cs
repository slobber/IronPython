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
                or 'r' or 't' or 'v' or '\n') {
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
            int index = quoteIndex - 1;
            if (index < 0) {
                return false;
            }
            return source[index] is 'r' or 'R'
                || index > 0
                    && source[index] is 'b' or 'B'
                    && source[index - 1] is 'r' or 'R';
        }

        private static void ReportWarning(
            SourceUnit sourceUnit,
            int index,
            int line,
            string message,
            string? moduleName) {
            var start = new SourceLocation(
                index,
                line,
                1);
            var end = new SourceLocation(
                index + 1,
                line,
                2);
            PythonOps.SyntaxWarning(
                message,
                sourceUnit,
                new SourceSpan(start, end),
                0,
                moduleName);
        }
    }
}
