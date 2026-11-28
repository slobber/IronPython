// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;

using IronPython.Runtime;
using IronPython.Runtime.Binding;

using MSAst = System.Linq.Expressions;

namespace IronPython.Compiler.Ast {
    using Ast = MSAst.Expression;
    using AstUtils = Microsoft.Scripting.Ast.Utils;

    public class AnnotatedAssignStatement : Statement {
        public AnnotatedAssignStatement(Expression target, Expression annotation, Expression? value, bool simple) {
            Target = target;
            Annotation = annotation;
            Value = value;
            Simple = simple;
        }

        public Expression Target { get; }

        public Expression Annotation { get; }

        public Expression? Value { get; }

        public bool Simple { get; }

        internal string? AnnotationSource { get; set; }

        public override MSAst.Expression Reduce() {
            if (Parent is PythonAst or ClassDefinition
                && Target is NameExpression name) {
                MSAst.Expression annotation = Ast.Call(
                    AstMethods.SetAnnotation,
                    Parent.LocalContext,
                    Ast.Constant(Parent is PythonAst),
                    Ast.Constant(name.Name),
                    Ast.Constant(
                        GlobalParent.GetSourceText(Annotation.IndexSpan)),
                    Ast.Lambda<Func<object>>(
                        AstUtils.Convert(Annotation, typeof(object))),
                    Ast.Constant(GlobalParent.FutureAnnotations));
                return Value is null
                    ? annotation
                    : Ast.Block(
                        annotation,
                        Target.TransformSet(
                            Span,
                            Value,
                            PythonOperationKind.None));
            }

            return Value is null
                ? Empty()
                : Target.TransformSet(
                    Span,
                    Value,
                    PythonOperationKind.None);
        }

        public override void Walk(PythonWalker walker) {
            if (walker.Walk(this)) {
                Target.Walk(walker);
                Annotation.Walk(walker);
                Value?.Walk(walker);
            }
            walker.PostWalk(this);
        }
    }
}
