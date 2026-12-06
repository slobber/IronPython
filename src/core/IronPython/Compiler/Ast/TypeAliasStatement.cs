// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;

using IronPython.Runtime;

using MSAst = System.Linq.Expressions;

namespace IronPython.Compiler.Ast {
    using Ast = MSAst.Expression;
    using AstUtils = Microsoft.Scripting.Ast.Utils;

    public sealed class TypeAliasStatement : Statement {
        public TypeAliasStatement(
            string name,
            IReadOnlyList<TypeParameterExpression>? typeParameters,
            Expression value) {
            Name = name;
            TypeParameters = typeParameters ?? Array.Empty<TypeParameterExpression>();
            Value = value;
        }

        public string Name { get; }

        public string QualName { get; set; } = string.Empty;

        public string Source { get; set; } = string.Empty;

        public IReadOnlyList<TypeParameterExpression> TypeParameters { get; }

        public Expression Value { get; }

        internal int NameStartIndex { get; set; } = -1;

        internal int NameEndIndex { get; set; } = -1;

        internal PythonVariable? PythonVariable { get; set; }

        public override MSAst.Expression Reduce() {
            List<MSAst.Expression> body = new(TypeParameters.Count + 2);
            List<MSAst.ParameterExpression> blockVariables =
                new(TypeParameters.Count);
            MSAst.Expression[] typeParameterValues =
                new MSAst.Expression[TypeParameters.Count];
            for (int i = 0; i < TypeParameters.Count; i++) {
                TypeParameterExpression typeParameter = TypeParameters[i];
                MSAst.ParameterExpression savedName = Ast.Variable(
                    typeof(PythonTuple),
                    $"$savedTypeParam{i}");
                blockVariables.Add(savedName);
                body.Add(
                    Ast.Assign(
                        savedName,
                        Ast.Call(
                            AstMethods.SaveName,
                            Parent.LocalContext,
                            Ast.Constant(typeParameter.Name))));
                body.Add(
                    AssignValue(
                        Parent.GetVariableExpression(
                            typeParameter.PythonVariable!),
                        AstUtils.Convert(
                            typeParameter.Reduce(),
                            typeof(object))));
                typeParameterValues[i] = Parent.GetVariableExpression(
                    typeParameter.PythonVariable!);
            }

            MSAst.Expression alias = Ast.Call(
                AstMethods.MakeTypeAlias,
                Parent.LocalContext,
                Ast.Constant(Name),
                Ast.Constant(QualName),
                Ast.Constant(Source),
                Ast.NewArrayInit(
                    typeof(object),
                    ToObjectValues(typeParameterValues)));

            body.Add(
                AssignValue(
                    Parent.GetVariableExpression(PythonVariable!),
                    alias));
            for (int i = TypeParameters.Count - 1; i >= 0; i--) {
                body.Add(
                    Ast.Call(
                        AstMethods.RestoreName,
                        Parent.LocalContext,
                        Ast.Constant(TypeParameters[i].Name),
                        blockVariables[i]));
            }

            return GlobalParent.AddDebugInfoAndVoid(
                Ast.Block(blockVariables, body.ToArray()),
                Span);
        }

        public override void Walk(PythonWalker walker) {
            if (walker.Walk(this)) {
                foreach (TypeParameterExpression typeParameter in TypeParameters) {
                    typeParameter.Walk(walker);
                }
                Value.Walk(walker);
            }
            walker.PostWalk(this);
        }

        private static MSAst.Expression[] ToObjectValues(
            IReadOnlyList<MSAst.Expression> values) {
            MSAst.Expression[] result = new MSAst.Expression[values.Count];
            for (int i = 0; i < values.Count; i++) {
                result[i] = AstUtils.Convert(values[i], typeof(object));
            }
            return result;
        }
    }
}
