// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

namespace IronPython.Compiler.Ast {
    /// <summary>
    /// Finds awaits that execute in module code rather than in a nested function,
    /// lambda, class body, or generator expression.
    /// </summary>
    internal sealed class TopLevelAwaitDetector : PythonWalker {
        private bool _found;

        public static bool Contains(Statement body) {
            var detector = new TopLevelAwaitDetector();
            body.Walk(detector);
            return detector._found;
        }

        public static bool Contains(Expression expression) {
            var detector = new TopLevelAwaitDetector();
            expression.Walk(detector);
            return detector._found;
        }

        public override bool Walk(AwaitExpression node) {
            _found = true;
            return false;
        }

        public override bool Walk(AsyncForStatement node) {
            _found = true;
            return true;
        }

        public override bool Walk(AsyncWithStatement node) {
            _found = true;
            return true;
        }

        public override bool Walk(ComprehensionFor node) {
            _found |= node.IsAsync;
            return true;
        }

        public override bool Walk(FunctionDefinition node) {
            WalkOuterExpressions(node);
            return false;
        }

        public override bool Walk(LambdaExpression node) {
            WalkOuterExpressions(node.Function);
            return false;
        }

        public override bool Walk(ClassDefinition node) => false;

        public override bool Walk(GeneratorExpression node) => false;

        private void WalkOuterExpressions(FunctionDefinition function) {
            foreach (Parameter parameter in function.Parameters) {
                parameter.DefaultValue?.Walk(this);
            }
            if (function.Decorators is not null) {
                foreach (Expression decorator in function.Decorators) {
                    decorator.Walk(this);
                }
            }
        }
    }
}
