// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;

using Microsoft.Scripting.Interpreter;
using Microsoft.Scripting.Runtime;

using IronPython.Runtime.Operations;
using IronPython.Runtime.Types;

using MSAst = System.Linq.Expressions;
using AstUtils = Microsoft.Scripting.Ast.Utils;

namespace IronPython.Compiler.Ast {
    using Ast = MSAst.Expression;

    public class ConstantExpression : Expression, IInstructionProvider {
        [ThreadStatic]
        private static Dictionary<string, string> _identifierText;

        public ConstantExpression(object value) {
            Value = value;
        }

        public object Value { get; }

        private static readonly MSAst.Expression EllipsisExpr = Ast.Property(null, typeof(PythonOps).GetProperty(nameof(PythonOps.Ellipsis)));
        private static readonly MSAst.Expression TrueExpr = Ast.Field(null, typeof(ScriptingRuntimeHelpers).GetField(nameof(ScriptingRuntimeHelpers.True)));
        private static readonly MSAst.Expression FalseExpr = Ast.Field(null, typeof(ScriptingRuntimeHelpers).GetField(nameof(ScriptingRuntimeHelpers.False)));

        public override MSAst.Expression Reduce() {
            if (Value == Ellipsis.Value) {
                return EllipsisExpr;
            } else if (Value is bool) {
                return (bool)Value ? TrueExpr : FalseExpr;
            }

            return GlobalParent.Constant(CompilableValue);
        }

        internal override ConstantExpression ConstantFold() => this;

        public override Type Type {
            get {
                if (Value is bool) return typeof(object);
                return GlobalParent.CompilationMode.GetConstantType(Value);
            }
        }

        internal override string CheckAssign() {
            if (Value == null) return "cannot assign to None";
            if (Value is bool boolean) return $"cannot assign to {boolean}";

            return base.CheckAssign();
        }

        public override void Walk(PythonWalker walker) {
            if (walker.Walk(this)) {
            }
            walker.PostWalk(this);
        }

        public override string NodeName => "literal";

        internal override bool CanThrow => false;

        internal override object GetConstantValue() => CompilableValue;

        internal override bool IsConstant => true;

        private static bool IsIdentifierText(string value) {
            if (value.Length == 0
                || value[0] != '_'
                    && !char.IsLetter(value[0])) {
                return false;
            }
            for (int i = 1; i < value.Length; i++) {
                if (value[i] != '_'
                    && !char.IsLetterOrDigit(value[i])) {
                    return false;
                }
            }
            return true;
        }

        internal static string InternIdentifierText(string value) {
            Dictionary<string, string> cache = _identifierText;
            if (cache is not null
                && cache.TryGetValue(value, out string cached)) {
                return cached;
            }
            if (!IsIdentifierText(value)) {
                return value;
            }

            cache ??= _identifierText =
                new Dictionary<string, string>(
                    StringComparer.Ordinal);
            cached = string.Intern(value);
            cache[value] = cached;
            return cached;
        }

        private object CompilableValue {
            get {
                return Value is string text
                    ? InternIdentifierText(text)
                    : Value;
            }
        }

        #region IInstructionProvider Members

        void IInstructionProvider.AddInstructions(LightCompiler compiler) {
            if (Value is bool) {
                compiler.Instructions.EmitLoad((bool)Value);
            } else {
                compiler.Instructions.EmitLoad(CompilableValue);
            }
        }

        #endregion
    }
}
