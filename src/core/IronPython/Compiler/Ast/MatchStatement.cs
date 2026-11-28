// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.Scripting;
using Microsoft.Scripting.Actions;

using MSAst = System.Linq.Expressions;

namespace IronPython.Compiler.Ast {
    using Ast = MSAst.Expression;
    using AstUtils = Microsoft.Scripting.Ast.Utils;

    public sealed class MatchStatement : Statement {
        private readonly MatchCase[] _cases;

        public MatchStatement(Expression subject, MatchCase[] cases) {
            Subject = subject;
            _cases = cases;
        }

        public Expression Subject { get; }

        public IReadOnlyList<MatchCase> Cases => _cases;

        public int HeaderIndex { get; set; }

        public override MSAst.Expression Reduce() {
            if (_cases.Length == 0) {
                return AstUtils.Empty();
            }

            MSAst.ParameterExpression subject = Ast.Variable(typeof(object), "match_subject");
            MSAst.Expression result = AstUtils.Empty();

            for (int i = _cases.Length - 1; i >= 0; i--) {
                MatchCase matchCase = _cases[i];
                List<NameExpression> captures = new();
                matchCase.Pattern.CollectCaptures(captures);

                PatternContext context = new(GlobalParent, captures);
                MSAst.Expression condition = matchCase.Pattern.ReduceTest(subject, context);
                MSAst.Expression? bindCaptures = context.BindCaptures();
                if (bindCaptures is not null) {
                    condition = Ast.AndAlso(condition, bindCaptures);
                }

                if (matchCase.Guard is not null) {
                    condition = Ast.AndAlso(
                        condition,
                        TransformAndDynamicConvert(
                            matchCase.Guard,
                            typeof(bool)));
                }
                condition = new MatchDebugInfoStripper().Visit(condition);

                MSAst.Expression caseExpression = Ast.Condition(
                    condition,
                    matchCase.Body,
                    result);
                if (context.Variables.Count > 0) {
                    caseExpression = Ast.Block(context.Variables, caseExpression);
                }
                result = GlobalParent.AddDebugInfoAndVoid(
                    caseExpression,
                    new SourceSpan(
                        matchCase.Span.Start,
                        GlobalParent.IndexToLocation(
                            matchCase.HeaderIndex)));
            }

            return GlobalParent.AddDebugInfoAndVoid(
                Ast.Block(
                    new[] { subject },
                    Ast.Assign(
                        subject,
                        AstUtils.Convert(Subject, typeof(object))),
                    result),
                Span);
        }

        private sealed class MatchDebugInfoStripper : MSAst.ExpressionVisitor {
            public override MSAst.Expression Visit(MSAst.Expression? node) {
                if (node is null) {
                    return null!;
                }
                if (node.CanReduce) {
                    return Visit(node.Reduce());
                }
                return base.Visit(node);
            }

            protected override MSAst.Expression VisitDebugInfo(
                MSAst.DebugInfoExpression node) {
                return AstUtils.Empty();
            }
        }

        public override void Walk(PythonWalker walker) {
            if (walker.Walk(this)) {
                Subject.Walk(walker);
                foreach (MatchCase matchCase in _cases) {
                    matchCase.Walk(walker);
                }
            }
            walker.PostWalk(this);
        }
    }
}
