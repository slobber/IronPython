// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using IronPython.Compiler;
using IronPython.Runtime;
using IronPython.Runtime.Exceptions;
using IronPython.Runtime.Operations;
using IronPython.Runtime.Types;

using Microsoft.Scripting;
using Microsoft.Scripting.Runtime;

using CompilerToken = IronPython.Compiler.Token;
using TokenKind = IronPython.Compiler.TokenKind;

namespace IronPython.Modules {
    public sealed partial class TokenizerIter {
        private static TokenizerIter CreateCore(
            CodeContext context,
            string source,
            bool extraTokens) {
            SourceUnit sourceUnit = context.LanguageContext.CreateSnippet(
                source,
                "<string>",
                SourceCodeKind.Statements);
            Tokenizer tokenizer = new();
            tokenizer.Initialize(sourceUnit);

            string[] lines = SplitLines(source);
            List<PythonTuple> tokens = new();
            var brackets = new Stack<(TokenKind Kind, IndexSpan Span)>();
            int lastCodeLine = 0;
            int lastCodeColumn = 0;
            int ignoredIndentLevels = 0;
            int suiteColonLine = 0;
            bool pendingIndent = false;
            int syntheticIndentLevels = 0;
            IndexSpan? previousNumericSpan = null;
            while (true) {
                CompilerToken token = tokenizer.GetNextToken();
                if (token.Kind == TokenKind.Error && !extraTokens) {
                    ThrowSyntaxError(sourceUnit, tokenizer, tokenizer.TokenSpan, token.Image);
                }
                if (token.Kind == TokenKind.Indent) {
                    if (IsIgnorableLine(
                            source,
                            lines,
                            tokenizer,
                            tokenizer.TokenSpan.End)
                        && suiteColonLine == 0) {
                        ignoredIndentLevels++;
                    } else {
                        pendingIndent = true;
                    }
                    continue;
                }
                if (token is FormattedStringToken formatted) {
                    AppendSkippedPhysicalNewlines(
                        tokens,
                        lines,
                        extraTokens,
                        tokenizer.IndexToLocation(
                            tokenizer.TokenSpan.Start).Line,
                        brackets.Count > 0);
                    FlushPendingIndent(
                        tokens,
                        lines,
                        tokenizer,
                        tokenizer.TokenSpan.Start,
                        ref pendingIndent,
                        extraTokens);
                    FormattedStringTokenBuilder.Append(
                        context,
                        tokenizer,
                        source,
                        lines,
                        tokens,
                        extraTokens,
                        formatted,
                        tokenizer.TokenSpan);
                    RememberCodeEnd(tokens, ref lastCodeLine, ref lastCodeColumn);
                    continue;
                }

                int bracketDepthBefore = brackets.Count;
                TrackBracket(
                    sourceUnit,
                    tokenizer,
                    brackets,
                    token,
                    strict: !extraTokens);
                if (token.Kind == TokenKind.EndOfFile) {
                    if (!extraTokens && brackets.Count > 0) {
                        ThrowSyntaxError(
                            sourceUnit,
                            tokenizer,
                            brackets.Peek().Span,
                            "unexpected EOF while parsing");
                    }

                    FlushPendingIndent(
                        tokens,
                        lines,
                        tokenizer,
                        tokenizer.TokenSpan.Start,
                        ref pendingIndent,
                        extraTokens,
                        lastCodeLine);
                    AppendSkippedPhysicalNewlines(
                        tokens,
                        lines,
                        extraTokens,
                        lines.Length + 1,
                        brackets.Count > 0);
                    if (extraTokens && NeedsSyntheticNewline(tokens, source)) {
                        AddSyntheticNewline(
                            tokens,
                            lines,
                            lastCodeLine,
                            lastCodeColumn);
                    }
                    while (syntheticIndentLevels-- > 0) {
                        AddSyntheticDedent(
                            tokens,
                            lines,
                            source,
                            extraTokens);
                    }
                    AddEndMarker(tokens, lines, extraTokens);
                    break;
                }

                IndexSpan span = tokenizer.TokenSpan;
                bool isBlankNewline = token.Kind == TokenKind.NewLine
                    && IsIgnorableLine(
                        source,
                        lines,
                        tokenizer,
                        span.Start);
                bool isCommentNewline = token.Kind == TokenKind.NewLine
                    && IsCommentOnlyLine(
                        source,
                        lines,
                        tokenizer,
                        span.Start);
                if (isBlankNewline && !extraTokens) {
                    continue;
                }
                if (token.Kind == TokenKind.Dedent
                    && ignoredIndentLevels > 0) {
                    ignoredIndentLevels--;
                    continue;
                }
                int tokenType = GetTokenType(token, extraTokens);
                if (isBlankNewline || isCommentNewline) {
                    tokenType = 66;
                } else if (extraTokens
                    && bracketDepthBefore > 0
                    && token.Kind == TokenKind.NewLine) {
                    tokenType = 66;
                }
                if (!extraTokens && tokenType == 66) {
                    continue;
                }
                if (!extraTokens && tokenType == 65) {
                    continue;
                }

                if (token.Kind is not (
                    TokenKind.NewLine
                    or TokenKind.NLToken
                    or TokenKind.Comment
                    or TokenKind.Dedent)) {
                    AppendSkippedPhysicalNewlines(
                        tokens,
                        lines,
                        extraTokens,
                        tokenizer.IndexToLocation(span.Start).Line,
                        bracketDepthBefore > 0);
                    FlushPendingIndent(
                        tokens,
                        lines,
                        tokenizer,
                        span.Start,
                        ref pendingIndent,
                        extraTokens);
                }

                string image = span.Length > 0
                    && span.Start >= 0
                    && span.End <= source.Length
                    ? source.Substring(span.Start, span.Length)
                    : token.Image;
                if (tokenType == 2) {
                    if ((!NumericLiteralValidator.IsValid(image)
                            && !(extraTokens
                                && NumericLiteralValidator
                                    .IsLegacyLeadingZeroInteger(image)))
                        || previousNumericSpan?.End == span.Start) {
                        ThrowSyntaxError(
                            sourceUnit,
                            tokenizer,
                            span,
                            "invalid numerical literal");
                    }
                    previousNumericSpan = span;
                } else {
                    previousNumericSpan = null;
                }
                int startIndex = span.Start;
                int endIndex = span.End;
                if (token.Kind == TokenKind.Comment) {
                    image = image.TrimEnd(' ', '\t', '\f');
                    endIndex = startIndex + image.Length;
                } else if (token.Kind is TokenKind.NewLine
                    or TokenKind.NLToken
                    or TokenKind.Dedent) {
                    image = string.Empty;
                    endIndex = startIndex;
                }

                SourceLocation start = tokenizer.IndexToLocation(startIndex);
                SourceLocation end = tokenizer.IndexToLocation(endIndex);
                int startLine = start.Line;
                int startColumn = Math.Max(0, start.Column - 1);
                int endLine = end.Line;
                int endColumn = Math.Max(0, end.Column - 1);
                startColumn = ToPythonColumn(
                    lines,
                    startLine,
                    startColumn);
                endColumn = ToPythonColumn(
                    lines,
                    endLine,
                    endColumn);
                if (token.Kind is TokenKind.NewLine or TokenKind.NLToken) {
                    endLine = startLine;
                    if (extraTokens) {
                        int physicalNewline = FindPhysicalNewlineIndex(
                            source,
                            lines,
                            startLine);
                        if (physicalNewline >= 0) {
                            startIndex = physicalNewline;
                            string lineText = lines[startLine - 1];
                            int contentEnd = lineText.Length;
                            while (contentEnd > 0
                                && lineText[contentEnd - 1] is '\n' or '\r') {
                                contentEnd--;
                            }
                            startColumn = ToPythonColumn(
                                lines,
                                startLine,
                                contentEnd);
                            endColumn = startColumn;
                        }
                        MatchNewlineSequence(
                            source,
                            startIndex,
                            ref image,
                            ref endColumn);
                    } else {
                        endColumn = startColumn;
                    }
                } else if (token.Kind == TokenKind.Dedent) {
                    startLine = endLine = FindNextCodeLine(
                        source,
                        lines,
                        tokenizer,
                        lastCodeLine + 1,
                        lastCodeLine);
                    if (extraTokens && startLine == lastCodeLine) {
                        startLine = endLine = lines.Length + 1;
                    }
                    startColumn = endColumn = extraTokens
                        ? GetIndentColumn(lines, startLine)
                        : -1;
                }
                if (tokens.Count == 0
                    && startLine == 1
                    && startColumn > 0) {
                    AppendIndentToken(
                        tokens,
                        lines,
                        1,
                        extraTokens);
                    syntheticIndentLevels++;
                }
                string line = startLine > 0 && startLine <= lines.Length
                    ? lines[startLine - 1]
                    : string.Empty;
                AppendSkippedPhysicalNewlines(
                    tokens,
                    lines,
                    extraTokens,
                    startLine,
                    bracketDepthBefore > 0);
                tokens.Add(
                    PythonTuple.MakeTuple(
                        tokenType,
                        image,
                        PythonTuple.MakeTuple(startLine, startColumn),
                        PythonTuple.MakeTuple(endLine, endColumn),
                        line));
                if (token.Kind is not (
                    TokenKind.NewLine
                    or TokenKind.NLToken
                    or TokenKind.Indent
                    or TokenKind.Dedent)) {
                    lastCodeLine = endLine;
                    lastCodeColumn = endColumn;
                }
                if (token.Kind == TokenKind.Colon && brackets.Count == 0) {
                    suiteColonLine = endLine;
                } else if (suiteColonLine > 0
                        && endLine >= suiteColonLine
                        && token.Kind is not (
                            TokenKind.NewLine
                            or TokenKind.NLToken
                            or TokenKind.Comment
                            or TokenKind.Dedent)) {
                    suiteColonLine = 0;
                }
            }

            return new TokenizerIter(tokens.ToArray());
        }

    }
}
