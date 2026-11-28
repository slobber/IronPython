// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Numerics;

using IronPython.Runtime;
using IronPython.Runtime.Operations;

namespace IronPython.Modules {
    internal static class AstOptimizer {
        [ThreadStatic]
        private static bool _optimizedAst;

        internal static void Optimize(
            _ast.AST root,
            int optimizeLevel,
            bool optimizedAst = false) {
            bool previous = _optimizedAst;
            _optimizedAst = optimizedAst;
            try {
                Visit(
                    root,
                    DefaultContext.Default,
                    optimizeLevel);
            } finally {
                _optimizedAst = previous;
            }
        }

        private static void Visit(
            _ast.AST node,
            CodeContext context,
            int optimizeLevel) {
            if (node is _ast.Match match) {
                foreach (object matchCaseObject in match.cases) {
                    if (matchCaseObject is _ast.match_case matchCase) {
                        matchCase.pattern = OptimizePattern(
                            matchCase.pattern,
                            context,
                            optimizeLevel);
                    }
                }
            }

            foreach (object fieldNameObject in node._fields) {
                if (fieldNameObject is not string fieldName
                    || !PythonOps.TryGetBoundAttr(
                        context,
                        node,
                        fieldName,
                        out object? value)) {
                    continue;
                }

                if (value is _ast.expr expression) {
                    _ast.expr replacement =
                        OptimizeExpression(
                            expression,
                            context,
                            optimizeLevel);
                    if (!ReferenceEquals(replacement, expression)) {
                        PythonOps.SetAttr(
                            context,
                            node,
                            fieldName,
                            replacement);
                    }
                    Visit(
                        replacement,
                        context,
                        optimizeLevel);
                } else if (value is PythonList list) {
                    for (int i = 0; i < list.Count; i++) {
                        if (list[i] is _ast.expr item) {
                            _ast.expr replacement =
                                OptimizeExpression(
                                    item,
                                    context,
                                    optimizeLevel);
                            list[i] = replacement;
                            Visit(
                                replacement,
                                context,
                                optimizeLevel);
                        } else if (list[i] is _ast.AST child) {
                            Visit(
                                child,
                                context,
                                optimizeLevel);
                        }
                    }
                } else if (value is _ast.AST child) {
                    Visit(
                        child,
                        context,
                        optimizeLevel);
                }
            }

            if (optimizeLevel >= 2) {
                RemoveDocstring(node);
            }
        }

        private static _ast.pattern OptimizePattern(
            _ast.pattern pattern,
            CodeContext context,
            int optimizeLevel) {
            switch (pattern) {
                case _ast.MatchValue matchValue:
                    matchValue.value = OptimizeExpression(
                        matchValue.value,
                        context,
                        optimizeLevel);
                    break;
                case _ast.MatchMapping matchMapping:
                    for (int i = 0; i < matchMapping.keys.Count; i++) {
                        if (matchMapping.keys[i] is _ast.expr key) {
                            matchMapping.keys[i] = OptimizeExpression(
                                key,
                                context,
                                optimizeLevel);
                        }
                    }
                    for (int i = 0; i < matchMapping.patterns.Count; i++) {
                        if (matchMapping.patterns[i] is _ast.pattern child) {
                            matchMapping.patterns[i] =
                                OptimizePattern(
                                    child,
                                    context,
                                    optimizeLevel);
                        }
                    }
                    break;
                case _ast.MatchSequence matchSequence:
                    for (int i = 0; i < matchSequence.patterns.Count; i++) {
                        if (matchSequence.patterns[i] is _ast.pattern child) {
                            matchSequence.patterns[i] =
                                OptimizePattern(
                                    child,
                                    context,
                                    optimizeLevel);
                        }
                    }
                    break;
                case _ast.MatchClass matchClass:
                    for (int i = 0; i < matchClass.patterns.Count; i++) {
                        if (matchClass.patterns[i] is _ast.pattern child) {
                            matchClass.patterns[i] =
                                OptimizePattern(
                                    child,
                                    context,
                                    optimizeLevel);
                        }
                    }
                    for (int i = 0; i < matchClass.kwd_patterns.Count; i++) {
                        if (matchClass.kwd_patterns[i] is _ast.pattern child) {
                            matchClass.kwd_patterns[i] =
                                OptimizePattern(
                                    child,
                                    context,
                                    optimizeLevel);
                        }
                    }
                    break;
                case _ast.MatchAs matchAs when matchAs.pattern is not null:
                    matchAs.pattern =
                        OptimizePattern(
                            matchAs.pattern,
                            context,
                            optimizeLevel);
                    break;
                case _ast.MatchOr matchOr:
                    for (int i = 0; i < matchOr.patterns.Count; i++) {
                        if (matchOr.patterns[i] is _ast.pattern child) {
                            matchOr.patterns[i] =
                                OptimizePattern(
                                    child,
                                    context,
                                    optimizeLevel);
                        }
                    }
                    break;
            }
            return pattern;
        }

        private static _ast.expr OptimizeExpression(
            _ast.expr expression,
            CodeContext context,
            int optimizeLevel) {
            if ((optimizeLevel >= 1 || _optimizedAst)
                && expression is _ast.Name {
                    id: "__debug__"
                }) {
                return CreateConstant(
                    optimizeLevel >= 1
                        ? false
                        : !context.LanguageContext.PythonOptions.Optimize,
                    expression);
            }

            if (expression is _ast.BinOp { op: _ast.Mod } formatOperation) {
                _ast.expr formatted =
                    TryOptimizePercentFormat(formatOperation);
                if (!ReferenceEquals(formatted, formatOperation)) {
                    return formatted;
                }
            }

            return FoldConstants(expression);
        }

        private static void RemoveDocstring(_ast.AST node) {
            PythonList? body = node switch {
                _ast.Module module => module.body,
                _ast.FunctionDef function => function.body,
                _ast.AsyncFunctionDef function => function.body,
                _ast.ClassDef @class => @class.body,
                _ => null,
            };
            if (body is null
                || body.Count == 0
                || body[0] is not _ast.Expr {
                    value: _ast.Constant {
                        value: string
                    }
                } expression) {
                return;
            }

            body.RemoveAt(0);
            if (body.Count == 0) {
                var pass = new _ast.Pass();
                int line = expression.lineno;
                int column = expression.col_offset;
                pass.__dict__["lineno"] = line;
                pass.__dict__["col_offset"] = column;
                pass.__dict__["end_lineno"] = line;
                pass.__dict__["end_col_offset"] = column + 4;
                body.Add(pass);
            }
        }

        private static _ast.expr TryOptimizePercentFormat(
            _ast.BinOp operation) {
            if (operation.left is not _ast.Constant
                {
                    value: string format
                }
                || operation.right is not _ast.Tuple
                {
                    elts: PythonList values
                }
                || format != "%s"
                || values.Count != 1
                || values[0] is not _ast.expr value) {
                return operation;
            }

            PythonList joinedValues = new() {
                new _ast.FormattedValue(value, 115, null)
            };
            _ast.JoinedStr joined = new(joinedValues);
            joined.CopyLocationFrom(operation);
            ((_ast.FormattedValue)joinedValues[0]!)
                .CopyLocationFrom(operation);
            return joined;
        }

        private static _ast.expr FoldConstants(_ast.expr expression) {
            if (expression is _ast.Constant) {
                return expression;
            }

            if (expression is _ast.UnaryOp unary
                && unary.operand is not null) {
                unary.operand = FoldConstants(unary.operand);
                if (unary.operand is not _ast.Constant operand) {
                    return expression;
                }
                object? value = FoldUnary(unary.op, operand.value);
                if (value is not null) {
                    return CreateConstant(value, expression);
                }
            }

            if (expression is _ast.BinOp binary) {
                binary.left = FoldConstants(binary.left);
                binary.right = FoldConstants(binary.right);
                if (binary.left is not _ast.Constant left
                    || binary.right is not _ast.Constant right) {
                    return expression;
                }
                object? value = FoldBinary(
                    binary.op,
                    left.value,
                    right.value);
                if (value is not null) {
                    return CreateConstant(value, expression);
                }
            }

            return expression;
        }

        private static object? FoldUnary(
            _ast.unaryop op,
            object? value) {
            return value switch {
                null => null,
                int integer when op is _ast.UAdd => integer,
                int integer when op is _ast.USub => -integer,
                int integer when op is _ast.Invert => ~integer,
                double real when op is _ast.UAdd => real,
                double real when op is _ast.USub => -real,
                Complex complex when op is _ast.UAdd => complex,
                Complex complex when op is _ast.USub => -complex,
                _ => null,
            };
        }

        private static object? FoldBinary(
            _ast.@operator op,
            object? left,
            object? right) {
            if (left is null || right is null) {
                return null;
            }

            if (left is Complex || right is Complex) {
                Complex leftComplex = ToComplex(left);
                Complex rightComplex = ToComplex(right);
                return op switch {
                    _ast.Add => leftComplex + rightComplex,
                    _ast.Sub => leftComplex - rightComplex,
                    _ => null,
                };
            }

            if (left is double || right is double) {
                double leftReal = Convert.ToDouble(left);
                double rightReal = Convert.ToDouble(right);
                return op switch {
                    _ast.Add => leftReal + rightReal,
                    _ast.Sub => leftReal - rightReal,
                    _ => null,
                };
            }

            if (left is int leftInteger && right is int rightInteger) {
                return op switch {
                    _ast.Add => leftInteger + rightInteger,
                    _ast.Sub => leftInteger - rightInteger,
                    _ => null,
                };
            }

            return null;
        }

        private static Complex ToComplex(object value)
            => value switch {
                Complex complex => complex,
                double real => new Complex(real, 0),
                int integer => new Complex(integer, 0),
                _ => throw new ArgumentException(
                    "Unsupported numeric value",
                    nameof(value)),
            };

        private static _ast.Constant CreateConstant(
            object value,
            _ast.AST source) {
            _ast.Constant constant = new(value);
            constant.CopyLocationFrom(source);
            return constant;
        }
    }
}
