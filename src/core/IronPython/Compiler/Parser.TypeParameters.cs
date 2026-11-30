// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System.Collections.Generic;

using IronPython.Compiler.Ast;
using IronPython.Runtime;
using Microsoft.Scripting;

using TypeParameterExpression = IronPython.Compiler.Ast.TypeParameterExpression;

namespace IronPython.Compiler {
    public partial class Parser {
        private bool IsTypeAliasStatementStart() {
            return _lookahead.Token is NameToken { Name: "type" }
                && PeekLookahead(1).Token.Kind == TokenKind.Name
                && PeekLookahead(2).Token.Kind
                    is TokenKind.LeftBracket or TokenKind.Assign;
        }

        // type_alias_stmt: "type" NAME [type_param_seq] "=" expression
        private Statement ParseTypeAliasStmt() {
            RequireFeatureVersion(12, "type parameter syntax");
            int start = _lookahead.Span.Start;
            NextToken();

            int nameStart = _lookahead.Span.Start;
            string name = ReadName();
            CheckReservedBinding(name);
            int nameEnd = GetEnd();
            IReadOnlyList<TypeParameterExpression> typeParameters =
                PeekToken(TokenKind.LeftBracket)
                    ? ParseTypeParameterList()
                    : System.Array.Empty<TypeParameterExpression>();

            Eat(TokenKind.Assign);
            Expression value;
            _inTypeParameterExpression++;
            try {
                value = ParseInAnnotationScope(ParseTest);
            } finally {
                _inTypeParameterExpression--;
            }
            ValidateTypeParameterExpression(
                value,
                "type alias");

            TypeAliasStatement result = new(
                name ?? string.Empty,
                typeParameters,
                value);
            result.NameStartIndex = nameStart;
            result.NameEndIndex = nameEnd;
            result.QualName = GetQualifiedName(result.Name);
            result.Source = _sourceCode.Substring(
                value.StartIndex,
                value.EndIndex - value.StartIndex);
            result.SetLoc(_globalParent, start, GetEnd());
            return result;
        }

        // type_param_seq: "[" (type_param ",")+ "]"
        private IReadOnlyList<TypeParameterExpression> ParseTypeParameterList()
            => ParseInAnnotationScope(ParseTypeParameterListCore);

        private IReadOnlyList<TypeParameterExpression> ParseTypeParameterListCore() {
            RequireFeatureVersion(12, "type parameter syntax");
            Eat(TokenKind.LeftBracket);
            List<TypeParameterExpression> result = new();
            HashSet<string> names = new(System.StringComparer.Ordinal);

            while (!PeekToken(TokenKind.RightBracket)
                && !PeekToken(TokenKind.EndOfFile)) {
                TypeParameterExpression typeParameter = ParseTypeParameter();
                if (typeParameter.Name.Length > 0) {
                    if (!names.Add(typeParameter.Name)) {
                        ReportSyntaxError(
                            $"duplicate type parameter '{typeParameter.Name}'");
                    }
                }
                result.Add(typeParameter);

                if (!MaybeEat(TokenKind.Comma)) {
                    break;
                }
            }

            if (result.Count == 0) {
                ReportSyntaxError("Type parameter list cannot be empty");
            }
            Eat(TokenKind.RightBracket);
            return result;
        }

        // type_param: ["*" | "**"] NAME [":" bound] ["=" default]
        private TypeParameterExpression ParseTypeParameter() {
            int start = _lookahead.Span.Start;
            string kind = "TypeVar";
            if (MaybeEat(TokenKind.Multiply)) {
                kind = "TypeVarTuple";
            } else if (MaybeEat(TokenKind.Power)) {
                kind = "ParamSpec";
            }

            string name = ReadName() ?? string.Empty;
            CheckReservedBinding(name);

            Expression? bound = null;
            IReadOnlyList<Expression>? constraints = null;
            string? constraintsSource = null;
            if (MaybeEat(TokenKind.Colon)) {
                Expression boundOrConstraints;
                _inTypeParameterExpression++;
                try {
                    boundOrConstraints = ParseTest();
                } finally {
                    _inTypeParameterExpression--;
                }
                Expression unwrapped = boundOrConstraints is ParenthesisExpression parenthesis
                    ? parenthesis.Expression
                    : boundOrConstraints;
                if (unwrapped is TupleExpression tuple) {
                    constraints = tuple.Items;
                    constraintsSource = GetSourceText(tuple.IndexSpan);
                } else {
                    bound = boundOrConstraints;
                }
                if (kind != "TypeVar") {
                    ReportSyntaxError(
                        "only type variables may have bounds");
                } else {
                    ValidateTypeParameterExpression(
                        boundOrConstraints,
                        constraints is null
                            ? "TypeVar bound"
                            : "TypeVar constraint");
                }
            }

            Expression? defaultValue = null;
            if (MaybeEat(TokenKind.Assign)) {
                RequireFeatureVersion(
                    13,
                    "type parameter defaults");
                _inTypeParameterExpression++;
                try {
                    defaultValue = kind == "TypeVarTuple"
                        && PeekToken(TokenKind.Multiply)
                            ? new StarredExpression(ParseTestAfterStar())
                            : ParseTest();
                } finally {
                    _inTypeParameterExpression--;
                }
                ValidateTypeParameterExpression(
                    defaultValue,
                    kind switch {
                        "TypeVarTuple"
                            => "TypeVarTuple default",
                        "ParamSpec"
                            => "ParamSpec default",
                        _ => "TypeVar default",
                    });
            }

            TypeParameterExpression result = new(
                kind,
                name,
                bound,
                defaultValue,
                constraints,
                constraintsSource);
            result.SetLoc(_globalParent, start, GetEnd());
            return result;
        }

        private Expression ParseTestAfterStar() {
            Eat(TokenKind.Multiply);
            return ParseTest();
        }

        private void ValidateTypeParameterExpression(
            Expression expression,
            string context) {
            var finder = new InvalidTypeParameterExpressionFinder();
            expression.Walk(finder);
            if (finder.HasNamedExpression) {
                ReportSyntaxError(
                    $"named expression cannot be used within a {context}");
            } else if (finder.HasYieldExpression) {
                ReportSyntaxError(
                    $"yield expression cannot be used within a {context}");
            } else if (finder.HasAwaitExpression) {
                ReportSyntaxError(
                    $"await expression cannot be used within a {context}");
            }
        }

        private void ValidateGenericDefinitionBases(
            IEnumerable<Expression> bases) {
            foreach (Expression expression in bases) {
                var finder = new InvalidTypeParameterExpressionFinder();
                expression.Walk(finder);
                if (finder.HasNamedExpression) {
                    ReportSyntaxError(
                        "named expression cannot be used within the definition of a generic");
                } else if (finder.HasYieldExpression) {
                    ReportSyntaxError(
                        "yield expression cannot be used within the definition of a generic");
                } else if (finder.HasAwaitExpression) {
                    ReportSyntaxError(
                        "await expression cannot be used within the definition of a generic");
                } else {
                    continue;
                }
                return;
            }
        }

        private sealed class InvalidTypeParameterExpressionFinder
            : PythonWalker {
            public bool HasNamedExpression { get; private set; }
            public bool HasYieldExpression { get; private set; }
            public bool HasAwaitExpression { get; private set; }

            public override bool Walk(NamedExpression node) {
                HasNamedExpression = true;
                return false;
            }

            public override bool Walk(YieldExpression node) {
                HasYieldExpression = true;
                return false;
            }

            public override bool Walk(YieldFromExpression node) {
                HasYieldExpression = true;
                return false;
            }

            public override bool Walk(AwaitExpression node) {
                HasAwaitExpression = true;
                return false;
            }
        }

        private Expression DeferClassAnnotation(Expression expression) {
            if (_classes is null
                || _classes.Count == 0) {
                return expression;
            }

            string source = _sourceUnit.GetCode();
            if (expression.StartIndex < 0
                || expression.EndIndex > source.Length
                || expression.EndIndex <= expression.StartIndex) {
                return expression;
            }

            string annotation = source.Substring(
                expression.StartIndex,
                expression.EndIndex - expression.StartIndex);
            ClassDefinition currentClass = _classes.Peek();
            if (currentClass.TypeParameters.Count == 0
                && !ContainsIdentifier(annotation, currentClass.Name)) {
                return expression;
            }

            ConstantExpression deferred = new(annotation);
            deferred.SetLoc(_globalParent, expression.IndexSpan);
            return deferred;
        }

        private Expression DeferAnnotation(Expression expression) {
            // Annotation functions retain both the source expression and a
            // deferred evaluator. Materializing the expression as a string here
            // destroys the evaluator needed by VALUE and FORWARDREF formats.
            return expression;
        }

        private Expression StringizeAnnotation(Expression expression) {
            string source = _sourceUnit.GetCode();
            if (expression.StartIndex < 0
                || expression.EndIndex > source.Length
                || expression.EndIndex <= expression.StartIndex) {
                return expression;
            }
            ConstantExpression deferred = new(
                source.Substring(
                    expression.StartIndex,
                    expression.EndIndex - expression.StartIndex));
            deferred.SetLoc(_globalParent, expression.IndexSpan);
            return deferred;
        }

        private string GetSourceText(IndexSpan span) {
            string source = _sourceUnit.GetCode();
            if (span.Start < 0
                || span.End > source.Length
                || span.End <= span.Start) {
                return string.Empty;
            }
            return source.Substring(span.Start, span.Length);
        }

        private static bool ContainsIdentifier(
            string source,
            string identifier) {
            int index = 0;
            while ((index = source.IndexOf(identifier, index, System.StringComparison.Ordinal)) >= 0) {
                bool startsIdentifier = index == 0
                    || !IsIdentifierPart(source[index - 1]);
                int end = index + identifier.Length;
                bool endsIdentifier = end == source.Length
                    || !IsIdentifierPart(source[end]);
                if (startsIdentifier && endsIdentifier) {
                    return true;
                }
                index = end;
            }
            return false;
        }

        private static bool IsIdentifierPart(char value)
            => char.IsLetterOrDigit(value) || value == '_';
    }
}
