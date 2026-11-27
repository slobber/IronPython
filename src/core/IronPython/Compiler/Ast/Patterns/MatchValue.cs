// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System.Collections.Generic;

using MSAst = System.Linq.Expressions;

namespace IronPython.Compiler.Ast {
    using Ast = MSAst.Expression;

    public sealed class MatchValue : Pattern {
        public MatchValue(Expression value) {
            Value = value;
        }

        public Expression Value { get; }

        internal override MSAst.Expression ReduceTest(
            MSAst.Expression subject,
            PatternContext context) {
            return Ast.Call(
                AstMethods.EqualRetBool,
                subject,
                PatternExpressions.Object(Value));
        }

        internal override void CollectCaptures(IList<NameExpression> captures) {
        }

        internal override void WalkValueExpressions(PythonWalker walker) {
            Value.Walk(walker);
        }

        public override void Walk(PythonWalker walker) {
            if (walker.Walk(this)) {
                Value.Walk(walker);
            }
            walker.PostWalk(this);
        }
    }
}
