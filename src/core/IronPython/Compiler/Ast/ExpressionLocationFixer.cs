// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

using Microsoft.Scripting;

namespace IronPython.Compiler.Ast {
    internal sealed class ExpressionLocationFixer : PythonWalker {
        private readonly PythonAst _globalParent;
        private readonly int _offset;

        private ExpressionLocationFixer(
            PythonAst globalParent,
            int offset) {
            _globalParent = globalParent;
            _offset = offset;
        }

        internal static void Apply(
            PythonAst globalParent,
            Expression expression,
            int offset) {
            if (offset != 0) {
                expression.Walk(
                    new ExpressionLocationFixer(globalParent, offset));
            }
        }

        public override bool Walk(AndExpression node) => Shift(node);
        public override bool Walk(AwaitExpression node) => Shift(node);
        public override bool Walk(BinaryExpression node) => Shift(node);
        public override bool Walk(CallExpression node) => Shift(node);
        public override bool Walk(ConditionalExpression node) => Shift(node);
        public override bool Walk(ConstantExpression node) => Shift(node);
        public override bool Walk(DictionaryComprehension node) => Shift(node);
        public override bool Walk(DictionaryExpression node) => Shift(node);
        public override bool Walk(ErrorExpression node) => Shift(node);
        public override bool Walk(FormattedValueExpression node) => Shift(node);
        public override bool Walk(GeneratorExpression node) => Shift(node);
        public override bool Walk(IndexExpression node) => Shift(node);
        public override bool Walk(JoinedStringExpression node) => Shift(node);
        public override bool Walk(LambdaExpression node) => Shift(node);
        public override bool Walk(ListComprehension node) => Shift(node);
        public override bool Walk(ListExpression node) => Shift(node);
        public override bool Walk(MemberExpression node) => Shift(node);
        public override bool Walk(NameExpression node) => Shift(node);
        public override bool Walk(NamedExpression node) => Shift(node);
        public override bool Walk(OrExpression node) => Shift(node);
        public override bool Walk(ParenthesisExpression node) => Shift(node);
        public override bool Walk(SetComprehension node) => Shift(node);
        public override bool Walk(SetExpression node) => Shift(node);
        public override bool Walk(SliceExpression node) => Shift(node);
        public override bool Walk(StarredExpression node) => Shift(node);
        public override bool Walk(TemplateStringExpression node) => Shift(node);
        public override bool Walk(TupleExpression node) => Shift(node);
        public override bool Walk(UnaryExpression node) => Shift(node);
        public override bool Walk(YieldExpression node) => Shift(node);

        private bool Shift(Expression node) {
            IndexSpan span = node.IndexSpan;
            node.SetLoc(
                _globalParent,
                new IndexSpan(span.Start + _offset, span.Length));
            return true;
        }
    }
}
