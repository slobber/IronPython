// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;

using Microsoft.Scripting;

using IronPython.Compiler.Ast;
using IronPython.Runtime;
using IronPython.Runtime.Exceptions;

namespace IronPython.Compiler {
    public partial class Parser {
        private const int MatchLookaheadLimit = 256;

        // match_stmt: "match" subject_expr ':' NEWLINE INDENT case_block+ DEDENT
        // subject_expr:
        //     | star_named_expression ',' star_named_expressions? [',']
        //     | named_expression
        private bool IsMatchStatementStart() {
            if (_lookahead.Token is not NameToken { Name: "match" }) {
                return false;
            }

            int depth = 0;
            for (int offset = 1; offset < MatchLookaheadLimit; offset++) {
                TokenWithSpan lookahead = PeekLookahead(offset);
                TokenKind kind = lookahead.Token.Kind;

                if (depth == 0) {
                    if (kind == TokenKind.Colon) {
                        return IsMatchSuiteColon(offset + 1);
                    }

                    if (kind is TokenKind.NewLine
                        or TokenKind.EndOfFile) {
                        return PeekLookahead(1).Token.Kind
                            is TokenKind.Name
                                or TokenKind.Constant
                                or TokenKind.LeftBracket
                                or TokenKind.LeftBrace;
                    }
                    if (kind is TokenKind.Assign
                        or TokenKind.Semicolon) {
                        return false;
                    }
                }

                if (kind is TokenKind.LeftParenthesis
                    or TokenKind.LeftBracket
                    or TokenKind.LeftBrace) {
                    depth++;
                } else if (kind is TokenKind.RightParenthesis
                    or TokenKind.RightBracket
                    or TokenKind.RightBrace) {
                    depth = Math.Max(0, depth - 1);
                }
            }

            return false;
        }

        private bool IsLooseMatchStatementStart() {
            if (_lookahead.Token is not NameToken { Name: "match" }) {
                return false;
            }
            TokenKind next = PeekLookahead(1).Token.Kind;
            return next is not (TokenKind.LeftParenthesis
                or TokenKind.Dot
                or TokenKind.Assign
                or TokenKind.Colon
                or TokenKind.Comma
                or TokenKind.NewLine
                or TokenKind.EndOfFile);
        }

        private bool IsMatchSuiteColon(int offset) {
            while (offset < MatchLookaheadLimit) {
                TokenKind kind = PeekLookahead(offset).Token.Kind;
                if (kind is TokenKind.NLToken or TokenKind.Comment) {
                    offset++;
                    continue;
                }

                return kind is TokenKind.NewLine or TokenKind.EndOfFile;
            }

            return PeekLookahead(1).Token.Kind
                is TokenKind.Name
                    or TokenKind.Constant
                    or TokenKind.LeftBracket
                    or TokenKind.LeftBrace;
        }

        private Statement ParseMatchStmt() {
            int start = _lookahead.Span.Start;
            NextToken();

            Expression subject = ParseMatchSubject();
            int header = GetEnd();
            MatchStatement result = ParseMatchSuite(start, subject);
            result.HeaderIndex = header;
            if (result.Cases.Count > 0) {
                result.SetLoc(_globalParent, start, result.Cases[^1].EndIndex);
            } else {
                result.SetLoc(_globalParent, start, GetEnd());
            }
            ValidateMatchStatement(result);
            return result;
        }

        private Expression ParseMatchSubject() {
            Expression first = PeekToken(TokenKind.Multiply)
                ? ParseStarExpr()
                : ParseNamedExprTest();
            if (!MaybeEat(TokenKind.Comma)) {
                return first;
            }

            List<Expression> expressions = new() { first };
            bool trailingComma = true;
            while (PeekToken().Kind is not (TokenKind.Colon or TokenKind.EndOfFile)) {
                expressions.Add(
                    PeekToken(TokenKind.Multiply)
                        ? ParseStarExpr()
                        : ParseNamedExprTest());
                trailingComma = MaybeEat(TokenKind.Comma);
                if (!trailingComma) {
                    break;
                }
            }

            return MakeTupleOrExpr(expressions, trailingComma, true);
        }

        private MatchStatement ParseMatchSuite(int matchStart, Expression subject) {
            int headerLine = _tokenizer.IndexToLocation(
                _lookahead.Span.Start).Line;
            if (!PeekToken(TokenKind.Colon)) {
                ReportSyntaxError(
                    PeekToken().Kind is TokenKind.NewLine
                        or TokenKind.EndOfFile
                        or TokenKind.Dedent
                        ? "expected ':'"
                        : "invalid syntax");
                MatchStatement invalid = new(subject, Array.Empty<MatchCase>());
                invalid.SetLoc(_globalParent, matchStart, GetEnd());
                return invalid;
            }
            NextToken();

            if (!MaybeEatNewLine()) {
                ReportSyntaxError("expected a newline after ':'");
                MatchStatement invalid = new(subject, Array.Empty<MatchCase>());
                invalid.SetLoc(_globalParent, matchStart, GetEnd());
                return invalid;
            }
            while (MaybeEat(TokenKind.NLToken)) {
            }

            if (!MaybeEat(TokenKind.Indent)) {
                ReportSyntaxError(
                    _lookahead.Span.Start,
                    _lookahead.Span.End,
                    BuildExpectedIndentationMessage(headerLine),
                    ErrorCodes.IndentationError);
                MatchStatement invalid = new(subject, Array.Empty<MatchCase>());
                invalid.SetLoc(_globalParent, matchStart, GetEnd());
                return invalid;
            }

            List<MatchCase> cases = new();
            while (!PeekToken(TokenKind.Dedent) && !PeekToken(TokenKind.EndOfFile)) {
                if (PeekToken() is NameToken { Name: "case" }) {
                    cases.Add(ParseMatchCase());
                } else {
                    ReportSyntaxError("invalid syntax");
                    ParseStmt();
                }

                while (MaybeEat(TokenKind.NLToken)) {
                }
            }

            int end = GetEnd();
            if (cases.Count == 0) {
                ReportSyntaxError(matchStart, end, "match statement must contain at least one case");
            }
            MaybeEat(TokenKind.Dedent);

            MatchStatement result = new(subject, cases.ToArray());
            result.SetLoc(_globalParent, matchStart, end);
            return result;
        }

        // case_block: "case" patterns [guard] ':' block
        // patterns: sequence_pattern | as_pattern
        // guard: 'if' named_expression
        private MatchCase ParseMatchCase() {
            int start = _lookahead.Span.Start;
            NameToken caseToken = (NameToken)NextToken();
            if (caseToken.Name != "case") {
                ReportSyntaxError("expected 'case'");
            }

            Pattern pattern = ParseMatchCasePattern();
            Expression? guard = null;
            if (MaybeEat(TokenKind.KeywordIf)) {
                guard = ParseNamedExprTest();
            }

            int header = GetEnd();
            Statement body = ParseSuite();
            MatchCase matchCase = new(pattern, guard, body);
            matchCase.HeaderIndex = header;
            matchCase.SetLoc(_globalParent, start, body.EndIndex);
            return matchCase;
        }
    }
}
