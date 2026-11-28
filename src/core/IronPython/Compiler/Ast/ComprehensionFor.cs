// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

using MSAst = System.Linq.Expressions;

using System;
using System.Collections;
using System.Collections.Generic;

using IronPython.Runtime.Binding;
using IronPython.Runtime.Exceptions;

using Microsoft.Scripting;

using AstUtils = Microsoft.Scripting.Ast.Utils;

namespace IronPython.Compiler.Ast {
    using Ast = MSAst.Expression;

    public class ComprehensionFor : ComprehensionIterator {
        public ComprehensionFor(
            Expression lhs,
            Expression list,
            bool isAsync = false) {
            Left = lhs;
            List = list;
            IsAsync = isAsync;
        }

        public Expression Left { get; }

        public Expression List { get; }

        public bool IsAsync { get; }

        internal override MSAst.Expression Transform(MSAst.Expression body) {
            if (IsAsync) {
                return TransformAsync(body);
            }

            MSAst.ParameterExpression temp = Ast.Parameter(typeof(KeyValuePair<IEnumerator, IDisposable>), "list_comprehension_for");

            return Ast.Block(
                new[] { temp },
                ForStatement.TransformFor(Parent, temp, List, Left, body, null, Span, GlobalParent.IndexToLocation(Left.EndIndex), null, null, false)
            );
        }

        private MSAst.Expression TransformAsync(
            MSAst.Expression body) {
            MSAst.ParameterExpression iterator = Ast.Variable(
                typeof(object),
                "async_comprehension_iterator");
            MSAst.ParameterExpression value = Ast.Variable(
                typeof(object),
                "async_comprehension_value");
            MSAst.LabelTarget complete = Ast.Label(
                "async_comprehension_complete");

            MSAst.Expression initialize = Ast.Assign(
                iterator,
                GlobalParent.Operation(
                    typeof(object),
                    PythonOperationKind.AIter,
                    List));
            MSAst.Expression next = GlobalParent.Operation(
                typeof(object),
                PythonOperationKind.ANext,
                iterator);
            MSAst.Expression awaited = AstUtils.Await(
                Ast.Call(
                    AstMethods.AsTaskForAwait,
                    AstUtils.Convert(next, typeof(object))));
            MSAst.Expression iteration = Ast.Block(
                Ast.Assign(value, awaited),
                Left.TransformSet(
                    SourceSpan.None,
                    value,
                    PythonOperationKind.None),
                body);
            MSAst.Expression loop = AstUtils.Loop(
                Ast.Constant(true),
                null,
                Ast.TryCatch(
                    iteration,
                    Ast.Catch(
                        typeof(StopAsyncIterationException),
                        Ast.Break(complete))),
                null,
                complete,
                null);

            return Ast.Block(
                new[] { iterator, value },
                initialize,
                loop,
                AstUtils.Empty());
        }

        public override void Walk(PythonWalker walker) {
            if (walker.Walk(this)) {
                Left?.Walk(walker);
                List?.Walk(walker);
            }
            walker.PostWalk(this);
        }
    }
}
