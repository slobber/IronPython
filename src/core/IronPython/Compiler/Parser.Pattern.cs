// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using IronPython.Compiler.Ast;
using IronPython.Runtime;

namespace IronPython.Compiler {
    public partial class Parser {
        private Pattern ParseMatchCasePattern() {
            int start = _lookahead.Span.Start;
            Pattern first = ParseMatchPattern();
            if (!MaybeEat(TokenKind.Comma)) {
                if (first is MatchStar) {
                    MatchSequence singleStar = new(new[] { first });
                    singleStar.SetLoc(_globalParent, start, first.EndIndex);
                    return singleStar;
                }
                return first;
            }

            List<Pattern> patterns = new() { first };
            bool trailingComma = true;
            while (PeekToken().Kind is not (TokenKind.Colon or TokenKind.KeywordIf)) {
                patterns.Add(ParseMatchPattern());
                trailingComma = MaybeEat(TokenKind.Comma);
                if (!trailingComma) {
                    break;
                }
            }

            MatchSequence sequence = new(patterns.ToArray());
            sequence.SetLoc(_globalParent, start, patterns[^1].EndIndex);
            return sequence;
        }

        // as_pattern: or_pattern ['as' NAME]
        // or_pattern: '|'.pattern_atom+
        private Pattern ParseMatchPattern() {
            int start = _lookahead.Span.Start;
            Pattern first = ParseMatchPatternAtom();
            Pattern pattern = first;
            if (MaybeEat(TokenKind.BitwiseOr)) {
                List<Pattern> alternatives = new() { first };
                do {
                    alternatives.Add(ParseMatchPatternAtom());
                } while (MaybeEat(TokenKind.BitwiseOr));

                MatchOr orPattern = new(alternatives.ToArray());
                orPattern.SetLoc(_globalParent, start, alternatives[^1].EndIndex);
                pattern = orPattern;
            }

            if (MaybeEat(TokenKind.KeywordAs)) {
                int captureStart = _lookahead.Span.Start;
                Expression target = ParsePatternDottedName();
                NameExpression? capture = null;
                if (target is NameExpression { Name: "_" }) {
                    ReportSyntaxError(
                        target.StartIndex,
                        target.EndIndex,
                        "cannot use '_' as a target");
                } else if (target is NameExpression targetName) {
                    capture = CreatePatternCapture(
                        targetName.Name,
                        captureStart);
                } else {
                    string message = target switch {
                        MemberExpression
                            => "cannot use attribute as pattern target",
                        TupleExpression
                            => "cannot use tuple as pattern target",
                        CallExpression
                            => "cannot use function call as pattern target",
                        _ => "cannot use expression as pattern target",
                    };
                    ReportSyntaxError(
                        target.StartIndex,
                        target.EndIndex,
                        message);
                }
                MatchAs asPattern = new(
                    pattern,
                    capture);
                asPattern.SetLoc(_globalParent, start, GetEnd());
                pattern = asPattern;
            }

            return pattern;
        }

        // pattern_atom:
        //     | literal_pattern
        //     | name_or_attr
        //     | '(' as_pattern ')'
        //     | '[' [sequence_pattern] ']'
        //     | '(' [sequence_pattern] ')'
        //     | '{' [items_pattern] '}'
        //     | name_or_attr '(' [pattern_arguments ','?] ')'
        private Pattern ParseMatchPatternAtom() {
            Pattern? literal = ParsePatternLiteral();
            if (literal is not null) {
                return literal;
            }

            switch (PeekToken().Kind) {
                case TokenKind.Name:
                    return ParsePatternNameOrClass();

                case TokenKind.Multiply:
                    return ParsePatternStar();

                case TokenKind.LeftBracket:
                    return ParseMatchSequencePattern(
                        TokenKind.LeftBracket,
                        TokenKind.RightBracket);

                case TokenKind.LeftParenthesis:
                    return ParseParenthesizedMatchPattern();

                case TokenKind.LeftBrace:
                    return ParseMatchMappingPattern();

                default:
                    int start = _lookahead.Span.Start;
                    ReportSyntaxError("invalid syntax");
                    MatchAs error = new(null, null);
                    error.SetLoc(_globalParent, start, _lookahead.Span.End);
                    NextToken();
                    return error;
            }
        }

        private Pattern ParsePatternNameOrClass() {
            int start = _lookahead.Span.Start;
            string? name = ReadPatternName(allowWildcard: true);
            if (name is null) {
                MatchAs error = new(null, null);
                error.SetLoc(_globalParent, start, GetEnd());
                return error;
            }

            Expression value = new NameExpression(name);
            value.SetLoc(_globalParent, start, GetEnd());

            while (MaybeEat(TokenKind.Dot)) {
                int attrStart = _lookahead.Span.Start;
                string? attr = ReadPatternName(allowWildcard: false);
                if (attr is null) {
                    break;
                }
                MemberExpression member = new(value, attr);
                member.SetLoc(_globalParent, start, GetEnd());
                value = member;
            }

            if (PeekToken(TokenKind.LeftParenthesis)) {
                return ParseMatchClassPattern(value, start);
            }

            if (value is MemberExpression) {
                MatchValue matchValue = new(value);
                matchValue.SetLoc(_globalParent, start, value.EndIndex);
                return matchValue;
            }

            MatchAs capture = new(
                null,
                name == "_"
                    ? null
                    : CreatePatternCapture(name, start));
            capture.SetLoc(_globalParent, start, value.EndIndex);
            return capture;
        }

        private Pattern ParseMatchSequencePattern(TokenKind open, TokenKind close) {
            int start = _lookahead.Span.Start;
            Eat(open);
            List<Pattern> patterns = new();
            bool trailingComma = false;
            while (!PeekToken(close) && !PeekToken(TokenKind.EndOfFile)) {
                patterns.Add(ParseMatchPattern());
                trailingComma = MaybeEat(TokenKind.Comma);
                if (!trailingComma) {
                    break;
                }
            }
            Eat(close);

            MatchSequence sequence = new(patterns.ToArray());
            sequence.SetLoc(_globalParent, start, GetEnd());
            return sequence;
        }

        private Pattern ParseParenthesizedMatchPattern() {
            int start = _lookahead.Span.Start;
            Eat(TokenKind.LeftParenthesis);
            if (MaybeEat(TokenKind.RightParenthesis)) {
                MatchSequence empty = new(Array.Empty<Pattern>());
                empty.SetLoc(_globalParent, start, GetEnd());
                return empty;
            }

            List<Pattern> patterns = new();
            bool trailingComma = false;
            while (!PeekToken(TokenKind.RightParenthesis)
                && !PeekToken(TokenKind.EndOfFile)) {
                patterns.Add(ParseMatchPattern());
                trailingComma = MaybeEat(TokenKind.Comma);
                if (!trailingComma) {
                    break;
                }
            }
            Eat(TokenKind.RightParenthesis);

            if (!trailingComma && patterns.Count == 1) {
                if (patterns[0] is MatchStar) {
                    ReportSyntaxError(
                        patterns[0].StartIndex,
                        patterns[0].EndIndex,
                        "invalid syntax");
                }
                patterns[0].SetLoc(_globalParent, start, GetEnd());
                return patterns[0];
            }

            MatchSequence sequence = new(patterns.ToArray());
            sequence.SetLoc(_globalParent, start, GetEnd());
            return sequence;
        }

        private Pattern ParseMatchMappingPattern() {
            int start = _lookahead.Span.Start;
            Eat(TokenKind.LeftBrace);
            List<Expression> keys = new();
            List<Pattern> patterns = new();
            NameExpression? rest = null;
            while (!PeekToken(TokenKind.RightBrace)
                && !PeekToken(TokenKind.EndOfFile)) {
                if (MaybeEat(TokenKind.Power)) {
                    if (rest is not null) {
                        ReportSyntaxError("invalid syntax: multiple mapping rest patterns");
                    }
                    int restStart = _lookahead.Span.Start;
                    if (_lookahead.Token is NameToken {
                            Name: "_"
                        }) {
                        NextToken();
                        ReportSyntaxError(
                            restStart,
                            GetEnd(),
                            "invalid syntax");
                        break;
                    }
                    string? restName = ReadPatternName(allowWildcard: false);
                    if (restName is not null) {
                        rest = CreatePatternCapture(restName, restStart);
                    }
                    if (MaybeEat(TokenKind.Comma)
                        && !PeekToken(TokenKind.RightBrace)) {
                        ReportSyntaxError(
                            "double star pattern must be the last (right-most) subpattern in the mapping pattern");
                    }
                    break;
                }

                keys.Add(ParsePatternMappingKey());
                Eat(TokenKind.Colon);
                patterns.Add(ParseMatchPattern());
                if (!MaybeEat(TokenKind.Comma)) {
                    break;
                }
            }
            Eat(TokenKind.RightBrace);

            MatchMapping mapping = new(keys.ToArray(), patterns.ToArray(), rest);
            mapping.SetLoc(_globalParent, start, GetEnd());
            return mapping;
        }

        private Pattern ParseMatchClassPattern(Expression cls, int start) {
            Eat(TokenKind.LeftParenthesis);
            List<Pattern> positional = new();
            List<string> keywordNames = new();
            List<Pattern> keywordPatterns = new();
            bool sawKeyword = false;

            while (!PeekToken(TokenKind.RightParenthesis)
                && !PeekToken(TokenKind.EndOfFile)) {
                int patternStart = _lookahead.Span.Start;
                string? keywordName = null;
                if (_lookahead.Token is NameToken
                    && PeekLookahead(1).Token.Kind == TokenKind.Assign) {
                    keywordName = ReadPatternAttributeName();
                    Eat(TokenKind.Assign);
                    sawKeyword = true;
                } else if (sawKeyword) {
                    if (!HasClosingGrouping(')')) {
                        ReportSyntaxError(
                            patternStart,
                            _lookahead.Span.End,
                            "'(' was never closed");
                    } else {
                        ReportSyntaxError(
                            patternStart,
                            _lookahead.Span.End,
                            "positional patterns follow keyword patterns");
                    }
                }

                Pattern pattern = ParseMatchPattern();
                if (keywordName is null) {
                    positional.Add(pattern);
                } else {
                    CheckReservedBinding(keywordName);
                    if (keywordNames.Contains(keywordName)) {
                        ReportSyntaxError(
                            patternStart,
                            GetEnd(),
                            $"attribute name repeated in class pattern: {keywordName}");
                    }
                    keywordNames.Add(keywordName);
                    keywordPatterns.Add(pattern);
                }

                if (!MaybeEat(TokenKind.Comma)) {
                    break;
                }
            }
            Eat(TokenKind.RightParenthesis);

            MatchClass matchClass = new(
                cls,
                positional.ToArray(),
                keywordNames.ToArray(),
                keywordPatterns.ToArray());
            matchClass.SetLoc(_globalParent, start, GetEnd());
            return matchClass;
        }

        private Pattern ParsePatternStar() {
            int start = _lookahead.Span.Start;
            Eat(TokenKind.Multiply);
            int captureStart = _lookahead.Span.Start;
            string? name = ReadPatternName(allowWildcard: true);
            MatchStar star = new(
                name is null or "_" ? null : CreatePatternCapture(name, captureStart));
            star.SetLoc(_globalParent, start, GetEnd());
            return star;
        }

        private Pattern? ParsePatternLiteral() {
            if (PeekToken().Kind is TokenKind.Add or TokenKind.Subtract) {
                return ParseSignedPatternLiteral();
            }

            if (PeekToken() is FormattedStringToken) {
                int formattedStart = _lookahead.Span.Start;
                NextToken();
                ReportSyntaxError(formattedStart, GetEnd(), "f-strings are not supported in patterns");
                MatchAs formattedError = new(null, null);
                formattedError.SetLoc(_globalParent, formattedStart, GetEnd());
                return formattedError;
            }

            if (PeekToken() is not ConstantValueToken) {
                return null;
            }

            int start = _lookahead.Span.Start;
            Token token = NextToken();
            if (token.Value is null or bool) {
                MatchSingleton singleton = new(token.Value);
                singleton.SetLoc(_globalParent, start, GetEnd());
                return singleton;
            }

            if (token.Value is string || token.Value is Bytes) {
                Expression value = FinishPatternValue(token, start);
                if (value is ErrorExpression) {
                    MatchAs stringError = new(null, null);
                    stringError.SetLoc(_globalParent, start, GetEnd());
                    return stringError;
                }
                return CreateMatchValue(value, start);
            }

            if (IsNumericValue(token.Value)) {
                Expression value = new ConstantExpression(token.Value);
                value.SetLoc(_globalParent, start, GetEnd());
                value = FinishComplexPatternLiteral(value, start);
                return CreateMatchValue(value, start);
            }

            ReportSyntaxError(start, GetEnd(), "invalid pattern literal");
            MatchAs error = new(null, null);
            error.SetLoc(_globalParent, start, GetEnd());
            return error;
        }

        private Pattern ParseSignedPatternLiteral() {
            int start = _lookahead.Span.Start;
            bool negative = PeekToken(TokenKind.Subtract);
            NextToken();
            if (PeekToken() is not ConstantValueToken
                || PeekToken().Value is not { } numeric
                || !IsNumericValue(numeric)) {
                ReportSyntaxError("invalid numeric pattern");
                MatchAs error = new(null, null);
                error.SetLoc(_globalParent, start, GetEnd());
                return error;
            }

            int constantStart = _lookahead.Span.Start;
            NextToken();
            Expression constant = new ConstantExpression(numeric);
            constant.SetLoc(_globalParent, constantStart, GetEnd());
            Expression value = new UnaryExpression(
                negative ? PythonOperator.Negate : PythonOperator.Pos,
                constant);
            value.SetLoc(_globalParent, start, GetEnd());
            value = FinishComplexPatternLiteral(value, start);
            return CreateMatchValue(value, start);
        }

        private Expression ParsePatternMappingKey() {
            int start = _lookahead.Span.Start;
            if (PeekToken().Kind is TokenKind.Add or TokenKind.Subtract) {
                bool negative = PeekToken(TokenKind.Subtract);
                NextToken();
                if (PeekToken() is not ConstantValueToken {
                        Value: { } numeric
                    }
                    || !IsNumericValue(numeric)) {
                    ReportSyntaxError("mapping pattern keys may only be literals or attribute lookups");
                    Expression error = new ErrorExpression();
                    error.SetLoc(_globalParent, start, GetEnd());
                    return error;
                }
                int constantStart = _lookahead.Span.Start;
                NextToken();
                Expression constant = new ConstantExpression(numeric);
                constant.SetLoc(_globalParent, constantStart, GetEnd());
                Expression signed = new UnaryExpression(
                    negative ? PythonOperator.Negate : PythonOperator.Pos,
                    constant);
                signed.SetLoc(_globalParent, start, GetEnd());
                return FinishComplexPatternLiteral(signed, start);
            }

            if (PeekToken() is ConstantValueToken) {
                Token token = NextToken();
                Expression value = FinishPatternValue(token, start);
                return FinishComplexPatternLiteral(value, start);
            }

            if (PeekToken().Kind == TokenKind.Name) {
                Expression result = ParsePatternDottedName();
                if (result is MemberExpression) {
                    return result;
                }
            }

            ReportSyntaxError(start, _lookahead.Span.End, "mapping pattern keys may only be literals or attribute lookups");
            Expression invalid = new ErrorExpression();
            invalid.SetLoc(_globalParent, start, _lookahead.Span.End);
            if (!PeekToken(TokenKind.Colon)) {
                NextToken();
            }
            return invalid;
        }

        private Expression ParsePatternDottedName() {
            int start = _lookahead.Span.Start;
            string? name = ReadPatternName(allowWildcard: false) ?? "_";
            Expression value = new NameExpression(name);
            value.SetLoc(_globalParent, start, GetEnd());
            while (MaybeEat(TokenKind.Dot)) {
                string? attr = ReadPatternName(allowWildcard: false);
                if (attr is null) {
                    break;
                }
                MemberExpression member = new(value, attr);
                member.SetLoc(_globalParent, start, GetEnd());
                value = member;
            }
            return value;
        }

        private Expression FinishPatternValue(Token token, int start) {
            if (token is FormattedStringToken) {
                ReportSyntaxError(start, GetEnd(), "f-strings are not supported in patterns");
                ErrorExpression error = new();
                error.SetLoc(_globalParent, start, GetEnd());
                return error;
            }

            if (token.Value is string) {
                Expression value = FinishJoinedString(token, start);
                if (PeekToken() is FormattedStringToken
                    || value is not ConstantExpression) {
                    ReportSyntaxError(start, GetEnd(), "f-strings are not supported in patterns");
                    ErrorExpression error = new();
                    error.SetLoc(_globalParent, start, GetEnd());
                    return error;
                }
                value.SetLoc(_globalParent, start, GetEnd());
                return value;
            }

            ConstantExpression constant = new(token.Value);
            constant.SetLoc(_globalParent, start, GetEnd());
            return constant;
        }

        private Expression FinishComplexPatternLiteral(Expression left, int start) {
            if (PeekToken().Kind is not (TokenKind.Add or TokenKind.Subtract)
                || PeekLookahead(1).Token.Value is not Complex) {
                return left;
            }

            if (!IsRealPatternNumber(left)) {
                ReportSyntaxError(
                    start,
                    PeekLookahead(1).Span.End,
                    "real number required in complex literal");
                return left;
            }

            bool add = PeekToken(TokenKind.Add);
            NextToken();
            int rightStart = _lookahead.Span.Start;
            object value = NextToken().Value;
            Expression right = new ConstantExpression(value);
            right.SetLoc(_globalParent, rightStart, GetEnd());
            BinaryExpression result = new(
                add ? PythonOperator.Add : PythonOperator.Subtract,
                left,
                right);
            result.SetLoc(_globalParent, start, GetEnd());
            return result;
        }

        private MatchValue CreateMatchValue(Expression value, int start) {
            MatchValue result = new(value);
            result.SetLoc(_globalParent, start, GetEnd());
            return result;
        }

        private NameExpression CreatePatternCapture(string name, int start) {
            CheckReservedBinding(name);
            NameExpression capture = new(name);
            capture.SetLoc(_globalParent, start, GetEnd());
            return capture;
        }

        private bool HasClosingGrouping(char close) {
            return _sourceCode.IndexOf(
                close,
                _lookahead.Span.End) >= 0;
        }

        private string? ReadPatternName(bool allowWildcard) {
            if (_lookahead.Token is not NameToken nameToken) {
                ReportSyntaxError("expected a name");
                return null;
            }

            NextToken();
            if (!allowWildcard && nameToken.Name == "_") {
                ReportSyntaxError(
                    _token.Span.Start,
                    _token.Span.End,
                    "cannot use '_' here");
            }
            return FixName(nameToken.Name);
        }

        private string? ReadPatternAttributeName() {
            if (_lookahead.Token is not NameToken nameToken) {
                ReportSyntaxError("expected an attribute name");
                return null;
            }

            NextToken();
            return nameToken.Name;
        }

        private static bool IsRealPatternNumber(Expression value) {
            if (value is UnaryExpression unary) {
                value = unary.Expression;
            }
            return value is ConstantExpression {
                Value: int or long or double or BigInteger or decimal
            };
        }

        private static bool IsNumericValue(object value) {
            return value is int
                or long
                or double
                or BigInteger
                or Complex
                or decimal;
        }
    }
}
