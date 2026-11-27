// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System.Collections.Generic;

using MSAst = System.Linq.Expressions;

namespace IronPython.Compiler.Ast {
    using Ast = MSAst.Expression;

    public sealed class MatchAs : Pattern {
        public MatchAs(Pattern? pattern, NameExpression? capture) {
            Pattern = pattern;
            Capture = capture;
        }

        public Pattern? Pattern { get; }

        public NameExpression? Capture { get; }

        internal override MSAst.Expression ReduceTest(
            MSAst.Expression subject,
            PatternContext context) {
            MSAst.Expression result = Pattern?.ReduceTest(subject, context)
                ?? Ast.Constant(true);
            if (Capture is not null) {
                result = PatternExpressions.And(
                    result,
                    Ast.Block(
                        context.Capture(subject, Capture.Name),
                        Ast.Constant(true)));
            }
            return result;
        }

        internal override void CollectCaptures(IList<NameExpression> captures) {
            if (Capture is not null) {
                captures.Add(Capture);
            }
            Pattern?.CollectCaptures(captures);
        }

        internal override bool IsIrrefutable =>
            Pattern is null || Pattern.IsIrrefutable;

        internal override void WalkValueExpressions(PythonWalker walker) {
            Pattern?.WalkValueExpressions(walker);
        }

        public override void Walk(PythonWalker walker) {
            if (walker.Walk(this)) {
                Pattern?.Walk(walker);
                Capture?.Walk(walker);
            }
            walker.PostWalk(this);
        }
    }
}
