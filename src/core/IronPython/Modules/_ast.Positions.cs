// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections;
using System.Reflection;

using IronPython.Runtime;
using CompilerExpression = IronPython.Compiler.Ast.Expression;
using CompilerFormattedValue = IronPython.Compiler.Ast.FormattedValueExpression;
using CompilerJoinedString = IronPython.Compiler.Ast.JoinedStringExpression;
using CompilerTemplateString = IronPython.Compiler.Ast.TemplateStringExpression;

namespace IronPython.Modules {
    public static partial class _ast {
        internal static void SetAliasLocation(
            alias alias,
            int start,
            int end) {
            if (_conversionGlobalParent is null
                || start < 0
                || end < start) {
                return;
            }

            alias.SetSourceSpan(start, end);
        }

        internal static int FindAsNameEnd(
            int searchStart,
            int statementEnd,
            string asname) {
            if (_conversionSource is null
                || searchStart < 0
                || statementEnd > _conversionSource.Length) {
                return -1;
            }

            int asIndex = _conversionSource.IndexOf(
                "as",
                searchStart,
                statementEnd - searchStart,
                StringComparison.Ordinal);
            if (asIndex < 0) {
                return -1;
            }

            int nameStart = asIndex + 2;
            while (nameStart < statementEnd
                && char.IsWhiteSpace(_conversionSource[nameStart])) {
                nameStart++;
            }
            return Math.Min(
                statementEnd,
                nameStart + asname.Length);
        }

        internal static int FindAliasStart(
            int searchStart,
            int statementEnd,
            string name) {
            if (_conversionSource is null) {
                return -1;
            }
            return _conversionSource.IndexOf(
                name,
                searchStart,
                statementEnd - searchStart,
                StringComparison.Ordinal);
        }

        internal static void SetAliasesFromSource(
            PythonList aliases,
            int searchStart,
            int statementEnd) {
            for (int i = 0; i < aliases.Count; i++) {
                alias alias = (alias)aliases[i]!;
                string name = alias.name ?? string.Empty;
                int start = FindAliasStart(
                    searchStart,
                    statementEnd,
                    name);
                if (start < 0) {
                    continue;
                }

                int end = alias.asname is null
                    ? start + name.Length
                    : FindAsNameEnd(
                        start + name.Length,
                        statementEnd,
                        alias.asname);
                if (end < 0) {
                    end = start + name.Length;
                }
                SetAliasLocation(alias, start, end);
                searchStart = end;
            }
        }

        internal static void ApplyJoinedStringLocations(
            CompilerJoinedString expression,
            JoinedStr converted) {
            int contentStart = FindStringContentStart(expression);
            if (contentStart < 0) {
                return;
            }

            for (int i = 0; i < expression.Values.Count; i++) {
                if (expression.Values[i] is not CompilerFormattedValue formatted
                    || converted.values[i] is not FormattedValue value) {
                    continue;
                }

                int braceStart = contentStart + formatted.ValueOffset - 1;
                int valueEnd = contentStart
                    + (formatted.FormatOffset >= 0
                        ? formatted.FormatEndOffset
                        : formatted.ValueEndOffset)
                    + 1;
                value.SetSourceSpan(braceStart, valueEnd);
                var valueLocation = _conversionGlobalParent!
                    .IndexToLocation(contentStart + formatted.ValueOffset);
                ShiftLocations(
                    value.value,
                    valueLocation.Line - 1,
                    valueLocation.Column - 3);

                if (formatted.DebugText is not null
                    && i > 0
                    && converted.values[i - 1] is Constant debug) {
                    int debugStart =
                        contentStart + formatted.ValueOffset;
                    debug.SetSourceSpan(
                        debugStart,
                        debugStart + formatted.DebugText.Length);
                }

                if (formatted.FormatOffset >= 0
                    && value.format_spec is JoinedStr formatSpec) {
                    int formatStart =
                        contentStart + formatted.FormatOffset - 1;
                    int formatEnd =
                        contentStart + formatted.FormatEndOffset;
                    var formatLocation = _conversionGlobalParent!
                        .IndexToLocation(
                            contentStart + formatted.FormatOffset);
                    ShiftLocations(
                        formatSpec,
                        formatLocation.Line - 1,
                        formatLocation.Column - 3);
                    formatSpec.SetSourceSpan(formatStart, formatEnd);
                    if (formatSpec.values.Count > 0
                        && formatSpec.values[0] is Constant formatText) {
                        formatText.SetSourceSpan(
                            formatStart + 1,
                            formatEnd);
                    }
                }
            }
        }

        internal static void ApplyTemplateStringLocations(
            CompilerTemplateString expression,
            TemplateStr converted) {
            int contentStart = FindStringContentStart(expression);
            if (contentStart < 0) {
                return;
            }

            int valueIndex = 0;
            for (int i = 0; i < expression.Interpolations.Length; i++) {
                var interpolation = expression.Interpolations[i];
                if (valueIndex < converted.values.Count
                    && converted.values[valueIndex] is Constant text) {
                    int textStart = contentStart
                        + expression.StringStarts[i];
                    text.SetSourceSpan(
                        textStart,
                        textStart + expression.Strings[i].Length);
                    valueIndex++;
                }

                if (converted.values[valueIndex] is not Interpolation value) {
                    continue;
                }

                int braceStart =
                    contentStart + interpolation.StartIndex;
                int braceEnd =
                    contentStart + interpolation.EndIndex;
                value.SetSourceSpan(braceStart, braceEnd);
                var valueLocation = _conversionGlobalParent!
                    .IndexToLocation(
                        contentStart + interpolation.StartIndex + 1);
                ShiftLocations(
                    value.value,
                    valueLocation.Line - 1,
                    valueLocation.Column - 3);

                if (interpolation.FormatStartIndex >= 0
                    && value.format_spec is JoinedStr formatSpec) {
                    int formatStart =
                        contentStart + interpolation.FormatStartIndex - 1;
                    int formatEnd =
                        contentStart + interpolation.FormatEndIndex;
                    var formatLocation = _conversionGlobalParent!
                        .IndexToLocation(
                            contentStart
                                + interpolation.FormatStartIndex);
                    ShiftLocations(
                        formatSpec,
                        formatLocation.Line - 1,
                        formatLocation.Column - 3);
                    formatSpec.SetSourceSpan(formatStart, formatEnd);
                    if (formatSpec.values.Count > 0
                        && formatSpec.values[0] is Constant formatText) {
                        formatText.SetSourceSpan(
                            formatStart + 1,
                            formatEnd);
                    }
                }
                valueIndex++;
            }
            if (valueIndex < converted.values.Count
                && converted.values[valueIndex] is Constant finalText) {
                int finalStart = contentStart
                    + expression.StringStarts[^1];
                finalText.SetSourceSpan(
                    finalStart,
                    finalStart + expression.Strings[^1].Length);
            }
        }

        private static int FindStringContentStart(
            CompilerExpression expression) {
            if (_conversionSource is null
                || _conversionGlobalParent is null
                || expression.StartIndex < 0
                || expression.EndIndex > _conversionSource.Length) {
                return -1;
            }

            int position = expression.StartIndex;
            while (position < expression.EndIndex
                && char.IsLetter(_conversionSource[position])) {
                position++;
            }
            if (position >= expression.EndIndex
                || _conversionSource[position] is not ('\'' or '"')) {
                return -1;
            }

            char quote = _conversionSource[position];
            int quoteLength = position + 2 < expression.EndIndex
                && _conversionSource[position + 1] == quote
                && _conversionSource[position + 2] == quote
                    ? 3
                    : 1;
            return position + quoteLength;
        }

        private static void ShiftLocations(
            AST node,
            int lineDelta,
            int firstLineColumnDelta) {
            node.ShiftSourceLocation(
                lineDelta,
                firstLineColumnDelta);

            foreach (object field in node._fields) {
                if (field is not string name) {
                    continue;
                }
                PropertyInfo? property = node.GetType().GetProperty(name);
                object? value = property?.GetValue(node);
                ShiftValue(
                    value,
                    lineDelta,
                    firstLineColumnDelta);
            }
        }

        private static void ShiftValue(
            object? value,
            int lineDelta,
            int firstLineColumnDelta) {
            if (value is AST node) {
                ShiftLocations(
                    node,
                    lineDelta,
                    firstLineColumnDelta);
            } else if (value is IEnumerable sequence
                && value is not string) {
                foreach (object? item in sequence) {
                    ShiftValue(
                        item,
                        lineDelta,
                        firstLineColumnDelta);
                }
            }
        }
    }
}
