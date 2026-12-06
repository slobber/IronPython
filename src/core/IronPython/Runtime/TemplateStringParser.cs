// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;

using IronPython.Compiler;
using IronPython.Compiler.Ast;
using IronPython.Runtime.Exceptions;

using Microsoft.Scripting;

namespace IronPython.Runtime {
    public static partial class LiteralParser {
        internal static TemplateStringExpression DoParseTemplateString(
            this Parser parser,
            System.ReadOnlySpan<char> data,
            bool isRaw,
            int baseOffset) {
            if (TryParseTemplateString(
                parser,
                data,
                isRaw,
                depth: 0,
                baseOffset,
                out int consumed,
                out TemplateStringExpression? template,
                out string? error)) {
                Debug.Assert(consumed == data.Length);
                return template;
            }
            throw new SyntaxErrorException(error);
        }

        private static bool TryParseTemplateString(
            Parser parser,
            System.ReadOnlySpan<char> data,
            bool isRaw,
            int depth,
            int baseOffset,
            out int consumed,
            [System.Diagnostics.CodeAnalysis.NotNullWhen(true)]
            out TemplateStringExpression? template,
            [System.Diagnostics.CodeAnalysis.NotNullWhen(false)]
            out string? error) {
            List<string> strings = new() { string.Empty };
            List<int> stringStarts = new() { 0 };
            List<TemplateInterpolation> interpolations = new();
            StringBuilder buffer = new(data.Length);

            consumed = default;
            template = default;
            error = default;

            int i = 0;
            while (i < data.Length) {
                char ch = data[i++];
                if (ch == '{') {
                    if (depth == 0 && i < data.Length && data[i] == '{') {
                        i++;
                        buffer.Append('{');
                        continue;
                    }
                    if (depth == 2) {
                        error = "t-string: expressions nested too deeply";
                        return false;
                    }

                    strings[^1] += buffer.ToString();
                    buffer.Clear();

                    int interpolationStart = baseOffset + i - 1;
                    string remaining = data.Slice(i).ToString();
                    if (remaining.Contains(":{;", StringComparison.Ordinal)) {
                        error =
                            "t-string: expecting a valid expression after '{'";
                        return false;
                    }
                    if (!TryReadFStringValue(
                        parser,
                        data.Slice(i),
                        baseOffset + i,
                        out int valueConsumed,
                        out Expression? expression,
                        out string? debugText,
                        out error,
                        isTemplate: true)) {
                        error = TranslateFStringError(
                            data.Slice(i).ToString(),
                            error);
                        return false;
                    }
                    int expressionConsumed = valueConsumed;
                    if (debugText is not null) {
                        int debugEquals = debugText.LastIndexOf('=');
                        expressionConsumed = debugEquals >= 0
                            ? debugEquals
                            : valueConsumed;
                        strings[^1] += debugText
                            .Replace("\r\n", "\n")
                            .Replace('\r', '\n');
                    }
                    string expressionSource =
                        NormalizeExpressionSource(
                            data.Slice(i, expressionConsumed));
                    i += valueConsumed;
                    ch = data[i++];

                    char conversion = default;
                    if (ch == '!') {
                        if (!TryReadFStringConversion(
                            data.Slice(i),
                            out int conversionConsumed,
                            out conversion,
                            out error)) {
                            error = TranslateFStringError(
                                "!" + data.Slice(i).ToString(),
                                error);
                            return false;
                        }
                        i += conversionConsumed;
                        ch = data[i++];
                    }

                    JoinedStringExpression? formatSpec = null;
                    int formatOffset = -1;
                    int formatEndOffset = -1;
                    if (ch == ':') {
                        formatOffset = baseOffset + i;
                        string formatCandidate =
                            data.Slice(i).ToString().TrimStart();
                        if (formatCandidate.StartsWith(
                                ';')) {
                            error =
                                "t-string: expecting a valid expression after '{'";
                            return false;
                        }
                        if (!TryParseFString(
                            parser,
                            data.Slice(i),
                            isRaw,
                            depth: depth + 1,
                            baseOffset: baseOffset + i,
                            allowNewlines: true,
                            out int formatConsumed,
                            out formatSpec,
                            out error)) {
                            error = TranslateTemplateFormatError(
                                data.Slice(i).ToString(),
                                error);
                            return false;
                        }
                        System.ReadOnlySpan<char> formatSource =
                            data.Slice(i, formatConsumed);
                        if (formatSource.IndexOf('\r') >= 0
                            || formatSource.IndexOf('\n') >= 0) {
                            error =
                                "t-string: newlines are not allowed in format specifiers";
                            return false;
                        }
                        formatEndOffset = formatOffset + formatConsumed - 1;
                        i += formatConsumed - 1;
                        ch = data[i++];
                    }

                    if (debugText is not null
                        && conversion == default
                        && formatSpec is null) {
                        conversion = 'r';
                    }

                    if (ch != '}') {
                        error = "t-string: expecting '}'";
                        return false;
                    }
                    interpolations.Add(
                        new TemplateInterpolation(
                            expression,
                            expressionSource,
                            conversion == default ? null : conversion.ToString(),
                            formatSpec,
                            interpolationStart,
                            baseOffset + i,
                            formatOffset,
                            formatEndOffset));
                    strings.Add(string.Empty);
                    stringStarts.Add(baseOffset + i);
                    continue;
                }

                if (ch == '}') {
                    if (depth != 0) {
                        break;
                    }
                    if (i < data.Length && data[i] == '}') {
                        i++;
                        buffer.Append('}');
                        continue;
                    }
                    error = "t-string: single '}' is not allowed";
                    return false;
                }

                if (ch == '\\') {
                    if (isRaw) {
                        buffer.Append(ch);
                    } else {
                        HandleEscape(
                            data,
                            ref i,
                            buffer,
                            isRaw,
                            isUniEscape: true,
                            isFormatted: true,
                            normalizeLineEndings: true,
                            isCodecDecode: false,
                            ThrowUnicodeError);
                    }
                } else if (ch == '\r') {
                    if (i < data.Length && data[i] == '\n') {
                        i++;
                    }
                    buffer.Append('\n');
                } else {
                    buffer.Append(ch);
                }
            }

            strings[^1] += buffer.ToString();
            consumed = i;
            template = new TemplateStringExpression(
                strings.ToArray(),
                interpolations.ToArray(),
                stringStarts.ToArray());
            return true;
        }

        private static string NormalizeExpressionSource(
            System.ReadOnlySpan<char> data) {
            StringBuilder result = new(data.Length);
            bool inString = false;
            bool isTriple = false;
            char quote = default;
            for (int i = 0; i < data.Length; i++) {
                char ch = data[i];
                if (inString) {
                    result.Append(ch);
                    if (ch == '\\' && i + 1 < data.Length) {
                        result.Append(data[++i]);
                    } else if (ch == quote) {
                        if (!isTriple) {
                            inString = false;
                        } else if (i + 2 < data.Length
                            && data[i + 1] == quote
                            && data[i + 2] == quote) {
                            result.Append(quote);
                            result.Append(quote);
                            i += 2;
                            inString = false;
                            isTriple = false;
                        }
                    }
                    continue;
                }
                if (ch is '\'' or '"') {
                    inString = true;
                    quote = ch;
                    result.Append(ch);
                    if (i + 2 < data.Length
                        && data[i + 1] == ch
                        && data[i + 2] == ch) {
                        result.Append(ch);
                        result.Append(ch);
                        i += 2;
                        isTriple = true;
                    }
                } else if (ch == '#') {
                    while (i + 1 < data.Length
                        && data[i + 1] is not '\r' and not '\n') {
                        i++;
                    }
                } else if (ch == '\\' && i + 1 < data.Length) {
                    if (data[i + 1] == '\n') {
                        i++;
                    } else if (data[i + 1] == '\r') {
                        i++;
                        if (i + 1 < data.Length && data[i + 1] == '\n') {
                            i++;
                        }
                    } else {
                        result.Append(ch);
                    }
                } else if (ch == '\r') {
                    if (i + 1 < data.Length && data[i + 1] == '\n') {
                        i++;
                    }
                    result.Append('\n');
                } else {
                    result.Append(ch);
                }
            }
            return result.ToString();
        }

        private static void ThrowUnicodeError(
            in System.ReadOnlySpan<char> data,
            int start,
            int end,
            string reason) {
            throw new SyntaxErrorException($"(unicode error) {reason}");
        }

        private static string TranslateFStringError(
            string source,
            string? error) {
            string trimmed = source.TrimStart();
            if (error == "f-string: empty expression not allowed") {
                char terminator = trimmed.Length == 0
                    ? '}'
                    : trimmed[0];
                return
                    $"t-string: valid expression required before '{terminator}'";
            }
            if (error == "t-string: valid expression required") {
                char terminator = trimmed.Length == 0
                    ? '}'
                    : trimmed[0];
                return
                    $"t-string: valid expression required before '{terminator}'";
            }
            if (error == "f-string: invalid conversion character: expected 's', 'r', or 'a'") {
                int conversionIndex = trimmed.IndexOf('!');
                if (conversionIndex < 0
                    || conversionIndex + 1 >= trimmed.Length
                    || trimmed[conversionIndex + 1] is '}' or '!') {
                    return "t-string: missing conversion character";
                }
                return
                    $"t-string: invalid conversion character '{trimmed[conversionIndex + 1]}': expected 's', 'r', or 'a'";
            }
            if (error?.StartsWith(
                    "f-string: invalid conversion character ",
                    StringComparison.Ordinal) == true) {
                int conversionIndex = trimmed.IndexOf('!');
                if (conversionIndex < 0
                    || conversionIndex + 1 >= trimmed.Length
                    || trimmed[conversionIndex + 1] is '}' or '!') {
                    return "t-string: missing conversion character";
                }
                char conversion = trimmed[conversionIndex + 1];
                if (conversion is 's' or 'r' or 'a'
                    && conversionIndex + 2 < trimmed.Length
                    && trimmed[conversionIndex + 2] is not ':' and not '}') {
                    return "t-string: expecting ':' or '}'";
                }
                return
                    $"t-string: invalid conversion character '{conversion}': expected 's', 'r', or 'a'";
            }
            if (error == "f-string: missing conversion character") {
                return "t-string: missing conversion character";
            }
            if (error == "f-string: expecting '}'") {
                if (trimmed.EndsWith(':')) {
                    return "t-string: expecting '}', or format specs";
                }
                if (trimmed.Contains('!')) {
                    return "t-string: expecting ':' or '}'";
                }
                return "t-string: expecting '}'";
            }
            if (error == "f-string: invalid syntax") {
                if (trimmed.StartsWith("lambda", StringComparison.Ordinal)) {
                    return
                        "t-string: lambda expressions are not allowed without parentheses";
                }
                if (trimmed.Contains(';')) {
                    return
                        "t-string: expecting '=', or '!', or ':', or '}'";
                }
                if (trimmed.Contains('=')) {
                    return "t-string: expecting '!', or ':', or '}'";
                }
                return "t-string: expecting a valid expression after '{'";
            }
            if (error?.StartsWith("f-string:", StringComparison.Ordinal) == true) {
                return "t-string:" + error.Substring("f-string:".Length);
            }
            return error ?? "t-string: invalid syntax";
        }

        private static string TranslateTemplateFormatError(
            string source,
            string? error) {
            if (error == "f-string: invalid syntax") {
                return "t-string: expecting a valid expression after '{'";
            }
            return TranslateFStringError(source, error);
        }
    }
}
