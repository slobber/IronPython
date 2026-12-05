// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

using System;
using System.Linq;
using System.Runtime.InteropServices;

using IronPython.Compiler.Ast;
using IronPython.Runtime;
using IronPython.Runtime.Types;

using Microsoft.Scripting;
using Microsoft.Scripting.Utils;

using CompilerMatchAs = IronPython.Compiler.Ast.MatchAs;
using CompilerMatchCase = IronPython.Compiler.Ast.MatchCase;
using CompilerMatchClass = IronPython.Compiler.Ast.MatchClass;
using CompilerMatchMapping = IronPython.Compiler.Ast.MatchMapping;
using CompilerMatchOr = IronPython.Compiler.Ast.MatchOr;
using CompilerMatchSequence = IronPython.Compiler.Ast.MatchSequence;
using CompilerMatchSingleton = IronPython.Compiler.Ast.MatchSingleton;
using CompilerMatchStatement = IronPython.Compiler.Ast.MatchStatement;
using CompilerMatchStar = IronPython.Compiler.Ast.MatchStar;
using CompilerMatchValue = IronPython.Compiler.Ast.MatchValue;
using CompilerPattern = IronPython.Compiler.Ast.Pattern;
using CompilerExpression = IronPython.Compiler.Ast.Expression;
using CompilerTypeAliasStatement = IronPython.Compiler.Ast.TypeAliasStatement;
using TypeParameterExpression = IronPython.Compiler.Ast.TypeParameterExpression;

namespace IronPython.Modules {
    public static partial class _ast {
        [PythonType]
        public abstract class pattern : AST {
            protected pattern() {
                _attributes = PythonTuple.MakeTuple(
                    new[] {
                        nameof(lineno),
                        nameof(col_offset),
                        nameof(end_lineno),
                        nameof(end_col_offset)
                    });
            }

            internal abstract CompilerPattern RevertPattern();
        }

        [PythonType]
        public class MatchValue : pattern {
            public MatchValue() {
                _fields = AstNodeInitializer.GetFields<MatchValue>( nameof(value));
            }

            public MatchValue(expr value) : this() {
                this.value = value;
            }

            public expr value { get; set; }

            internal override CompilerPattern RevertPattern()
                => new CompilerMatchValue(value.Revert());
        }

        [PythonType]
        public class MatchSingleton : pattern {
            public MatchSingleton() {
                _fields = AstNodeInitializer.GetFields<MatchSingleton>( nameof(value));
            }

            public MatchSingleton(object value) : this() {
                this.value = value;
            }

            public object value { get; set; }

            internal override CompilerPattern RevertPattern()
                => new CompilerMatchSingleton(value);
        }

        [PythonType]
        public class MatchSequence : pattern {
            public MatchSequence() {
                _fields = AstNodeInitializer.GetFields<MatchSequence>( nameof(patterns));
                patterns = new PythonList();
            }

            public MatchSequence(PythonList patterns) : this() {
                if (patterns is not null) this.patterns = patterns;
            }

            public PythonList patterns { get; set; }

            internal override CompilerPattern RevertPattern()
                => new CompilerMatchSequence(RevertPatterns(patterns));
        }

        [PythonType]
        public class MatchMapping : pattern {
            public MatchMapping() {
                _fields = AstNodeInitializer.GetFields<MatchMapping>( nameof(keys), nameof(patterns), nameof(rest));
                keys = new PythonList();
                patterns = new PythonList();
            }

            public MatchMapping(
                PythonList keys,
                PythonList patterns,
                [Optional] string rest) : this() {
                if (keys is not null) this.keys = keys;
                if (patterns is not null) this.patterns = patterns;
                this.rest = rest;
            }

            public PythonList keys { get; set; }

            public PythonList patterns { get; set; }

            public string rest { get; set; }

            internal override CompilerPattern RevertPattern() {
                CompilerExpression[] revertedKeys =
                    new CompilerExpression[keys.Count];
                for (int i = 0; i < keys.Count; i++) {
                    revertedKeys[i] = ((expr)keys[i]).Revert();
                }
                return new CompilerMatchMapping(
                    revertedKeys,
                    RevertPatterns(patterns),
                    CaptureName(rest));
            }
        }

        [PythonType]
        public class MatchClass : pattern {
            public MatchClass() {
                _fields = AstNodeInitializer.GetFields<MatchClass>( nameof(cls), nameof(patterns), nameof(kwd_attrs), nameof(kwd_patterns));
                patterns = new PythonList();
                kwd_attrs = new PythonList();
                kwd_patterns = new PythonList();
            }

            public MatchClass(
                expr cls,
                [Optional] PythonList patterns,
                [Optional] PythonList kwd_attrs,
                [Optional] PythonList kwd_patterns) : this() {
                this.cls = cls;
                if (patterns is not null) this.patterns = patterns;
                if (kwd_attrs is not null) this.kwd_attrs = kwd_attrs;
                if (kwd_patterns is not null) {
                    this.kwd_patterns = kwd_patterns;
                }
            }

            public expr cls { get; set; }

            public PythonList patterns { get; set; }

            public PythonList kwd_attrs { get; set; }

            public PythonList kwd_patterns { get; set; }

            internal override CompilerPattern RevertPattern() {
                string[] attributes = new string[kwd_attrs.Count];
                for (int i = 0; i < attributes.Length; i++) {
                    attributes[i] = (string)kwd_attrs[i];
                }
                return new CompilerMatchClass(
                    cls.Revert(),
                    RevertPatterns(patterns),
                    attributes,
                    RevertPatterns(kwd_patterns));
            }
        }

        [PythonType]
        public class MatchStar : pattern {
            public MatchStar() {
                _fields = AstNodeInitializer.GetFields<MatchStar>( nameof(name));
            }

            public MatchStar([Optional] string name) : this() {
                this.name = name;
            }

            public string name { get; set; }

            internal override CompilerPattern RevertPattern()
                => new CompilerMatchStar(CaptureName(name));
        }

        [PythonType]
        public class MatchAs : pattern {
            public MatchAs() {
                _fields = AstNodeInitializer.GetFields<MatchAs>( nameof(pattern), nameof(name));
            }

            public MatchAs(
                [Optional] pattern pattern,
                [Optional] string name) : this() {
                this.pattern = pattern;
                this.name = name;
            }

            public pattern pattern { get; set; }

            public string name { get; set; }

            internal override CompilerPattern RevertPattern()
                => new CompilerMatchAs(
                    pattern?.RevertPattern(),
                    CaptureName(name));
        }

        [PythonType]
        public class MatchOr : pattern {
            public MatchOr() {
                _fields = AstNodeInitializer.GetFields<MatchOr>( nameof(patterns));
                patterns = new PythonList();
            }

            public MatchOr(PythonList patterns) : this() {
                if (patterns is not null) this.patterns = patterns;
            }

            public PythonList patterns { get; set; }

            internal override CompilerPattern RevertPattern()
                => new CompilerMatchOr(RevertPatterns(patterns));
        }

        [PythonType]
        public class match_case : AST {
            public match_case() {
                _fields = AstNodeInitializer.GetFields<match_case>( nameof(pattern), nameof(guard), nameof(body));
                body = new PythonList();
            }

            public match_case(
                pattern pattern,
                [Optional] expr guard,
                [Optional] PythonList body) : this() {
                this.pattern = pattern;
                this.guard = guard;
                if (body is not null) this.body = body;
            }

            public pattern pattern { get; set; }

            public expr guard { get; set; }

            public PythonList body { get; set; }
        }

        [PythonType]
        public class Match : stmt {
            public Match() {
                _fields = AstNodeInitializer.GetFields<Match>( nameof(subject), nameof(cases));
                cases = new PythonList();
            }

            public Match(expr subject, [Optional] PythonList cases) : this() {
                this.subject = subject;
                if (cases is not null) this.cases = cases;
            }

            internal Match(MatchStatement statement) : this() {
                subject = AST.Convert(statement.Subject);
                foreach (MatchCase matchCase in statement.Cases) {
                    match_case converted = new(
                        ConvertPattern(matchCase.Pattern),
                        matchCase.Guard is null
                            ? null
                            : AST.Convert(matchCase.Guard),
                        ConvertStatements(matchCase.Body));
                    cases.AddNoLock(converted);
                }
            }

            public expr subject { get; set; }

            public PythonList cases { get; set; }

            internal override Statement Revert() {
                CompilerMatchCase[] revertedCases =
                    new CompilerMatchCase[cases.Count];
                for (int i = 0; i < revertedCases.Length; i++) {
                    match_case value = (match_case)cases[i];
                    revertedCases[i] = new CompilerMatchCase(
                        value.pattern.RevertPattern(),
                        value.guard?.Revert(),
                        RevertStmts(value.body));
                }
                return new CompilerMatchStatement(
                    subject.Revert(),
                    revertedCases);
            }
        }

        [PythonType]
        public abstract class type_param : AST {
            protected type_param() {
                _attributes = PythonTuple.MakeTuple(
                    new[] {
                        nameof(lineno),
                        nameof(col_offset),
                        nameof(end_lineno),
                        nameof(end_col_offset)
                    });
            }

            internal abstract TypeParameterExpression RevertTypeParameter();
        }

        [PythonType]
        public class TypeVar : type_param {
            public TypeVar() {
                _fields = AstNodeInitializer.GetFields<TypeVar>( nameof(name), nameof(bound), nameof(default_value));
            }

            public TypeVar(
                string name,
                [Optional] expr bound,
                [Optional] expr default_value) : this() {
                this.name = name;
                this.bound = bound;
                this.default_value = default_value;
            }

            public string name { get; set; }

            public expr bound { get; set; }

            public expr default_value { get; set; }

            internal override TypeParameterExpression RevertTypeParameter()
                => new(
                    "TypeVar",
                    name,
                    bound?.Revert(),
                    default_value?.Revert());
        }

        [PythonType]
        public class ParamSpec : type_param {
            public ParamSpec() {
                _fields = AstNodeInitializer.GetFields<ParamSpec>( nameof(name), nameof(default_value));
            }

            public ParamSpec(
                string name,
                [Optional] expr default_value) : this() {
                this.name = name;
                this.default_value = default_value;
            }

            public string name { get; set; }

            public expr default_value { get; set; }

            internal override TypeParameterExpression RevertTypeParameter()
                => new(
                    "ParamSpec",
                    name,
                    null,
                    default_value?.Revert());
        }

        [PythonType]
        public class TypeVarTuple : type_param {
            public TypeVarTuple() {
                _fields = AstNodeInitializer.GetFields<TypeVarTuple>( nameof(name), nameof(default_value));
            }

            public TypeVarTuple(
                string name,
                [Optional] expr default_value) : this() {
                this.name = name;
                this.default_value = default_value;
            }

            public string name { get; set; }

            public expr default_value { get; set; }

            internal override TypeParameterExpression RevertTypeParameter()
                => new(
                    "TypeVarTuple",
                    name,
                    null,
                    default_value?.Revert());
        }

        [PythonType]
        public class TypeAlias : stmt {
            public TypeAlias() {
                _fields = AstNodeInitializer.GetFields<TypeAlias>( nameof(name), nameof(type_params), nameof(value));
                type_params = new PythonList();
            }

            public TypeAlias(
                expr name,
                [Optional] PythonList type_params,
                expr value) : this() {
                this.name = name;
                if (type_params is not null) {
                    this.type_params = type_params;
                }
                this.value = value;
            }

            internal TypeAlias(TypeAliasStatement statement) : this() {
                name = new Name(
                    (string)AstNodeInitializer.NormalizeIdentifierValue(
                        nameof(Name.id),
                        statement.Name),
                    Store.Instance,
                    statement.Start.Line,
                    statement.Start.Column - 1);
                name.SetSourceSpan(
                    statement.NameStartIndex,
                    statement.NameEndIndex);
                foreach (TypeParameterExpression typeParameter
                    in statement.TypeParameters) {
                    type_params.AddNoLock(ConvertTypeParameter(typeParameter));
                }
                value = AST.Convert(statement.Value);
            }

            public expr name { get; set; }

            public PythonList type_params { get; set; }

            public expr value { get; set; }

            internal override Statement Revert() {
                TypeParameterExpression[] revertedTypeParameters =
                    new TypeParameterExpression[type_params.Count];
                for (int i = 0; i < revertedTypeParameters.Length; i++) {
                    revertedTypeParameters[i] =
                        ((type_param)type_params[i]).RevertTypeParameter();
                }
                return new CompilerTypeAliasStatement(
                    ((Name)name).id,
                    revertedTypeParameters,
                    value.Revert());
            }
        }

        private static pattern ConvertPattern(CompilerPattern pattern) {
            pattern converted = pattern switch {
                CompilerMatchValue value =>
                    new MatchValue(AST.Convert(value.Value)),
                CompilerMatchSingleton singleton =>
                    new MatchSingleton(singleton.Value),
                CompilerMatchSequence sequence =>
                    new MatchSequence(ConvertPatterns(sequence.Patterns)),
                CompilerMatchMapping mapping =>
                    ConvertPattern(mapping),
                CompilerMatchClass matchClass =>
                    ConvertPattern(matchClass),
                CompilerMatchStar star =>
                    new MatchStar(star.Capture?.Name),
                CompilerMatchAs matchAs =>
                    new MatchAs(
                        matchAs.Pattern is null
                            ? null
                            : ConvertPattern(matchAs.Pattern),
                        matchAs.Capture?.Name),
                CompilerMatchOr matchOr =>
                    new MatchOr(ConvertPatterns(matchOr.Patterns)),
                _ => throw new ArgumentTypeException(
                    "Unexpected pattern type: " + pattern.GetType())
            };
            converted.SetSourceLocation(pattern);
            FinalizeParsedPattern(converted);
            return converted;
        }

        private static MatchMapping ConvertPattern(
            CompilerMatchMapping pattern) {
            PythonList keys = new();
            foreach (CompilerExpression key in pattern.Keys) {
                keys.AddNoLock(AST.Convert(key));
            }
            return new MatchMapping(
                keys,
                ConvertPatterns(pattern.Patterns),
                pattern.Rest?.Name);
        }

        private static MatchClass ConvertPattern(
            CompilerMatchClass pattern) {
            PythonList keywordNames = new();
            foreach (string name in pattern.KeywordNames) {
                keywordNames.AddNoLock(name);
            }
            return new MatchClass(
                AST.Convert(pattern.Cls),
                ConvertPatterns(pattern.Patterns),
                keywordNames,
                ConvertPatterns(pattern.KeywordPatterns));
        }

        private static PythonList ConvertPatterns(
            System.Collections.Generic.IReadOnlyList<CompilerPattern> patterns) {
            PythonList converted = new(patterns.Count);
            foreach (CompilerPattern pattern in patterns) {
                converted.AddNoLock(ConvertPattern(pattern));
            }
            return converted;
        }

        private static type_param ConvertTypeParameter(
            TypeParameterExpression typeParameter) {
            expr bound = typeParameter.Bound is null
                ? null
                : AST.Convert(typeParameter.Bound);
            if (typeParameter.Constraints.Count != 0) {
                var constraintTuple = new TupleExpression(
                    false,
                    typeParameter.Constraints.ToArray());
                int constraintStart = typeParameter.Constraints
                    .Min(item => item.StartIndex) - 1;
                int constraintEnd = typeParameter.Constraints
                    .Max(item => item.EndIndex) + 1;
                constraintTuple.SetLoc(
                    _conversionGlobalParent!,
                    constraintStart,
                    constraintEnd);
                bound = AST.Convert(constraintTuple);
                SourceLocation endLocation =
                    _conversionGlobalParent!
                        .IndexToLocation(constraintEnd);
                bound.SetEndLocation(
                    endLocation.Line,
                    endLocation.Column - 1);
            }

            type_param converted = typeParameter.Kind switch {
                "ParamSpec" => new ParamSpec(
                    typeParameter.Name,
                    typeParameter.DefaultValue is null
                        ? null
                        : AST.Convert(typeParameter.DefaultValue)),
                "TypeVarTuple" => new TypeVarTuple(
                    typeParameter.Name,
                    typeParameter.DefaultValue is null
                        ? null
                        : AST.Convert(typeParameter.DefaultValue)),
                _ => new TypeVar(
                    typeParameter.Name,
                    bound,
                    typeParameter.DefaultValue is null
                        ? null
                        : AST.Convert(typeParameter.DefaultValue))
            };
            converted.SetSourceLocation(typeParameter);
            FinalizeParsedTypeParameter(converted);
            return converted;
        }

        private static PythonList ConvertTypeParameters(
            System.Collections.Generic.IReadOnlyList<TypeParameterExpression>
                typeParameters) {
            PythonList converted = new(typeParameters.Count);
            foreach (TypeParameterExpression typeParameter in typeParameters) {
                converted.AddNoLock(ConvertTypeParameter(typeParameter));
            }
            return converted;
        }

        private static PythonList ConvertDecorators(
            System.Collections.Generic.IList<CompilerExpression> decorators) {
            if (decorators is null) {
                return new PythonList();
            }
            PythonList converted = new(decorators.Count);
            foreach (CompilerExpression decorator in decorators) {
                expr convertedDecorator = AST.Convert(decorator);
                if (_conversionSource is not null) {
                    int lineStart = FindLineStart(
                        decorator.Start.Line);
                    int marker = _conversionSource.IndexOf(
                        '@',
                        lineStart);
                    if (marker >= 0) {
                        int decoratorStart = marker + 1;
                        convertedDecorator.SetSourceSpan(
                            decoratorStart,
                            decorator.EndIndex);
                        if (convertedDecorator.col_offset == 0) {
                            convertedDecorator.ShiftSourceLocation(
                                0,
                                1);
                        }
                    }
                }
                converted.AddNoLock(convertedDecorator);
            }
            return converted;
        }

        private static int FindLineStart(int line) {
            int lineStart = 0;
            for (int current = 1;
                current < line && lineStart < _conversionSource.Length;
                current++) {
                int newline = _conversionSource.IndexOf(
                    '\n',
                    lineStart);
                if (newline < 0) {
                    return lineStart;
                }
                lineStart = newline + 1;
            }
            return lineStart;
        }

        private static CompilerPattern[] RevertPatterns(PythonList patterns) {
            CompilerPattern[] reverted = new CompilerPattern[patterns.Count];
            for (int i = 0; i < reverted.Length; i++) {
                reverted[i] = ((pattern)patterns[i]).RevertPattern();
            }
            return reverted;
        }

        private static TypeParameterExpression[] RevertTypeParameters(
            PythonList typeParameters) {
            TypeParameterExpression[] reverted =
                new TypeParameterExpression[typeParameters.Count];
            for (int i = 0; i < reverted.Length; i++) {
                reverted[i] =
                    ((type_param)typeParameters[i]).RevertTypeParameter();
            }
            return reverted;
        }

        private static NameExpression CaptureName(string name)
            => string.IsNullOrEmpty(name)
                ? null
                : new NameExpression(name);
    }
}
