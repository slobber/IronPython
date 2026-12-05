// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

using IronPython.Runtime;
using Microsoft.Scripting;
using CompilerAwaitExpression = IronPython.Compiler.Ast.AwaitExpression;
using CompilerAnnotatedAssignStatement = IronPython.Compiler.Ast.AnnotatedAssignStatement;
using CompilerAsyncForStatement = IronPython.Compiler.Ast.AsyncForStatement;
using CompilerAsyncWithStatement = IronPython.Compiler.Ast.AsyncWithStatement;
using CompilerConstantExpression = IronPython.Compiler.Ast.ConstantExpression;
using CompilerExpression = IronPython.Compiler.Ast.Expression;
using CompilerExpressionStatement = IronPython.Compiler.Ast.ExpressionStatement;
using CompilerFormattedValue = IronPython.Compiler.Ast.FormattedValueExpression;
using CompilerForStatement = IronPython.Compiler.Ast.ForStatement;
using CompilerFromImportStatement = IronPython.Compiler.Ast.FromImportStatement;
using CompilerIfStatement = IronPython.Compiler.Ast.IfStatement;
using CompilerImportStatement = IronPython.Compiler.Ast.ImportStatement;
using CompilerJoinedString = IronPython.Compiler.Ast.JoinedStringExpression;
using CompilerKeyword = IronPython.Compiler.Ast.Keyword;
using CompilerListExpression = IronPython.Compiler.Ast.ListExpression;
using CompilerStatement = IronPython.Compiler.Ast.Statement;
using CompilerTemplateString = IronPython.Compiler.Ast.TemplateStringExpression;
using CompilerTupleExpression = IronPython.Compiler.Ast.TupleExpression;
using CompilerTryStatement = IronPython.Compiler.Ast.TryStatement;
using CompilerWhileStatement = IronPython.Compiler.Ast.WhileStatement;

namespace IronPython.Modules {
    public static partial class _ast {
        internal static void ApplyStatementLocation(
            stmt ast,
            CompilerStatement source) {
            if (_conversionGlobalParent is null) {
                return;
            }

            if (ast is AnnAssign annAssign
                && source is CompilerAnnotatedAssignStatement annotation
                && annotation.Value is null) {
                ast.SetSourceSpan(
                    source.StartIndex,
                    annotation.Annotation.EndIndex);
                return;
            }

            if (ast is Expr {
                    value: Constant {
                        value: string
                    } constant
                }
                && source is CompilerExpressionStatement statement) {
                int end = FindSingleStringLiteralEnd(
                    statement.Expression)
                    ?? statement.Expression.EndIndex;
                SetUtf8End(
                    constant,
                    end);
                if (constant.end_lineno is int constantEndLine
                    && constant.end_col_offset is int constantEndColumn) {
                    ast.SetEndLocation(
                        constantEndLine,
                        constantEndColumn);
                }
            }

            if (source is CompilerIfStatement) {
                If? tail = ast as If;
                if (tail is null) {
                    return;
                }
                while (tail.orelse.Count == 1
                    && tail.orelse[0] is If nested) {
                    tail = nested;
                }

                PythonList selected = tail.orelse.Count > 0
                    ? tail.orelse
                    : tail.body;
                if (selected.Count > 0
                    && selected[selected.Count - 1] is AST last
                    && last.end_lineno is int endLine
                    && last.end_col_offset is int endColumn) {
                    for (If? current = ast as If;
                        current is not null;
                        current = current.orelse.Count == 1
                            && current.orelse[0] is If next
                                ? next
                                : null) {
                        current.SetEndLocation(
                            endLine,
                            endColumn);
                    }
                }
                return;
            }

            if (ast is For loop
                && source is CompilerForStatement) {
                SetContainerEnd(
                    loop,
                    loop.orelse,
                    loop.body);
                return;
            }
            if (ast is While whileLoop
                && source is CompilerWhileStatement) {
                SetContainerEnd(
                    whileLoop,
                    whileLoop.orelse,
                    whileLoop.body);
                return;
            }
            if (ast is Try tryStatement
                && source is CompilerTryStatement) {
                PythonList finalStatements =
                    tryStatement.finalbody.Count > 0
                        ? tryStatement.finalbody
                        : tryStatement.handlers;
                SetContainerEnd(
                    tryStatement,
                    finalStatements,
                    tryStatement.body);
                return;
            }

            string keyword = source switch {
                CompilerImportStatement or
                CompilerFromImportStatement => "lazy",
                CompilerAsyncForStatement => "async",
                CompilerAsyncWithStatement => "async",
                CompilerExpressionStatement {
                    Expression: CompilerAwaitExpression
                } => "await",
                _ => string.Empty,
            };
            if (keyword.Length == 0) {
                return;
            }

            if (TryFindKeywordStart(
                    source.StartIndex,
                    keyword,
                    out int keywordStart)) {
                ast.SetSourceSpan(keywordStart, source.EndIndex);
                if (ast is Expr expression
                    && expression.value is not null) {
                    expression.value.SetSourceSpan(
                        keywordStart,
                        source.EndIndex);
                }
            }
        }

        internal static void FinalizeParsedStatement(stmt node) {
            switch (node) {
                case ClassDef classDef:
                    classDef.name = NormalizeIdentifier(
                        nameof(classDef.name),
                        classDef.name);
                    SetEndFromBody(classDef, classDef.body);
                    break;
                case FunctionDef function:
                    function.name = NormalizeIdentifier(
                        nameof(function.name),
                        function.name);
                    SetEndFromBody(function, function.body);
                    break;
                case AsyncFunctionDef function:
                    function.name = NormalizeIdentifier(
                        nameof(function.name),
                        function.name);
                    SetEndFromBody(function, function.body);
                    break;
                case Global global:
                    NormalizeIdentifierList(
                        global.names,
                        nameof(global.names));
                    break;
                case ImportFrom importFrom:
                    importFrom.module = NormalizeIdentifier(
                        nameof(importFrom.module),
                        importFrom.module);
                    break;
                case Nonlocal nonlocal:
                    NormalizeIdentifierList(
                        nonlocal.names,
                        nameof(nonlocal.names));
                    break;
            }
        }

        internal static void FinalizeParsedPattern(pattern node) {
            switch (node) {
                case MatchAs matchAs:
                    matchAs.name = NormalizeIdentifier(
                        nameof(matchAs.name),
                        matchAs.name);
                    break;
                case MatchMapping mapping:
                    mapping.rest = NormalizeIdentifier(
                        nameof(mapping.rest),
                        mapping.rest);
                    break;
                case MatchStar matchStar:
                    matchStar.name = NormalizeIdentifier(
                        nameof(matchStar.name),
                        matchStar.name);
                    break;
            }
        }

        internal static void FinalizeParsedTypeParameter(type_param node) {
            switch (node) {
                case ParamSpec paramSpec:
                    paramSpec.name = NormalizeIdentifier(
                        nameof(paramSpec.name),
                        paramSpec.name);
                    break;
                case TypeVar typeVar:
                    typeVar.name = NormalizeIdentifier(
                        nameof(typeVar.name),
                        typeVar.name);
                    break;
                case TypeVarTuple typeVarTuple:
                    typeVarTuple.name = NormalizeIdentifier(
                        nameof(typeVarTuple.name),
                        typeVarTuple.name);
                    break;
            }
        }

        internal static void FinalizeParsedAlias(alias alias) {
            alias.name = NormalizeIdentifier(
                nameof(alias.name),
                alias.name);
            alias.asname = NormalizeIdentifier(
                nameof(alias.asname),
                alias.asname);
        }

        internal static void FinalizeParsedExceptHandler(
            ExceptHandler handler) {
            handler.name = NormalizeIdentifier(
                nameof(handler.name),
                handler.name);
        }

        private static string? NormalizeIdentifier(
            string fieldName,
            string? value) {
            if (value is null) {
                return null;
            }
            return (string?)AstNodeInitializer.NormalizeIdentifierValue(
                fieldName,
                value);
        }

        private static void NormalizeIdentifierList(
            PythonList values,
            string fieldName) {
            for (int i = 0; i < values.Count; i++) {
                if (values[i] is string value) {
                    values[i] = NormalizeIdentifier(
                        fieldName,
                        value);
                }
            }
        }

        private static void SetEndFromBody(
            stmt node,
            PythonList body) {
            if (body.Count > 0
                && body[body.Count - 1] is AST last
                && last.end_lineno is int endLine
                && last.end_col_offset is int endColumn) {
                node.SetEndLocation(endLine, endColumn);
            }
        }

        internal static void ApplyExpressionLocation(
            expr ast,
            CompilerExpression source) {
            if (_conversionGlobalParent is null) {
                return;
            }

            if (source is CompilerAwaitExpression
                && TryFindKeywordStart(
                    source.StartIndex,
                    "await",
                    out int awaitStart)) {
                ast.SetSourceSpan(awaitStart, source.EndIndex);
                return;
            }

            if (source is CompilerListExpression
                && FindYieldFromListStart(source) is int listStart) {
                ast.SetSourceSpan(listStart, source.EndIndex);
                return;
            }

            if (source is CompilerTupleExpression
                && _conversionSource is not null)
            {
                int scan = source.EndIndex;
                while (scan < _conversionSource.Length
                    && char.IsWhiteSpace(_conversionSource[scan])) {
                    scan++;
                }
                if (scan < _conversionSource.Length
                    && _conversionSource[scan] == ',') {
                    ast.SetSourceSpan(
                        source.StartIndex,
                        scan + 1);
                }
            }

            if (source is CompilerConstantExpression
                && ast is Constant publicConstant
                && publicConstant.value is string) {
                if (HasUnicodeStringPrefix(source)) {
                    publicConstant.kind = "u";
                }
                int? singleLiteralEnd =
                    FindSingleStringLiteralEnd(source);
                if (singleLiteralEnd is int literalEnd) {
                    ast.SetSourceSpan(
                        source.StartIndex,
                        literalEnd);
                }
                SetUtf8End(
                    ast,
                    singleLiteralEnd ?? source.EndIndex);
            }
        }

        internal static void NormalizeUtf8StringLocations(
            AST root) {
            if (_conversionSource is null) {
                return;
            }

            if (!_conversionSourceIsAscii) {
                int[] lineStarts = GetSourceLineStarts(
                    _conversionSource);
                var visited = new HashSet<AST>();
                var pending = new Stack<AST>();
                pending.Push(root);
                while (pending.Count != 0) {
                    AST node = pending.Pop();
                    if (!visited.Add(node)) {
                        continue;
                    }

                    if (node is Constant {
                            value: string,
                            end_lineno: int endLine,
                            end_col_offset: int endColumn
                        } constant) {
                        int lineStart = endLine > 0
                            && endLine <= lineStarts.Length
                                ? lineStarts[endLine - 1]
                                : _conversionSource.Length;
                        int lineEnd = _conversionSource.IndexOf(
                            '\n',
                            lineStart);
                        if (lineEnd < 0) {
                            lineEnd = _conversionSource.Length;
                        }
                        int charEnd = Math.Min(
                            lineEnd,
                            lineStart + endColumn);
                        int byteColumn = Encoding.UTF8.GetByteCount(
                            _conversionSource.AsSpan(
                                lineStart,
                                charEnd - lineStart));
                        constant.SetEndLocation(
                            endLine,
                            byteColumn);
                    }

                    AddChildNodes(node, pending);
                }

                // Constant end columns are adjusted after the wrapper was
                // created, so refresh only string-expression wrappers for
                // non-ASCII sources.
                RefreshStringExpressionEnds(root);
            }
        }

        private static void RefreshStringExpressionEnds(AST node) {
            if (node._fields.Count == 0) {
                return;
            }
            if (node is Expr {
                    value: Constant {
                        value: string,
                        end_lineno: int endLine,
                        end_col_offset: int endColumn
                    }
                } expression) {
                expression.SetEndLocation(endLine, endColumn);
            }
            foreach (object field in node._fields) {
                if (field is not string fieldName
                    || !node.TryGetFieldValue(
                        fieldName,
                        out object value)) {
                    continue;
                }
                if (value is AST child) {
                    RefreshStringExpressionEnds(child);
                } else if (value is IEnumerable sequence
                    && value is not string) {
                    foreach (object item in sequence) {
                        if (item is AST itemNode) {
                            RefreshStringExpressionEnds(itemNode);
                        }
                    }
                }
            }
        }

        private static void AddChildNodes(
            AST node,
            Stack<AST> pending) {
            foreach (object field in node._fields) {
                if (field is not string fieldName
                    || !node.TryGetFieldValue(
                        fieldName,
                        out object value)) {
                    continue;
                }
                if (value is AST child) {
                    pending.Push(child);
                } else if (value is IEnumerable sequence
                    && value is not string) {
                    foreach (object item in sequence) {
                        if (item is AST itemNode) {
                            pending.Push(itemNode);
                        }
                    }
                }
            }
        }

        private static int[] GetSourceLineStarts(
            string source) {
            var lineStarts = new List<int> { 0 };
            for (int index = 0;
                index < source.Length;
                index++) {
                if (source[index] == '\n') {
                    lineStarts.Add(index + 1);
                }
            }
            return lineStarts.ToArray();
        }

        private static void SetUtf8End(
            AST ast,
            int endIndex) {
            if (_conversionGlobalParent is null
                || _conversionSource is null
                || endIndex < 0
                || endIndex > _conversionSource.Length) {
                return;
            }

            SourceLocation end = _conversionGlobalParent
                .IndexToLocation(endIndex);
            if (_conversionSourceIsAscii) {
                ast.SetEndLocation(
                    end.Line,
                    end.Column - 1);
                return;
            }
            int lineStart = endIndex;
            while (lineStart > 0
                && _conversionSource[lineStart - 1] != '\n') {
                lineStart--;
            }
            int byteColumn = Encoding.UTF8.GetByteCount(
                _conversionSource.AsSpan(
                    lineStart,
                    endIndex - lineStart));
            ast.SetEndLocation(
                end.Line,
                byteColumn);
        }

        private static bool HasUnicodeStringPrefix(
            CompilerExpression source) {
            if (_conversionSource is null
                || source.StartIndex < 0) {
                return false;
            }
            int index = source.StartIndex;
            while (index < _conversionSource.Length
                && char.IsLetter(_conversionSource[index])) {
                if (_conversionSource[index] is 'u' or 'U') {
                    return true;
                }
                index++;
            }
            return false;
        }

        private static int? FindSingleStringLiteralEnd(
            CompilerExpression source) {
            if (_conversionSource is null
                || source.StartIndex < 0
                || source.StartIndex >= _conversionSource.Length) {
                return null;
            }

            int quoteIndex = source.StartIndex;
            while (quoteIndex < _conversionSource.Length
                && char.IsLetter(_conversionSource[quoteIndex])) {
                quoteIndex++;
            }
            if (quoteIndex >= _conversionSource.Length
                || _conversionSource[quoteIndex] is not ('\'' or '"')) {
                return null;
            }

            char quote = _conversionSource[quoteIndex];
            bool triple = quoteIndex + 2 < _conversionSource.Length
                && _conversionSource[quoteIndex + 1] == quote
                && _conversionSource[quoteIndex + 2] == quote;
            int quoteLength = triple ? 3 : 1;
            int end = quoteIndex + quoteLength;
            while (end < _conversionSource.Length) {
                if (_conversionSource[end] == '\\') {
                    end += 2;
                    continue;
                }
                if (_conversionSource[end] == quote
                    && (!triple
                        || end + 2 < _conversionSource.Length
                        && _conversionSource[end + 1] == quote
                        && _conversionSource[end + 2] == quote)) {
                    end += quoteLength;
                    int next = end;
                    while (next < _conversionSource.Length
                        && char.IsWhiteSpace(_conversionSource[next])) {
                        next++;
                    }
                    if (next < _conversionSource.Length
                        && _conversionSource[next] == '\\') {
                        return null;
                    }
                    if (next < _conversionSource.Length
                        && (_conversionSource[next] is '\'' or '"'
                            || char.IsLetter(_conversionSource[next])
                                && next + 1 < _conversionSource.Length
                                && _conversionSource[next + 1]
                                    is '\'' or '"')) {
                        return null;
                    }
                    return end;
                }
                end++;
            }
            return null;
        }

        internal static void SetKeywordLocation(
            keyword target,
            CompilerKeyword source) {
            target.SetSourceLocation(source);
            if (source.Name is not null
                || _conversionSource is null
                || source.Expression.StartIndex < 2) {
                return;
            }

            int searchStart = Math.Max(
                0,
                source.Expression.StartIndex - 4);
            int marker = _conversionSource.LastIndexOf(
                "**",
                source.Expression.StartIndex - 1,
                source.Expression.StartIndex - searchStart,
                StringComparison.Ordinal);
            if (marker < 0) {
                return;
            }

            target.SetSourceSpan(marker, source.EndIndex);
        }

        private static int? FindYieldFromListStart(
            CompilerExpression source) {
            if (_conversionSource is null
                || source.StartIndex < 0
                || source.EndIndex > _conversionSource.Length) {
                return null;
            }

            int searchEnd = Math.Min(
                source.EndIndex,
                source.StartIndex + "yield from ".Length + 1);
            int listStart = _conversionSource.IndexOf(
                '[',
                source.StartIndex,
                Math.Max(0, searchEnd - source.StartIndex));
            if (listStart < 0) {
                return null;
            }

            string prefix = _conversionSource.Substring(
                source.StartIndex,
                listStart - source.StartIndex).Trim();
            return prefix == "yield from"
                ? listStart
                : null;
        }

        private static void SetContainerEnd(
            AST container,
            PythonList preferred,
            PythonList fallback) {
            PythonList selected = preferred.Count > 0
                ? preferred
                : fallback;
            if (selected.Count == 0
                || selected[selected.Count - 1] is not AST last
                || last.end_lineno is not int endLine
                || last.end_col_offset is not int endColumn) {
                return;
            }
            container.SetEndLocation(
                endLine,
                endColumn);
        }

        private static bool TryFindKeywordStart(
            int nodeStart,
            string keyword,
            out int keywordStart) {
            keywordStart = -1;
            if (_conversionSource is null || nodeStart < 0) {
                return false;
            }

            int searchStart = Math.Max(
                0,
                nodeStart - keyword.Length - 16);
            int candidate = _conversionSource.LastIndexOf(
                keyword,
                Math.Min(nodeStart, _conversionSource.Length - 1),
                nodeStart - searchStart + 1,
                StringComparison.Ordinal);
            if (candidate < searchStart) {
                return false;
            }

            for (int i = candidate + keyword.Length;
                i < nodeStart;
                i++) {
                if (!char.IsWhiteSpace(_conversionSource[i])) {
                    return false;
                }
            }

            keywordStart = candidate;
            return true;
        }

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

            int cursor = contentStart;
            for (int i = 0; i < expression.Values.Count; i++) {
                if (converted.values[i] is Constant text
                    && expression.Values[i] is IronPython.Compiler.Ast.ConstantExpression constant
                    && constant.Value is string literal) {
                    text.SetSourceSpan(
                        constant.StartIndex,
                        constant.EndIndex);
                    cursor = constant.EndIndex;
                    continue;
                }

                if (expression.Values[i] is not CompilerFormattedValue formatted
                    || converted.values[i] is not FormattedValue value) {
                    continue;
                }

                int braceStart = formatted.ValueOffset - 1;
                int braceEnd = FindClosingBrace(
                    expression,
                    braceStart);
                if (braceEnd < 0) {
                    continue;
                }
                value.SetSourceSpan(braceStart, braceEnd);
                cursor = braceEnd;
                bool multiline =
                    _conversionGlobalParent
                        .IndexToLocation(braceStart)
                        .Line
                    != _conversionGlobalParent
                        .IndexToLocation(braceEnd)
                        .Line;
                int expressionStart = braceStart + 1;
                while (expressionStart < braceEnd - 1
                    && char.IsWhiteSpace(
                        _conversionSource[expressionStart])) {
                    expressionStart++;
                }
                int expressionEnd = braceEnd - 1;
                while (expressionEnd > expressionStart
                    && char.IsWhiteSpace(
                        _conversionSource[expressionEnd - 1])) {
                    expressionEnd--;
                }
                if (multiline
                    && expressionStart < expressionEnd) {
                    value.value.SetSourceSpan(
                        expressionStart,
                        expressionEnd);
                    int search = expressionStart;
                    RepositionNames(
                        value.value,
                        expressionEnd,
                        ref search);
                }

                if (formatted.DebugText is not null
                    && i > 0
                    && converted.values[i - 1] is Constant debug) {
                    int debugStart =
                        formatted.ValueOffset;
                    debug.SetSourceSpan(
                        debugStart,
                        debugStart + formatted.DebugText.Length);
                }

                if (formatted.FormatOffset >= 0
                    && value.format_spec is JoinedStr formatSpec) {
                    int formatStart =
                        formatted.FormatOffset - 1;
                    int formatEnd =
                        formatted.FormatEndOffset;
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

        private static int FindClosingBrace(
            CompilerJoinedString expression,
            int braceStart) {
            if (_conversionSource is null
                || braceStart < 0
                || braceStart >= expression.EndIndex) {
                return -1;
            }

            int depth = 0;
            for (int i = braceStart; i < expression.EndIndex; i++) {
                switch (_conversionSource[i]) {
                    case '{':
                        depth++;
                        break;
                    case '}':
                        depth--;
                        if (depth == 0) {
                            return i + 1;
                        }
                        break;
                }
            }
            return -1;
        }

        private static void RepositionNames(
            AST node,
            int end,
            ref int search) {
            if (node is Name {
                    id: string name
                } nameNode) {
                int start = _conversionSource!.IndexOf(
                    name,
                    search,
                    end - search,
                    StringComparison.Ordinal);
                if (start >= 0) {
                    nameNode.SetSourceSpan(
                        start,
                        start + name.Length);
                    search = start + name.Length;
                }
                return;
            }

            foreach (object field in node._fields) {
                if (field is not string fieldName
                    || !node.TryGetFieldValue(
                        fieldName,
                        out object child)) {
                    continue;
                }
                if (child is AST childNode) {
                    RepositionNames(
                        childNode,
                        end,
                        ref search);
                } else if (child is IEnumerable sequence
                    && child is not string) {
                    foreach (object item in sequence) {
                        if (item is AST itemNode) {
                            RepositionNames(
                                itemNode,
                                end,
                                ref search);
                        }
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
                int expressionStart = braceStart + 1;
                while (expressionStart < braceEnd
                    && char.IsWhiteSpace(_conversionSource![expressionStart])) {
                    expressionStart++;
                }
                int expressionEnd = FindTemplateExpressionEnd(
                    expressionStart,
                    braceEnd);
                while (expressionEnd > expressionStart
                    && char.IsWhiteSpace(_conversionSource![expressionEnd - 1])) {
                    expressionEnd--;
                }
                value.value.SetSourceSpan(expressionStart, expressionEnd);
                int nameSearch = expressionStart;
                RepositionNames(
                    value.value,
                    expressionEnd,
                    ref nameSearch);

                if (interpolation.FormatStartIndex >= 0
                    && value.format_spec is JoinedStr formatSpec) {
                    int formatStart = FindTopLevelDelimiter(
                        expressionStart,
                        braceEnd,
                        ':');
                    if (formatStart < 0) {
                        formatStart = expressionEnd;
                    }
                    int formatEnd = braceEnd - 1;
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

        private static int FindTemplateExpressionEnd(
            int expressionStart,
            int braceEnd) {
            int depth = 0;
            bool inString = false;
            bool tripleString = false;
            char quote = default;
            for (int i = expressionStart; i < braceEnd - 1; i++) {
                char ch = _conversionSource![i];
                if (inString) {
                    if (ch == '\\') {
                        i++;
                    } else if (ch == quote) {
                        if (tripleString
                            && i + 2 < braceEnd - 1
                            && _conversionSource[i + 1] == quote
                            && _conversionSource[i + 2] == quote) {
                            i += 2;
                            inString = false;
                            tripleString = false;
                        } else if (!tripleString) {
                            inString = false;
                        }
                    }
                    continue;
                }

                if (ch is '\'' or '"') {
                    inString = true;
                    quote = ch;
                    tripleString =
                        i + 2 < braceEnd - 1
                        && _conversionSource[i + 1] == quote
                        && _conversionSource[i + 2] == quote;
                    if (tripleString) i += 2;
                    continue;
                }

                if (ch is '(' or '[' or '{') {
                    depth++;
                } else if (ch is ')' or ']' or '}') {
                    if (ch == '}' && depth == 0) {
                        return i;
                    }
                    if (depth > 0) depth--;
                } else if (depth == 0
                    && (ch == ':'
                        || ch == '!'
                            && (i + 1 >= braceEnd - 1
                                || _conversionSource[i + 1] != '='))) {
                    return i;
                }
            }
            return braceEnd - 1;
        }

        private static int FindTopLevelDelimiter(
            int start,
            int end,
            char delimiter) {
            int depth = 0;
            bool inString = false;
            char quote = default;
            for (int i = start; i < end - 1; i++) {
                char ch = _conversionSource![i];
                if (inString) {
                    if (ch == '\\') i++;
                    else if (ch == quote) inString = false;
                    continue;
                }
                if (ch is '\'' or '"') {
                    inString = true;
                    quote = ch;
                } else if (ch is '(' or '[' or '{') {
                    depth++;
                } else if (ch is ')' or ']' or '}') {
                    if (depth > 0) depth--;
                } else if (depth == 0 && ch == delimiter) {
                    return i;
                }
            }
            return -1;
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
