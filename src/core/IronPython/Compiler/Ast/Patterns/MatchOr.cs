// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;

using MSAst = System.Linq.Expressions;

namespace IronPython.Compiler.Ast {
    using Ast = MSAst.Expression;

    public sealed class MatchOr : Pattern {
        private readonly Pattern[] _patterns;

        public MatchOr(Pattern[] patterns) {
            _patterns = patterns;
        }

        public IReadOnlyList<Pattern> Patterns => _patterns;

        internal override MSAst.Expression ReduceTest(
            MSAst.Expression subject,
            PatternContext context) {
            MSAst.Expression result = Ast.Constant(false);
            foreach (Pattern pattern in _patterns) {
                result = PatternExpressions.Or(
                    result,
                    pattern.ReduceTest(subject, context));
            }
            return result;
        }

        internal override void CollectCaptures(IList<NameExpression> captures) {
            HashSet<string> seen = new(StringComparer.Ordinal);
            foreach (Pattern pattern in _patterns) {
                List<NameExpression> alternativeCaptures = new();
                pattern.CollectCaptures(alternativeCaptures);
                foreach (NameExpression capture in alternativeCaptures) {
                    if (seen.Add(capture.Name)) {
                        captures.Add(capture);
                    }
                }
            }
        }

        internal override bool IsIrrefutable {
            get {
                foreach (Pattern pattern in _patterns) {
                    if (pattern.IsIrrefutable) {
                        return true;
                    }
                }
                return false;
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
