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

    public sealed class MatchMapping : Pattern {
        private readonly Expression[] _keys;
        private readonly Pattern[] _patterns;

        public MatchMapping(
            Expression[] keys,
            Pattern[] patterns,
            NameExpression? rest) {
            _keys = keys;
            _patterns = patterns;
            Rest = rest;
        }

        public IReadOnlyList<Expression> Keys => _keys;

        public IReadOnlyList<Pattern> Patterns => _patterns;

        public NameExpression? Rest { get; }

        internal override MSAst.Expression ReduceTest(
            MSAst.Expression subject,
            PatternContext context) {
            MSAst.Expression result = Ast.Call(
                AstMethods.IsMappingType,
                context.GlobalParent.LocalContext,
                subject);

            List<MSAst.ParameterExpression> keys = new(_keys.Length);
            MSAst.Expression[] keyItems = new MSAst.Expression[_keys.Length];
            for (int i = 0; i < _keys.Length; i++) {
                MSAst.ParameterExpression key = context.AddVariable("key");
                keys.Add(key);
                keyItems[i] = Ast.Assign(
                    key,
                    PatternExpressions.Object(_keys[i]));
            }

            if (keys.Count > 0) {
                MSAst.ParameterExpression keyArray = context.AddVariable(
                    "keys",
                    typeof(object[]));
                result = PatternExpressions.And(
                    result,
                    PatternExpressions.AssignThen(
                        keyArray,
                        Ast.NewArrayInit(typeof(object), keyItems),
                        Ast.Call(AstMethods.MatchValidateMappingKeys, keyArray)));

                for (int i = 0; i < keys.Count; i++) {
                    MSAst.Expression contains = Ast.Call(
                        AstMethods.MatchMappingContains,
                        context.GlobalParent.LocalContext,
                        subject,
                        keys[i]);
                    MSAst.ParameterExpression item = context.AddVariable("mapping_item");
                    result = PatternExpressions.And(
                        result,
                        PatternExpressions.And(
                            contains,
                            PatternExpressions.AssignThen(
                                item,
                                Ast.Call(
                                    AstMethods.GetIndex,
                                    context.GlobalParent.LocalContext,
                                    subject,
                                    keys[i]),
                                _patterns[i].ReduceTest(item, context))));
                }
            }

            if (Rest is not null) {
                MSAst.Expression rest = Ast.Call(
                    AstMethods.MatchGetMappingRest,
                    context.GlobalParent.LocalContext,
                    subject,
                    keys.Count == 0
                        ? Ast.NewArrayInit(typeof(object))
                        : Ast.NewArrayInit(
                            typeof(object),
                            keys.Select(key => (MSAst.Expression)key)));
                result = PatternExpressions.And(
                    result,
                    Ast.Block(
                        context.Capture(rest, Rest.Name),
                        Ast.Constant(true)));
            }

            return result;
        }

        internal override void CollectCaptures(IList<NameExpression> captures) {
            if (Rest is not null) {
                captures.Add(Rest);
            }
            foreach (Pattern pattern in _patterns) {
                pattern.CollectCaptures(captures);
            }
        }

        internal override void WalkValueExpressions(PythonWalker walker) {
            foreach (Expression key in _keys) {
                key.Walk(walker);
            }
            foreach (Pattern pattern in _patterns) {
                pattern.WalkValueExpressions(walker);
            }
        }

        public override void Walk(PythonWalker walker) {
            if (walker.Walk(this)) {
                foreach (Expression key in _keys) {
                    key.Walk(walker);
                }
                foreach (Pattern pattern in _patterns) {
                    pattern.Walk(walker);
                }
                Rest?.Walk(walker);
            }
            walker.PostWalk(this);
        }
    }
}
