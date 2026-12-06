// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;

using MSAst = System.Linq.Expressions;

namespace IronPython.Compiler.Ast {
    using Ast = MSAst.Expression;

    public sealed class MatchSequence : Pattern {
        private readonly Pattern[] _patterns;

        public MatchSequence(Pattern[] patterns) {
            _patterns = patterns;
        }

        public IReadOnlyList<Pattern> Patterns => _patterns;

        internal override MSAst.Expression ReduceTest(
            MSAst.Expression subject,
            PatternContext context) {
            MSAst.Expression isSequence = Ast.Call(
                AstMethods.MatchIsSequence,
                context.GlobalParent.LocalContext,
                subject);

            int starIndex = Array.FindIndex(_patterns, pattern => pattern is MatchStar);
            if (starIndex >= 0) {
                if (_patterns.Length == 1) {
                    if (_patterns[0] is MatchStar { Capture: not null } captureStar) {
                        return PatternExpressions.And(
                            isSequence,
                            Ast.Block(
                                context.Capture(
                                    Ast.Call(
                                        AstMethods.MatchGetSequenceRest,
                                        context.GlobalParent.LocalContext,
                                        subject),
                                    captureStar.Capture.Name),
                                Ast.Constant(true)));
                    }
                    return isSequence;
                }
                return PatternExpressions.And(
                    isSequence,
                    ReduceSequenceWithStar(subject, context, starIndex));
            }
            if (_patterns.Length == 0) {
                return PatternExpressions.And(
                    isSequence,
                    Ast.Equal(
                        Ast.Call(
                            AstMethods.Length,
                            PatternExpressions.Object(subject)),
                        Ast.Constant(0)));
            }
            return PatternExpressions.And(
                isSequence,
                ReduceFixedSequence(subject, context));
        }

        private MSAst.Expression ReduceFixedSequence(
            MSAst.Expression subject,
            PatternContext context) {
            MSAst.ParameterExpression length = context.AddInt32Variable("length");
            MSAst.Expression result = Ast.Equal(
                length,
                Ast.Constant(_patterns.Length));

            for (int i = 0; i < _patterns.Length; i++) {
                MSAst.ParameterExpression item = context.AddVariable("item");
                MSAst.Expression getItem = Ast.Call(
                    AstMethods.GetIndex,
                    context.GlobalParent.LocalContext,
                    subject,
                    ObjectConstant(i));
                result = PatternExpressions.And(
                    result,
                    PatternExpressions.AssignThen(
                        item,
                        getItem,
                        _patterns[i].ReduceTest(item, context)));
            }

            return Ast.Block(
                Ast.Assign(length, LengthCall(context, subject)),
                result);
        }

        private MSAst.Expression ReduceSequenceWithStar(
            MSAst.Expression subject,
            PatternContext context,
            int starIndex) {
            MSAst.ParameterExpression length = context.AddInt32Variable("length");
            int suffixCount = _patterns.Length - starIndex - 1;
            MSAst.Expression result = Ast.GreaterThanOrEqual(
                length,
                Ast.Constant(_patterns.Length - 1));

            for (int i = 0; i < _patterns.Length; i++) {
                if (i == starIndex) {
                    continue;
                }

                MSAst.Expression index = i < starIndex
                    ? ObjectConstant(i)
                    : PatternExpressions.Object(Ast.Subtract(
                        length,
                        Ast.Constant(suffixCount - (i - starIndex - 1))));
                MSAst.ParameterExpression item = context.AddVariable("item");
                result = PatternExpressions.And(
                    result,
                    PatternExpressions.AssignThen(
                        item,
                        Ast.Call(
                            AstMethods.GetIndex,
                            context.GlobalParent.LocalContext,
                            subject,
                            index),
                        _patterns[i].ReduceTest(item, context)));
            }

            if (_patterns[starIndex] is MatchStar { Capture: not null } star) {
                MSAst.Expression getStar = Ast.Call(
                    AstMethods.MatchGetSequenceStar,
                    context.GlobalParent.LocalContext,
                    subject,
                    Ast.Constant(starIndex),
                    Ast.Subtract(length, Ast.Constant(suffixCount)));
                result = PatternExpressions.And(
                    result,
                    Ast.Block(
                        context.Capture(getStar, star.Capture.Name),
                        Ast.Constant(true)));
            }

            return Ast.Block(
                Ast.Assign(length, LengthCall(context, subject)),
                result);
        }

        private static MSAst.Expression LengthCall(
            PatternContext context,
            MSAst.Expression subject) {
            return Ast.Call(
                AstMethods.Length,
                PatternExpressions.Object(subject));
        }

        private static MSAst.Expression ObjectConstant(object value) {
            return Ast.Constant(value, typeof(object));
        }

        internal override void CollectCaptures(IList<NameExpression> captures) {
            foreach (Pattern pattern in _patterns) {
                pattern.CollectCaptures(captures);
            }
        }

        internal override void WalkValueExpressions(PythonWalker walker) {
            foreach (Pattern pattern in _patterns) {
                pattern.WalkValueExpressions(walker);
            }
        }

        public override void Walk(PythonWalker walker) {
            if (walker.Walk(this)) {
                foreach (Pattern pattern in _patterns) {
                    pattern.Walk(walker);
                }
            }
            walker.PostWalk(this);
        }
    }
}
