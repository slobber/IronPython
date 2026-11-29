// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;

using MSAst = System.Linq.Expressions;

namespace IronPython.Compiler.Ast {
    using Ast = MSAst.Expression;

    public sealed class MatchClass : Pattern {
        private readonly Pattern[] _patterns;
        private readonly string[] _keywordNames;
        private readonly Pattern[] _keywordPatterns;

        public MatchClass(
            Expression cls,
            Pattern[] patterns,
            string[] keywordNames,
            Pattern[] keywordPatterns) {
            Cls = cls;
            _patterns = patterns;
            _keywordNames = keywordNames;
            _keywordPatterns = keywordPatterns;
        }

        public Expression Cls { get; }

        public IReadOnlyList<Pattern> Patterns => _patterns;

        public IReadOnlyList<string> KeywordNames => _keywordNames;

        public IReadOnlyList<Pattern> KeywordPatterns => _keywordPatterns;

        internal override MSAst.Expression ReduceTest(
            MSAst.Expression subject,
            PatternContext context) {
            MSAst.ParameterExpression cls = context.AddVariable("class");
            MSAst.ParameterExpression matchArgs =
                context.AddVariable("class_args", typeof(string[]));

            MSAst.Expression result = Ast.Call(
                AstMethods.MatchIsInstance,
                context.GlobalParent.LocalContext,
                subject,
                cls);

            if (_patterns.Length > 0) {
                result = PatternExpressions.And(
                    result,
                    Ast.Block(
                        Ast.Assign(
                            matchArgs,
                            Ast.Call(
                                AstMethods.MatchGetClassArgs,
                                context.GlobalParent.LocalContext,
                                cls,
                                Ast.Constant(_patterns.Length))),
                        PatternExpressions.And(
                            Ast.Call(
                                AstMethods.MatchValidateClassPattern,
                                matchArgs,
                                Ast.Constant(_keywordNames)),
                            ReduceClassArguments(
                                subject,
                                context,
                                matchArgs))));
            }

            for (int i = 0; i < _keywordPatterns.Length; i++) {
                MSAst.ParameterExpression attribute = context.AddVariable("attribute");
                result = PatternExpressions.And(
                    result,
                    PatternExpressions.AssignThen(
                        attribute,
                        Ast.Call(
                            AstMethods.GetBoundAttr,
                            context.GlobalParent.LocalContext,
                            subject,
                            Ast.Constant(_keywordNames[i])),
                        _keywordPatterns[i].ReduceTest(attribute, context)));
            }

            MSAst.Expression classExpression = Cls is NameExpression name
                ? Ast.Call(
                    AstMethods.LookupNameFromCurrentFrame,
                    Ast.Constant(name.Name))
                : Cls;
            return Ast.Block(
                Ast.Assign(cls, PatternExpressions.Object(classExpression)),
                result);
        }

        private MSAst.Expression ReduceClassArguments(
            MSAst.Expression subject,
            PatternContext context,
            MSAst.ParameterExpression matchArgs) {
            MSAst.Expression result = Ast.Constant(true);
            for (int i = 0; i < _patterns.Length; i++) {
                MSAst.ParameterExpression attribute = context.AddVariable("attribute");
                result = PatternExpressions.And(
                    result,
                    PatternExpressions.AssignThen(
                        attribute,
                        Ast.Call(
                            AstMethods.MatchGetClassAttribute,
                            context.GlobalParent.LocalContext,
                            subject,
                            matchArgs,
                            Ast.Constant(i)),
                        _patterns[i].ReduceTest(attribute, context)));
            }
            return result;
        }

        internal override void CollectCaptures(IList<NameExpression> captures) {
            foreach (Pattern pattern in _patterns) {
                pattern.CollectCaptures(captures);
            }
            foreach (Pattern pattern in _keywordPatterns) {
                pattern.CollectCaptures(captures);
            }
        }

        internal override void WalkValueExpressions(PythonWalker walker) {
            Cls.Walk(walker);
            foreach (Pattern pattern in _patterns) {
                pattern.WalkValueExpressions(walker);
            }
            foreach (Pattern pattern in _keywordPatterns) {
                pattern.WalkValueExpressions(walker);
            }
        }

        public override void Walk(PythonWalker walker) {
            if (walker.Walk(this)) {
                Cls.Walk(walker);
                foreach (Pattern pattern in _patterns) {
                    pattern.Walk(walker);
                }
                foreach (Pattern pattern in _keywordPatterns) {
                    pattern.Walk(walker);
                }
            }
            walker.PostWalk(this);
        }
    }
}
