// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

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
            bool isRaw) {
            if (TryParseTemplateString(
                parser,
                data,
                isRaw,
                depth: 0,
                baseOffset: 0,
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
                    if (!TryReadFStringValue(
                        parser,
                        data.Slice(i),
                        out int valueConsumed,
                        out Expression? expression,
                        out string? debugText,
                        out error)) {
                        return false;
                    }
                    string expressionSource = GetExpressionSource(
                        data.Slice(i),
                        valueConsumed);
                    i += valueConsumed;
                    ch = data[i++];

                    char conversion = default;
                    if (ch == '!') {
                        if (!TryReadFStringConversion(
                            data.Slice(i),
                            out int conversionConsumed,
                            out conversion,
                            out error)) {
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
                        if (!TryParseFString(
                            parser,
                            data.Slice(i),
                            isRaw,
                            depth: depth + 1,
                            baseOffset: baseOffset + i,
                            out int formatConsumed,
                            out formatSpec,
                            out error)) {
                            return false;
                        }
                        formatEndOffset = formatOffset + formatConsumed - 1;
                        i += formatConsumed - 1;
                        ch = data[i++];
                    }

                    if (ch != '}') {
                        error = "t-string: expecting '}'";
                        return false;
                    }
                    if (debugText is not null) {
                        expressionSource = debugText;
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

        private static string GetExpressionSource(
            System.ReadOnlySpan<char> data,
            int consumed) {
            string source = data.Slice(0, consumed).ToString().Trim();
            int debugIndex = source.LastIndexOf('=');
            if (debugIndex >= 0
                && source[(debugIndex + 1)..].Trim().Length == 0) {
                source = source[..debugIndex].TrimEnd();
            }
            return source;
        }

        private static void ThrowUnicodeError(
            in System.ReadOnlySpan<char> data,
            int start,
            int end,
            string reason) {
            throw new SyntaxErrorException($"(unicode error) {reason}");
        }
    }
}
