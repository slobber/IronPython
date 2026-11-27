// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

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
            MSAst.Expression assignment = Value is null
                ? Empty()
                : Target.TransformSet(
                    Span,
                    Value,
                    PythonOperationKind.None);

            if (!Simple
                || Target is not NameExpression name
                || Parent is not (PythonAst or ClassDefinition)) {
                return assignment;
            }

            MSAst.Expression addAnnotation = Ast.Call(
                AstMethods.AddAnnotation,
                Parent.LocalContext,
                Ast.Constant(name.Name),
                AstUtils.Convert(Annotation, typeof(object)));
            if (AnnotationSource is not null) {
                addAnnotation = Ast.TryCatch(
                    addAnnotation,
                    Ast.Catch(
                        typeof(UnboundNameException),
                        Ast.Call(
                            AstMethods.AddAnnotation,
                            Parent.LocalContext,
                            Ast.Constant(name.Name),
                            Ast.Constant(AnnotationSource))));
            }

            return Ast.Block(addAnnotation, assignment);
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
