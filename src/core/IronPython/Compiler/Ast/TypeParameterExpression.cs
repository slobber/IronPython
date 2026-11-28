// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System.Collections.Generic;

using MSAst = System.Linq.Expressions;

namespace IronPython.Compiler.Ast {
    using Ast = MSAst.Expression;
    using AstUtils = Microsoft.Scripting.Ast.Utils;

    public sealed class TypeParameterExpression : Expression {
        public TypeParameterExpression(
            string kind,
            string name,
            Expression? bound,
            Expression? defaultValue,
            IReadOnlyList<Expression>? constraints = null,
            string? constraintsSource = null) {
            Kind = kind;
            Name = name;
            Bound = bound;
            DefaultValue = defaultValue;
            Constraints = constraints ?? System.Array.Empty<Expression>();
            ConstraintsSource = constraintsSource;
        }

        public string Kind { get; }

        public string Name { get; }

        public Expression? Bound { get; }

        public Expression? DefaultValue { get; }

        public IReadOnlyList<Expression> Constraints { get; }

        private string? ConstraintsSource { get; }

        internal PythonVariable? PythonVariable { get; set; }

        public override MSAst.Expression Reduce() {
            return Ast.Call(
                AstMethods.MakeTypeParameter,
                Parent.LocalContext,
                Ast.Constant(Kind),
                Ast.Constant(Name),
                Ast.Constant(Bound is not null),
                ToObject(Bound),
                Ast.Constant(ConstraintsSource is not null),
                Ast.Constant(ConstraintsSource ?? string.Empty, typeof(string)),
                Ast.Constant(DefaultValue is not null),
                ToObject(DefaultValue));
        }

        public override void Walk(PythonWalker walker) {
            if (walker.Walk(this)) {
                Bound?.Walk(walker);
                DefaultValue?.Walk(walker);
            }
            walker.PostWalk(this);
        }

        public override string NodeName => "type parameter";

        private static MSAst.Expression ToObject(Expression? expression)
            => expression is null
                ? Ast.Constant(null, typeof(object))
                : AstUtils.Convert(expression, typeof(object));

    }
}
