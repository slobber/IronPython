// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace IronPython.Compiler.Ast {
    public class FormattedValueExpression : Expression {
        public FormattedValueExpression(
            Expression value,
            char? conversion,
            JoinedStringExpression? formatSpec,
            int valueOffset = -1,
            int valueEndOffset = -1,
            int formatOffset = -1,
            int formatEndOffset = -1,
            string? debugText = null) {
            if (value is null) throw new ArgumentNullException(nameof(value));

            Value = value;
            Conversion = conversion;
            FormatSpec = formatSpec;
            ValueOffset = valueOffset;
            ValueEndOffset = valueEndOffset;
            FormatOffset = formatOffset;
            FormatEndOffset = formatEndOffset;
            DebugText = debugText;
        }

        public Expression Value { get; }

        public char? Conversion { get; }

        public JoinedStringExpression? FormatSpec { get; }

        public int ValueOffset { get; }

        public int ValueEndOffset { get; }

        public int FormatOffset { get; }

        public int FormatEndOffset { get; }

        public string? DebugText { get; }

        public override System.Linq.Expressions.Expression Reduce() {
            if (Value is YieldExpression) {
                System.Linq.Expressions.Expression yielded = Value.Reduce();
                System.Linq.Expressions.Expression yieldedValue =
                    System.Linq.Expressions.Expression.Condition(
                        System.Linq.Expressions.Expression.Constant(true),
                        yielded,
                        System.Linq.Expressions.Expression.Constant(
                            null,
                            typeof(object)));

                if (Conversion == 'a') {
                    yieldedValue = Expression.Call(
                        AstMethods.Ascii,
                        Parent.LocalContext,
                        yieldedValue);
                } else if (Conversion == 's') {
                    yieldedValue = Expression.Call(
                        AstMethods.Str,
                        Parent.LocalContext,
                        yieldedValue);
                } else if (Conversion == 'r') {
                    yieldedValue = Expression.Call(
                        AstMethods.Repr,
                        Parent.LocalContext,
                        yieldedValue);
                }

                return Expression.Call(
                    AstMethods.Format,
                    Parent.LocalContext,
                    yieldedValue,
                    Expression.Constant(string.Empty));
            }

            var variables = new List<System.Linq.Expressions.ParameterExpression>();
            var expressions = new List<System.Linq.Expressions.Expression>();

            var valueVariable = System.Linq.Expressions.Expression.Variable(
                typeof(object),
                "$formattedValue");
            variables.Add(valueVariable);
            expressions.Add(
                System.Linq.Expressions.Expression.Assign(
                    valueVariable,
                    Convert(Value, typeof(object))));

            System.Linq.Expressions.Expression expr = valueVariable;

            if (Conversion == 'a') {
                expr = Expression.Call(AstMethods.Ascii, Parent.LocalContext, expr);
            } else if (Conversion == 's') {
                expr = Expression.Call(AstMethods.Str, Parent.LocalContext, expr);
            } else if (Conversion == 'r') {
                expr = Expression.Call(AstMethods.Repr, Parent.LocalContext, expr);
            } else {
                Debug.Assert(Conversion is null);
            }

            System.Linq.Expressions.Expression formatSpec;
            if (FormatSpec is null) {
                formatSpec = Expression.Constant(string.Empty);
            } else {
                var formatVariable =
                    System.Linq.Expressions.Expression.Variable(
                        typeof(string),
                        "$formatSpec");
                variables.Add(formatVariable);
                expressions.Add(
                    System.Linq.Expressions.Expression.Assign(
                        formatVariable,
                        Convert(FormatSpec, typeof(string))));
                formatSpec = formatVariable;
            }

            expressions.Add(Expression.Call(
                    AstMethods.Format,
                    Parent.LocalContext,
                    expr,
                    formatSpec));
            return System.Linq.Expressions.Expression.Block(
                typeof(string),
                variables,
                expressions);
        }

        public override void Walk(PythonWalker walker) {
            if (walker.Walk(this)) {
                Value.Walk(walker);
                FormatSpec?.Walk(walker);
            }
            walker.PostWalk(this);
        }
    }
}
