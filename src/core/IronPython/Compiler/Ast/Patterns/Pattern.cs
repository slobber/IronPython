// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;

using MSAst = System.Linq.Expressions;

namespace IronPython.Compiler.Ast {
    using Ast = MSAst.Expression;

    public abstract class Pattern : Node {
        internal abstract MSAst.Expression ReduceTest(
            MSAst.Expression subject,
            PatternContext context);

        internal abstract void CollectCaptures(IList<NameExpression> captures);

        internal abstract void WalkValueExpressions(PythonWalker walker);

        internal virtual bool IsIrrefutable => false;
    }

    internal sealed class PatternContext {
        private readonly PythonAst _globalParent;
        private readonly List<CaptureBinding> _captures = new();
        private readonly Dictionary<string, CaptureBinding> _capturesByName =
            new(StringComparer.Ordinal);

        public PatternContext(PythonAst globalParent, IReadOnlyList<NameExpression> captures) {
            _globalParent = globalParent;
            foreach (NameExpression capture in captures) {
                if (_capturesByName.ContainsKey(capture.Name)) {
                    continue;
                }

                MSAst.ParameterExpression value =
                    Ast.Variable(typeof(object), "match_capture_" + capture.Name);
                CaptureBinding binding = new(capture, value);
                _captures.Add(binding);
                _capturesByName.Add(capture.Name, binding);
                Variables.Add(value);
            }
        }

        public List<MSAst.ParameterExpression> Variables { get; } = new();

        public PythonAst GlobalParent => _globalParent;

        public MSAst.ParameterExpression AddVariable(string prefix, Type? type = null) {
            MSAst.ParameterExpression variable =
                Ast.Variable(type ?? typeof(object), "match_" + prefix);
            Variables.Add(variable);
            return variable;
        }

        public MSAst.ParameterExpression AddInt32Variable(string prefix) {
            MSAst.ParameterExpression variable =
                Ast.Variable(typeof(int), "match_" + prefix);
            Variables.Add(variable);
            return variable;
        }

        public MSAst.Expression Capture(MSAst.Expression subject, string name) {
            if (!_capturesByName.TryGetValue(name, out CaptureBinding? binding)) {
                throw new InvalidOperationException($"Unknown match capture '{name}'.");
            }
            return Ast.Assign(binding.Value, subject);
        }

        public MSAst.Expression? BindCaptures() {
            if (_captures.Count == 0) {
                return null;
            }

            MSAst.Expression[] assignments = new MSAst.Expression[_captures.Count];
            for (int i = 0; i < _captures.Count; i++) {
                CaptureBinding binding = _captures[i];
                if (binding.Target.Reference?.PythonVariable?.Kind
                    == VariableKind.Global) {
                    assignments[i] = Ast.Call(
                        null,
                        AstMethods.SetName,
                        binding.Target.Parent.LocalContext,
                        Ast.Constant(binding.Target.Name),
                        binding.Value);
                } else {
                    assignments[i] = binding.Target.TransformSet(
                        binding.Target.Span,
                        binding.Value,
                        Runtime.Binding.PythonOperationKind.None);
                }
            }
            return Ast.Block(assignments.Append(Ast.Constant(true)));
        }
    }

    internal sealed class CaptureBinding {
        public CaptureBinding(
            NameExpression target,
            MSAst.ParameterExpression value) {
            Target = target;
            Value = value;
        }

        public NameExpression Target { get; }

        public MSAst.ParameterExpression Value { get; }
    }

    internal static class PatternExpressions {
        public static MSAst.Expression Object(MSAst.Expression expression) {
            return expression.Type == typeof(object)
                ? expression
                : Ast.Convert(expression, typeof(object));
        }

        public static MSAst.Expression And(
            MSAst.Expression left,
            MSAst.Expression right) {
            if (left is MSAst.ConstantExpression { Value: true }) {
                return right;
            }
            if (right is MSAst.ConstantExpression { Value: true }) {
                return left;
            }
            return Ast.AndAlso(left, right);
        }

        public static MSAst.Expression Or(
            MSAst.Expression left,
            MSAst.Expression right) {
            if (left is MSAst.ConstantExpression { Value: false }) {
                return right;
            }
            return Ast.OrElse(left, right);
        }

        public static MSAst.Expression AssignThen(
            MSAst.ParameterExpression variable,
            MSAst.Expression value,
            MSAst.Expression continuation) {
            return Ast.Block(
                Ast.Assign(
                    variable,
                    variable.Type == value.Type
                        ? value
                        : Ast.Convert(value, variable.Type)),
                continuation);
        }
    }
}
