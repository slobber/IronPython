// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;

using MSAst = System.Linq.Expressions;

namespace IronPython.Compiler.Ast {
    using Ast = MSAst.Expression;

    public sealed class MatchStar : Pattern {
        public MatchStar(NameExpression? capture) {
            Capture = capture;
        }

        public NameExpression? Capture { get; }

        internal override MSAst.Expression ReduceTest(
            MSAst.Expression subject,
            PatternContext context) {
            return Ast.Constant(true);
        }

        internal override void CollectCaptures(IList<NameExpression> captures) {
            if (Capture is not null) {
                captures.Add(Capture);
            }
        }

        internal override void WalkValueExpressions(PythonWalker walker) {
        }

        public override void Walk(PythonWalker walker) {
            if (walker.Walk(this)) {
                Capture?.Walk(walker);
            }
            walker.PostWalk(this);
        }
    }
}
