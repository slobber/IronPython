// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;

using IronPython.Compiler.Ast;
using IronPython.Runtime;
using IronPython.Runtime.Operations;

namespace IronPython.Compiler {
    public partial class Parser {
        private void ValidateMatchStatement(MatchStatement statement) {
            for (int i = 0; i < statement.Cases.Count; i++) {
                MatchCase matchCase = statement.Cases[i];
                HashSet<string> captures = new(StringComparer.Ordinal);
                ValidatePattern(matchCase.Pattern, captures);

                if (i < statement.Cases.Count - 1
                    && matchCase.Guard is null
                    && IsIrrefutable(matchCase.Pattern)) {
                    ReportPatternError(
                        matchCase.Pattern,
                        "name capture makes remaining patterns unreachable");
                }
            }
        }

        private void ValidatePattern(Pattern pattern, HashSet<string> captures) {
            switch (pattern) {
                case MatchAs matchAs:
                    if (matchAs.Capture is not null) {
                        AddCapture(matchAs.Capture, captures);
                    }
                    if (matchAs.Pattern is not null) {
                        ValidatePattern(matchAs.Pattern, captures);
                    }
                    break;

                case MatchStar matchStar:
                    if (matchStar.Capture is not null) {
                        AddCapture(matchStar.Capture, captures);
                    }
                    break;

                case MatchSequence sequence:
                    int starCount = 0;
                    foreach (Pattern item in sequence.Patterns) {
                        if (item is MatchStar) {
                            if (++starCount > 1) {
                                ReportPatternError(
                                    item,
                                    "multiple starred names in sequence pattern");
                            }
                        }
                        ValidatePattern(item, captures);
                    }
                    break;

                case MatchMapping mapping:
                    ValidateMappingPattern(mapping);
                    if (mapping.Rest is not null) {
                        AddCapture(mapping.Rest, captures);
                    }
                    foreach (Pattern item in mapping.Patterns) {
                        ValidatePattern(item, captures);
                    }
                    break;

                case MatchClass matchClass:
                    HashSet<string> keywordNames = new(StringComparer.Ordinal);
                    foreach (string name in matchClass.KeywordNames) {
                        if (!keywordNames.Add(name)) {
                            ReportPatternError(
                                matchClass,
                                $"attribute name repeated in class pattern: {name}");
                        }
                    }
                    foreach (Pattern item in matchClass.Patterns) {
                        ValidatePattern(item, captures);
                    }
                    foreach (Pattern item in matchClass.KeywordPatterns) {
                        ValidatePattern(item, captures);
                    }
                    break;

                case MatchOr orPattern:
                    HashSet<string>? alternativeNames = null;
                    foreach (Pattern alternative in orPattern.Patterns) {
                        HashSet<string> localNames = new(StringComparer.Ordinal);
                        ValidatePattern(alternative, localNames);
                        if (alternativeNames is null) {
                            alternativeNames = localNames;
                        } else if (!alternativeNames.SetEquals(localNames)) {
                            ReportPatternError(
                                alternative,
                                "alternative patterns bind different names");
                        }
                    }

                    for (int i = 0; i < orPattern.Patterns.Count - 1; i++) {
                        if (IsIrrefutable(orPattern.Patterns[i])) {
                            ReportPatternError(
                                orPattern.Patterns[i],
                                "alternative patterns make remaining patterns unreachable");
                        }
                    }

                    if (alternativeNames is not null) {
                        foreach (string name in alternativeNames) {
                            NameExpression capture = FindCapture(orPattern, name)
                                ?? throw new InvalidOperationException(
                                    $"Missing capture '{name}' in or-pattern.");
                            AddCapture(capture, captures);
                        }
                    }
                    break;
            }
        }

        private void ValidateMappingPattern(MatchMapping mapping) {
            List<object?> literalKeys = new();
            foreach (Expression key in mapping.Keys) {
                if (!TryGetPatternLiteral(key, out object? value)) {
                    continue;
                }

                foreach (object? previous in literalKeys) {
                    if (PythonOps.EqualRetBool(previous, value)) {
                        ReportPatternError(
                            mapping,
                            $"mapping pattern checks duplicate key ({PythonOps.Repr(DefaultContext.Default, value)})");
                        break;
                    }
                }
                literalKeys.Add(value);
            }
        }

        private void AddCapture(NameExpression capture, HashSet<string> captures) {
            if (!captures.Add(capture.Name)) {
                ReportPatternError(
                    capture,
                    $"multiple assignments to name '{capture.Name}' in pattern");
            }
        }

        private static bool IsIrrefutable(Pattern pattern) {
            return pattern switch {
                MatchAs matchAs => matchAs.Pattern is null || IsIrrefutable(matchAs.Pattern),
                MatchOr matchOr => ContainsIrrefutableAlternative(matchOr),
                _ => false
            };
        }

        private static bool ContainsIrrefutableAlternative(MatchOr pattern) {
            foreach (Pattern alternative in pattern.Patterns) {
                if (IsIrrefutable(alternative)) {
                    return true;
                }
            }
            return false;
        }

        private static NameExpression? FindCapture(Pattern pattern, string name) {
            switch (pattern) {
                case MatchAs matchAs:
                    if (matchAs.Capture?.Name == name) {
                        return matchAs.Capture;
                    }
                    return matchAs.Pattern is null
                        ? null
                        : FindCapture(matchAs.Pattern, name);
                case MatchStar matchStar:
                    return matchStar.Capture?.Name == name ? matchStar.Capture : null;
                case MatchOr matchOr:
                    foreach (Pattern item in matchOr.Patterns) {
                        NameExpression? result = FindCapture(item, name);
                        if (result is not null) {
                            return result;
                        }
                    }
                    return null;
                case MatchSequence sequence:
                    foreach (Pattern item in sequence.Patterns) {
                        NameExpression? result = FindCapture(item, name);
                        if (result is not null) {
                            return result;
                        }
                    }
                    return null;
                case MatchMapping mapping:
                    if (mapping.Rest?.Name == name) {
                        return mapping.Rest;
                    }
                    foreach (Pattern item in mapping.Patterns) {
                        NameExpression? result = FindCapture(item, name);
                        if (result is not null) {
                            return result;
                        }
                    }
                    return null;
                case MatchClass matchClass:
                    foreach (Pattern item in matchClass.Patterns) {
                        NameExpression? result = FindCapture(item, name);
                        if (result is not null) {
                            return result;
                        }
                    }
                    foreach (Pattern item in matchClass.KeywordPatterns) {
                        NameExpression? result = FindCapture(item, name);
                        if (result is not null) {
                            return result;
                        }
                    }
                    return null;
                default:
                    return null;
            }
        }

        private static bool TryGetPatternLiteral(Expression expression, out object? value) {
            switch (expression) {
                case ConstantExpression constant:
                    value = constant.Value;
                    return true;
                case UnaryExpression {
                    Expression: ConstantExpression constant
                } unary:
                    value = unary.Operator switch {
                        PythonOperator.Pos => constant.Value,
                        PythonOperator.Negate => NegatePatternNumber(constant.Value),
                        _ => null
                    };
                    return unary.Operator is PythonOperator.Pos or PythonOperator.Negate;
                default:
                    value = null;
                    return false;
            }
        }

        private static object? NegatePatternNumber(object? value) {
            return value switch {
                int intValue => -intValue,
                long longValue => -longValue,
                double doubleValue => -doubleValue,
                System.Numerics.BigInteger integer => -integer,
                System.Numerics.Complex complex => -complex,
                _ => value
            };
        }

        private void ReportPatternError(Node pattern, string message) {
            ReportSyntaxError(pattern.StartIndex, pattern.EndIndex, message);
        }
    }
}
