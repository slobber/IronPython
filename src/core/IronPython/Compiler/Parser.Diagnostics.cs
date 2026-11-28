// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;

namespace IronPython.Compiler {
    public partial class Parser {
        private static readonly Dictionary<string, string>
            s_misspelledKeywords = new(StringComparer.Ordinal) {
            ["asynch"] = "async",
            ["awaid"] = "await",
            ["classe"] = "class",
            ["defn"] = "def",
            ["elseif"] = "elif",
            ["elso"] = "else",
            ["form"] = "from",
            ["frum"] = "from",
            ["fur"] = "for",
            ["globel"] = "global",
            ["iff"] = "if",
            ["impor"] = "import",
            ["im"] = "in",
            ["lamda"] = "lambda",
            ["of"] = "if",
            ["raisee"] = "raise",
            ["returm"] = "return",
            ["tyo"] = "try",
            ["whille"] = "while",
            ["yeld"] = "yield",
        };

        private bool TryReportMisspelledKeyword() {
            if (_lookahead.Token is not NameToken token
                || !IsLikelyStatementName()) {
                return false;
            }

            if (!s_misspelledKeywords.TryGetValue(
                    token.Name,
                    out string? suggestion)) {
                return false;
            }

            ReportSyntaxError(
                _lookahead.Span.Start,
                _lookahead.Span.End,
                $"invalid syntax. Did you mean '{suggestion}'?");
            return true;
        }

        private bool IsLikelyStatementName() {
            TokenKind next = PeekLookahead(1).Token.Kind;
            return next is TokenKind.Name
                or TokenKind.Colon
                or TokenKind.KeywordDef
                or TokenKind.KeywordClass
                or TokenKind.Constant;
        }

        private string BuildExpectedIndentationMessage(int line) {
            string sourceLine = GetSourceLine(line).TrimStart();
            string suffix;
            if (sourceLine.StartsWith("def ", StringComparison.Ordinal)
                || sourceLine.StartsWith(
                    "async def ",
                    StringComparison.Ordinal)) {
                suffix = "function definition";
            } else if (sourceLine.StartsWith(
                    "class ",
                    StringComparison.Ordinal)) {
                suffix = "class definition";
            } else {
                if (sourceLine.StartsWith(
                        "async for ",
                        StringComparison.Ordinal)) {
                    sourceLine = sourceLine.Substring(6);
                } else if (sourceLine.StartsWith(
                        "async with ",
                        StringComparison.Ordinal)) {
                    sourceLine = sourceLine.Substring(6);
                }
                int end = 0;
                while (end < sourceLine.Length
                    && char.IsLetter(sourceLine[end])) {
                    end++;
                }
                string keyword = end == 0
                    ? "compound"
                    : sourceLine.Substring(0, end);
                suffix = keyword == "except"
                    && end < sourceLine.Length
                    && sourceLine[end] == '*'
                        ? "'except*' statement"
                        : $"'{keyword}' statement";
            }
            return $"expected an indented block after {suffix} on line {line}";
        }

        private string GetSourceLine(int line) {
            int currentLine = 1;
            int start = 0;
            for (int i = 0; i <= _sourceCode.Length; i++) {
                if (i == _sourceCode.Length
                    || _sourceCode[i] == '\n') {
                    if (currentLine == line) {
                        int end = i;
                        if (end > start
                            && _sourceCode[end - 1] == '\r') {
                            end--;
                        }
                        return _sourceCode.Substring(
                            start,
                            end - start);
                    }
                    currentLine++;
                    start = i + 1;
                }
            }
            return string.Empty;
        }

    }
}
