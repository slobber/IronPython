// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.
//
// Copyright (c) Jeff Hardy 2010.
// Copyright (c) Dan Eloff 2008-2009.
//

using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Dynamic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

using IronPython.Compiler;
using IronPython.Compiler.Ast;
using IronPython.Runtime;
using IronPython.Runtime.Binding;
using IronPython.Runtime.Exceptions;
using IronPython.Runtime.Operations;
using IronPython.Runtime.Types;

using Microsoft.Scripting;
using Microsoft.Scripting.Runtime;
using Microsoft.Scripting.Utils;

using SpecialName = System.Runtime.CompilerServices.SpecialNameAttribute;
using AstExpression = IronPython.Compiler.Ast.Expression;
using DynamicExpression = System.Linq.Expressions.Expression;
using Generic = System.Collections.Generic;

[assembly: PythonModule("_ast", typeof(IronPython.Modules._ast))]
namespace IronPython.Modules {
    public static partial class _ast {
        public const string __version__ = "62047";
        public const int PyCF_SOURCE_IS_UTF8 = 0x0100;
        public const int PyCF_DONT_IMPLY_DEDENT = 0x0200;
        public const int PyCF_ONLY_AST = 0x400;
        public const int PyCF_IGNORE_COOKIE = 0x0800;
        public const int PyCF_TYPE_COMMENTS = 0x1000;
        public const int PyCF_ALLOW_TOP_LEVEL_AWAIT = 0x2000;
        public const int PyCF_ALLOW_INCOMPLETE_INPUT = 0x4000;
        public const int PyCF_OPTIMIZED_AST =
            PyCF_ONLY_AST | 0x8000;

        [ThreadStatic]
        private static PythonAst _conversionGlobalParent;

        [ThreadStatic]
        private static string _conversionSource;

        [ThreadStatic]
        private static bool _conversionSourceIsAscii;

        [ThreadStatic]
        private static Dictionary<string, string> _identifierNormalizationCache;

        internal static Dictionary<string, string> IdentifierNormalizationCache {
            get => _identifierNormalizationCache;
            set => _identifierNormalizationCache = value;
        }

        [SpecialName]
        public static void PerformModuleReload(
            PythonContext context,
            PythonDictionary moduleDict) {
            _install_match_args(DefaultContext.Default);
            moduleDict[nameof(Builtin.Ellipsis)] = Builtin.Ellipsis;
        }

        public static bool _is_deleted(object value) => false;

        internal static bool IsAstType(
            PythonType pythonType,
            Type astType) {
            return pythonType.Name == astType.Name
                && astType.IsAssignableFrom(
                    pythonType.UnderlyingSystemType);
        }

        internal static PythonTuple GetMatchArgs(
            PythonType pythonType) {
            if (!typeof(AST).IsAssignableFrom(
                    pythonType.UnderlyingSystemType)) {
                return null;
            }
            Type type = pythonType.UnderlyingSystemType;
            if (type.IsAbstract) {
                return PythonTuple.EMPTY;
            }
            if (type.GetConstructor(
                    System.Reflection.BindingFlags.Instance
                        | System.Reflection.BindingFlags.Public
                        | System.Reflection.BindingFlags.NonPublic,
                    binder: null,
                    Type.EmptyTypes,
                    modifiers: null) is null) {
                return PythonTuple.EMPTY;
            }
            var instance = (AST)Activator.CreateInstance(
                type,
                nonPublic: true);
            return instance._fields;
        }

        internal static string GetExprDoc(CodeContext context) {
            PythonType exprType = DynamicHelpers.GetPythonTypeFromType(
                typeof(expr));
            PythonList subclasses = exprType.__subclasses__(context);
            if (subclasses.Count == 0) {
                return string.Empty;
            }

            var lines = new List<string>();
            for (int i = 0; i < subclasses.Count; i++) {
                string text = PythonOps.GetBoundAttr(
                    context,
                    subclasses[i],
                    "__doc__") as string ?? string.Empty;
                lines.Add(i == 0 ? "expr = " + text : "     | " + text);
            }
            return string.Join("\n", lines);
        }

        internal static string NormalizeAstDocumentation(
            string documentation) {
            if (string.IsNullOrEmpty(documentation)) {
                return string.Empty;
            }
            string[] lines = documentation
                .Replace("\r\n", "\n")
                .Replace('\r', '\n')
                .Split('\n', StringSplitOptions.RemoveEmptyEntries);
            return lines.Length == 0
                ? string.Empty
                : lines[lines.Length - 1];
        }

        private class ThrowingErrorSink : ErrorSink {
            public static new readonly ThrowingErrorSink/*!*/ Default = new ThrowingErrorSink();

            private ThrowingErrorSink() {
            }

            public override void Add(SourceUnit sourceUnit, string message, SourceSpan span, int errorCode, Severity severity) {
                if (severity == Severity.Warning) {
                    PythonOps.SyntaxWarning(message, sourceUnit, span, errorCode);
                } else {
                    throw PythonOps.SyntaxError(message, sourceUnit, span, errorCode);
                }
            }
        }

        internal static PythonAst ConvertToPythonAst(
            CodeContext codeContext,
            AST source,
            string filename,
            bool validate = true) {
            if (validate) {
                AstNodeInitializer.Validate(source);
            }
            Statement stmt;
            PythonCompilerOptions options = new PythonCompilerOptions(ModuleOptions.ExecOrEvalCode);
            SourceUnit unit = new SourceUnit(codeContext.LanguageContext, NullTextContentProvider.Null, filename, SourceCodeKind.AutoDetect);
            CompilerContext compilerContext = new CompilerContext(unit, options, ErrorSink.Default);
            bool printExpression = false;

            if (source is Expression) {
                Expression exp = (Expression)source;
                stmt = new ReturnStatement(expr.Revert(exp.body));
            } else if (source is Module) {
                Module module = (Module)source;
                stmt = _ast.stmt.RevertStmts(module.body);
            } else if (source is Interactive) {
                Interactive interactive = (Interactive)source;
                stmt = _ast.stmt.RevertStmts(interactive.body);
                printExpression = true;
            } else
                throw PythonOps.TypeError("unsupported type of AST: {0}", source.GetType());

            return new PythonAst(stmt, false, ModuleOptions.ExecOrEvalCode, printExpression, compilerContext, Array.Empty<int>());
        }

        internal static AST BuildAst(
            CodeContext context,
            SourceUnit sourceUnit,
            string sourceCode,
            PythonCompilerOptions opts,
            string mode,
            bool typeComments = false,
            int optimize = 0,
            string moduleName = null,
            bool optimizedAst = false,
            bool? sourceIsAscii = null) {
            using (Parser parser = Parser.CreateParser(
                new CompilerContext(sourceUnit, opts, ThrowingErrorSink.Default),
                (PythonOptions)context.LanguageContext.Options,
                sourceCode)) {

                parser.AllowTopLevelAwait = true;
                parser.AllowTopLevelFlowControl = true;
                PythonAst ast = parser.ParseFile(true);
                PythonAst previousParent = _conversionGlobalParent;
                string previousSource = _conversionSource;
                bool previousSourceIsAscii =
                    _conversionSourceIsAscii;
                _conversionGlobalParent = ast;
                _conversionSource = sourceCode;
                _conversionSourceIsAscii =
                    sourceIsAscii
                    ?? Ascii.IsValid(_conversionSource);
                IdentifierNormalizationCache ??=
                    new Dictionary<string, string>(
                        StringComparer.Ordinal);
                try {
                    WarnSyntaxWarnings(
                        sourceUnit,
                        _conversionSource,
                        moduleName);
                    AST result = ConvertToAST(ast, mode);
                    NormalizeUtf8Locations(
                        result);
                    if (typeComments && result is Module module) {
                        module.type_ignores = ParseTypeIgnores(
                            sourceCode);
                    }
                    if (optimize > 0 || optimizedAst) {
                        AstOptimizer.Optimize(
                            result,
                            optimize,
                            optimizedAst);
                    }
                    return result;
                } finally {
                    _conversionGlobalParent = previousParent;
                    _conversionSource = previousSource;
                    _conversionSourceIsAscii =
                        previousSourceIsAscii;
                }
            }
        }

        internal static AST OptimizeAst(
            AST source,
            int optimizeLevel,
            bool optimizedAst = false) {
            if (optimizeLevel > 0 || optimizedAst) {
                AstOptimizer.Optimize(
                    source,
                    optimizeLevel,
                    optimizedAst);
            }
            return source;
        }

        private static PythonList ParseTypeIgnores(string source) {
            PythonList typeIgnores = new();
            string[] lines = source.Split('\n');
            for (int i = 0; i < lines.Length; i++) {
                string line = lines[i].TrimEnd('\r');
                int comment = line.IndexOf('#');
                if (comment < 0) {
                    continue;
                }

                string text = line.Substring(comment + 1).TrimStart();
                const string prefix = "type:";
                if (!text.StartsWith(prefix, StringComparison.Ordinal)) {
                    continue;
                }

                text = text.Substring(prefix.Length).TrimStart();
                const string ignore = "ignore";
                if (!text.StartsWith(ignore, StringComparison.Ordinal)) {
                    continue;
                }

                string tag = text.Substring(ignore.Length).Trim();
                typeIgnores.AddNoLock(new TypeIgnore(i + 1, tag));
            }
            return typeIgnores;
        }

        private static mod ConvertToAST(PythonAst pythonAst, string kind) {
            ContractUtils.RequiresNotNull(pythonAst, nameof(pythonAst));
            ContractUtils.RequiresNotNull(kind, nameof(kind));
            return ConvertToAST((SuiteStatement)pythonAst.Body, kind);
        }

        private static mod ConvertToAST(SuiteStatement suite, string kind) {
            ContractUtils.RequiresNotNull(suite, nameof(suite));
            ContractUtils.RequiresNotNull(kind, nameof(kind));
            switch (kind) {
                case "exec":
                    return new Module(suite);
                case "eval":
                    return new Expression(suite);
                case "single":
                    return new Interactive(suite);
                default:
                    throw new ArgumentException("kind must be 'exec' or 'eval' or 'single'");
            }
        }

        public static void _install_match_args(CodeContext context) {
            foreach (Type type in typeof(_ast).GetNestedTypes()) {
                if (!typeof(AST).IsAssignableFrom(type)) {
                    continue;
                }

                PythonType pythonType = DynamicHelpers.GetPythonTypeFromType(type);
                AST instance = type.IsAbstract ? null : CreateMetadataInstance(type);
                PythonTuple fields = instance?._fields ?? PythonTuple.EMPTY;
                PythonTuple attributes = instance?._attributes;
                if (attributes is null || attributes.Count == 0) {
                    attributes = GetDefaultAttributes(type);
                }

                AstNodeInitializer.RegisterMetadata(type, fields, attributes);
                pythonType.SetSystemMember("__match_args__", fields);
                pythonType.SetSystemMember("_fields", fields);
                pythonType.SetSystemMember("_attributes", attributes);
                pythonType.SetSystemMember(
                    "_field_types",
                    AstNodeInitializer.CreateFieldTypes(pythonType, fields));
                pythonType.SetSystemAnnotations(
                    AstNodeInitializer.CreateFieldTypes(pythonType, fields));

                string documentation = AstDocumentation.GetDocumentation(
                    pythonType.Name);
                if (documentation is not null) {
                    pythonType.SetSystemMember(
                        "__doc__",
                        documentation);
                }
            }

            static AST CreateMetadataInstance(Type type) {
                if (type.GetField(
                        "Instance",
                        System.Reflection.BindingFlags.Static
                            | System.Reflection.BindingFlags.Public
                            | System.Reflection.BindingFlags.NonPublic)
                    ?.GetValue(null) is AST singleton) {
                    return singleton;
                }

                if (type.GetConstructor(
                        System.Reflection.BindingFlags.Instance
                            | System.Reflection.BindingFlags.Public
                            | System.Reflection.BindingFlags.NonPublic,
                        binder: null,
                        Type.EmptyTypes,
                        modifiers: null) is not null) {
                    return (AST)Activator.CreateInstance(type, nonPublic: true);
                }

                return (AST)System.Runtime.CompilerServices.RuntimeHelpers
                    .GetUninitializedObject(type);
            }

            static PythonTuple GetDefaultAttributes(Type type) {
                if (typeof(expr).IsAssignableFrom(type)
                    || typeof(stmt).IsAssignableFrom(type)
                    || typeof(mod).IsAssignableFrom(type)
                    || typeof(pattern).IsAssignableFrom(type)
                    || typeof(type_param).IsAssignableFrom(type)
                    || typeof(alias).IsAssignableFrom(type)
                    || typeof(keyword).IsAssignableFrom(type)
                    || typeof(ArgType).IsAssignableFrom(type)) {
                    return PythonTuple.MakeTuple(
                        nameof(AST.lineno),
                        nameof(AST.col_offset),
                        nameof(AST.end_lineno),
                        nameof(AST.end_col_offset));
                }

                return PythonTuple.EMPTY;
            }

        }

        public static bool _is_abstract([NotNone] PythonType type)
            => type.UnderlyingSystemType.IsAbstract;

        [PythonType]
        public class AST : IPythonObject, IDynamicMetaObjectProvider {
            private sealed class DeletedFieldValue : IDeletedValueMarker {
            }

            private static readonly object DeletedField =
                new DeletedFieldValue();
            private static readonly PythonTuple LocationAttributes =
                PythonTuple.MakeTuple(
                    nameof(lineno),
                    nameof(col_offset),
                    nameof(end_lineno),
                    nameof(end_col_offset));
            private static readonly ConcurrentDictionary<
                (Type Type, string Name),
                System.Reflection.PropertyInfo> PropertyCache = new();

            protected int? _lineno; // both lineno and col_offset are expected to be int, in cpython anything is accepted
            protected int? _col_offset;
            protected int? _end_lineno;
            protected int? _end_col_offset;
            private bool _hasInvalidLocationArgument;
            private PythonDictionary _customAttributes;
            private PythonType _pythonType;
            private object[] _slots;
            internal bool _isParsedAst;

            public PythonTuple _fields { get; protected set; } = PythonTuple.EMPTY;

            public PythonDictionary _field_types
                => AstNodeInitializer.GetFieldTypes(this);

            public PythonTuple _attributes { get; protected set; } = PythonTuple.EMPTY;

            public PythonDictionary __dict__ => EnsureCustomAttributes();

            public object __getattribute__(
                CodeContext context,
                string name) {
                if (_customAttributes is not null
                    && _customAttributes.TryGetValue(name, out object value)) {
                    if (IsDeletedField(value)) {
                        throw PythonOps.AttributeError(
                            "'{0}' object has no attribute '{1}'",
                            PythonOps.GetPythonTypeName(this),
                            name);
                    }
                    return value;
                }
                if (name == "__dict__") {
                    return __dict__;
                }
                if (name == "__match_args__") {
                    return _fields;
                }
                if (name == "__class__") {
                    return DynamicHelpers.GetPythonType(this);
                }
                return ObjectOps.__getattribute__(context, this, name);
            }

            public object __getattr__(CodeContext context, string name) {
                if (_customAttributes is not null
                    && _customAttributes.TryGetValue(name, out object value)) {
                    if (IsDeletedField(value)) {
                        throw PythonOps.AttributeError(
                            "'{0}' object has no attribute '{1}'",
                            PythonOps.GetPythonTypeName(this),
                            name);
                    }
                    return value;
                }
                throw PythonOps.AttributeError(
                    "'{0}' object has no attribute '{1}'",
                    PythonOps.GetPythonTypeName(this),
                    name);
            }

            public void __setattr__(
                CodeContext context,
                string name,
                object value) {
                if (name == "_fields") {
                    EnsureCustomAttributes()[name] = value;
                    return;
                }
                var property = GetCachedProperty(name);
                if (property is not null
                    && property.CanWrite) {
                    try {
                        property.SetValue(this, value);
                        _customAttributes?.Remove(name);
                    } catch (ArgumentException) {
                        EnsureCustomAttributes()[name] = value;
                    } catch (System.Reflection.TargetInvocationException e)
                        when (e.InnerException is ArgumentException
                            or InvalidCastException) {
                        EnsureCustomAttributes()[name] = value;
                    }
                } else {
                    EnsureCustomAttributes()[name] = value;
                }
            }

            public void __delattr__(CodeContext context, string name) {
                if (_customAttributes is not null
                        && _customAttributes.ContainsKey(name)
                    || GetCachedProperty(name) is not null) {
                    EnsureCustomAttributes()[name] = DeletedField;
                    return;
                }
                throw PythonOps.AttributeError(
                    "'{0}' object has no attribute '{1}'",
                    PythonOps.GetPythonTypeName(this),
                    name);
            }

            DynamicMetaObject IDynamicMetaObjectProvider.GetMetaObject(
                System.Linq.Expressions.Expression parameter)
                => new MetaUserObject(
                    parameter,
                    BindingRestrictions.Empty,
                    null,
                    this);

            private PythonDictionary EnsureCustomAttributes() {
                if (_customAttributes is null) {
                    _customAttributes = new PythonDictionary();
                }
                return _customAttributes;
            }

            internal static bool IsDeletedField(object value) =>
                ReferenceEquals(value, DeletedField)
                || ReferenceEquals(value, Uninitialized.Instance);

            internal bool IsAbstractType =>
                _pythonType?.UnderlyingSystemType.IsAbstract == true;

            PythonDictionary IPythonObject.Dict => _customAttributes;

            PythonDictionary IPythonObject.SetDict(PythonDictionary dict) {
                System.Threading.Interlocked.CompareExchange(
                    ref _customAttributes,
                    dict,
                    null);
                return _customAttributes;
            }

            bool IPythonObject.ReplaceDict(PythonDictionary dict) {
                return System.Threading.Interlocked.CompareExchange(
                    ref _customAttributes,
                    dict,
                    null) is null;
            }

            PythonType IPythonObject.PythonType
                => _pythonType ?? DynamicHelpers.GetPythonTypeFromType(GetType());

            void IPythonObject.SetPythonType(PythonType newType) {
                if (newType.IsSystemType) {
                    throw PythonOps.TypeError(
                        "__class__ assignment can only be performed on user defined types");
                }
                _pythonType = newType;
            }

            object[] IPythonObject.GetSlots() => _slots;

            object[] IPythonObject.GetSlotsCreate() {
                if (_slots is null) {
                    System.Threading.Interlocked.CompareExchange(
                        ref _slots,
                        new object[1],
                        null);
                }
                return _slots;
            }

            public static object __new__(
                CodeContext context,
                [NotNone] PythonType pythonType,
                [ParamDictionary] IDictionary<object, object> kwargs,
                [NotNone] params object[] args) {
                if (pythonType.UnderlyingSystemType.IsAbstract) {
                    PythonOps.Warn(
                        context,
                        PythonExceptions.DeprecationWarning,
                        pythonType.UnderlyingSystemType == typeof(AST)
                            ? "Instantiating abstract AST node class AST is deprecated"
                            : "{0} constructor is deprecated",
                        pythonType.UnderlyingSystemType == typeof(AST)
                            ? null
                            : pythonType.Name);
                    return new AST {
                        _pythonType = pythonType
                    };
                }
                object result;
                if (!pythonType.IsSystemType) {
                    System.Reflection.ConstructorInfo typeConstructor =
                        pythonType.UnderlyingSystemType
                            .GetConstructors(
                                System.Reflection.BindingFlags.Instance
                                | System.Reflection.BindingFlags.Public
                                | System.Reflection.BindingFlags.NonPublic)
                            .FirstOrDefault(candidate => {
                                System.Reflection.ParameterInfo[] parameters =
                                    candidate.GetParameters();
                                return parameters.Length == 0
                                    || parameters.Length == 1
                                    && parameters[0].ParameterType
                                        == typeof(PythonType)
                                || parameters.Length == 2
                                    && parameters[0].ParameterType
                                        == typeof(CodeContext)
                                    && parameters[1].ParameterType
                                        == typeof(PythonType);
                            });
                    result = typeConstructor is not null
                        ? typeConstructor.GetParameters().Length == 0
                            ? typeConstructor.Invoke(null)
                            : typeConstructor.GetParameters().Length == 1
                            ? typeConstructor.Invoke(
                                new object[] { pythonType })
                            : typeConstructor.Invoke(
                                new object[] { context, pythonType })
                        : CreateUninitializedUserAst(
                            context,
                            pythonType);
                } else {
                    result = pythonType.CreateInstance(context);
                }
                if (result is AST ast) {
                    ast._pythonType = pythonType;
                }
                return result;
            }

            private static AST CreateUninitializedUserAst(
                CodeContext context,
                PythonType pythonType) {
                Type systemType =
                    pythonType.UnderlyingSystemType.BaseType;
                while (systemType is not null
                    && !typeof(AST).IsAssignableFrom(systemType)) {
                    systemType = systemType.BaseType;
                }
                if (systemType is null || systemType.IsAbstract) {
                    return (AST)pythonType.CreateInstance(context);
                }

                var template = (AST)DynamicHelpers
                    .GetPythonTypeFromType(systemType)
                    .CreateInstance(context);
                var result = (AST)
                    System.Runtime.CompilerServices.RuntimeHelpers
                        .GetUninitializedObject(
                            pythonType.UnderlyingSystemType);
                result._fields = template._fields;
                result._attributes = template._attributes;
                result._pythonType = pythonType;
                result._customAttributes = new PythonDictionary();
                return result;
            }

            internal static object CreateInstance(
                CodeContext context,
                PythonType pythonType,
                IDictionary<object, object> kwargs,
                object[] args) {
                var result = (AST)__new__(
                    context,
                    pythonType,
                    kwargs,
                    args);
                result.__init__(context, kwargs, args);
                return result;
            }

            public object __replace__(
                CodeContext context,
                [ParamDictionary] IDictionary<object, object> keywordArgs) {
                var values = new Dictionary<object, object>();
                PythonTuple fields = GetSchemaTuple(
                    context,
                    "_fields");
                PythonTuple attributes = GetSchemaTuple(
                    context,
                    "_attributes");
                foreach (object field in fields) {
                    if (field is string name
                        && TryGetFieldValue(name, out object value)) {
                        values[name] = value;
                    }
                }
                foreach (object attribute in attributes) {
                    if (attribute is string name
                        && (TryGetFieldValue(name, out object value)
                            || PythonOps.TryGetBoundAttr(
                                context,
                                this,
                                name,
                                out value))) {
                        values[name] = value;
                    }
                }
                foreach (KeyValuePair<object, object> change
                    in keywordArgs) {
                    if (change.Key is not string name) {
                        PythonOps.Warn(
                            context,
                            PythonExceptions.DeprecationWarning,
                            "got an unexpected keyword argument {0}",
                            PythonOps.Repr(context, change.Key));
                        throw PythonOps.TypeError(
                            "got an unexpected keyword argument {0}",
                            PythonOps.Repr(context, change.Key));
                    }
                    if (!fields.Contains(name)
                        && !attributes.Contains(name)) {
                        throw PythonOps.TypeError(
                            "{0}.__init__ got an unexpected keyword argument '{1}'",
                            GetDisplayTypeName(context),
                            name);
                    }
                    values[name] = change.Value;
                }

                foreach (object field in fields) {
                    if (field is not string name
                        || values.ContainsKey(name)
                        || AstNodeInitializer.IsSequenceField(name)
                        || AstNodeInitializer.IsOptionalField(
                            this,
                            name)) {
                        continue;
                    }
                    throw PythonOps.TypeError(
                        "{0}.__init__ missing 1 required positional argument: '{1}'",
                        GetDisplayTypeName(context),
                        name);
                }
                var replacement = (AST)__new__(
                    context,
                    DynamicHelpers.GetPythonType(this),
                    new Dictionary<object, object>(),
                    Array.Empty<object>());
                PythonDictionary state = new();
                foreach (KeyValuePair<object, object> value
                    in values) {
                    state[value.Key] = value.Value;
                }
                AstNodeInitializer.Initialize(
                    context,
                    replacement,
                    Array.Empty<object>(),
                    state);
                return replacement;
            }

            private PythonTuple GetSchemaTuple(
                CodeContext context,
                string name) {
                PythonType type = DynamicHelpers.GetPythonType(this);
                if (!type.IsSystemType
                    && PythonOps.TryGetBoundAttr(
                        context,
                        type,
                        name,
                        out object value)
                    && value is IEnumerable values) {
                    return PythonTuple.MakeTuple(
                        values.Cast<object>().ToArray());
                }
                return name == "_fields"
                    ? _fields
                    : _attributes;
            }

            public void __init__(
                CodeContext context,
                [ParamDictionary] IDictionary<object, object> keywordArgs,
                [NotNone] params object[] positionalArgs) {
                if (GetType() == typeof(AST)) {
                    PythonOps.Warn(
                        context,
                        PythonExceptions.DeprecationWarning,
                        "AST constructor takes 0 positional arguments");
                    if (positionalArgs.Length != 0) {
                        throw PythonOps.TypeError(
                            "AST constructor takes 0 positional arguments");
                    }
                    if (PythonType.IsAstFieldsDeleted(GetType())) {
                        throw PythonOps.AttributeError(
                            "type object 'ast.AST' has no attribute '_fields'");
                    }
                }

                AstNodeInitializer.Initialize(
                    context,
                    this,
                    positionalArgs,
                    keywordArgs);
            }

            public string __repr__(CodeContext context) {
                var result = new StringBuilder();
                AppendRepr(context, result, 3);
                return result.ToString();
            }

            private void AppendRepr(
                CodeContext context,
                StringBuilder result,
                int depth) {
                string typeName = DynamicHelpers.GetPythonType(this).Name;
                if (depth == 0) {
                    result.Append(typeName);
                    result.Append("(...)");
                    return;
                }

                result.Append(typeName);
                result.Append('(');
                bool first = true;
                foreach (object field in _fields) {
                    if (field is not string name
                        || !TryGetFieldValue(name, out object value)) {
                        continue;
                    }
                    if (!first) {
                        result.Append(", ");
                    }
                    first = false;
                    result.Append(name);
                    result.Append('=');
                    AppendValueRepr(
                        context,
                        result,
                        value,
                        depth - 1);
                }
                result.Append(')');
            }

            private static void AppendValueRepr(
                CodeContext context,
                StringBuilder result,
                object value,
                int depth) {
                if (value is AST node) {
                    node.AppendRepr(context, result, depth);
                    return;
                }
                if (value is PythonList list) {
                    result.Append('[');
                    if (list.Count > 2) {
                        AppendValueRepr(
                            context,
                            result,
                            list[0],
                            depth);
                        result.Append(", ..., ");
                        AppendValueRepr(
                            context,
                            result,
                            list[list.Count - 1],
                            depth);
                    } else {
                        for (int i = 0; i < list.Count; i++) {
                            if (i != 0) {
                                result.Append(", ");
                            }
                            AppendValueRepr(
                                context,
                                result,
                                list[i],
                                depth);
                        }
                    }
                    result.Append(']');
                    return;
                }
                result.Append(PythonOps.Repr(context, value));
            }

            internal void SetFieldValue(
                CodeContext context,
                string name,
                object value) {
                value = AstNodeInitializer
                    .NormalizeIdentifierValue(
                        name,
                        value);
                System.Reflection.PropertyInfo property =
                    GetCachedProperty(name);
                if (property is not null) {
                    try {
                        property.SetValue(this, value, null);
                        _customAttributes?.Remove(name);
                    } catch (ArgumentException) {
                        EnsureCustomAttributes()[name] = value;
                    } catch (System.Reflection.TargetInvocationException e)
                        when (e.InnerException is ArgumentException
                            or InvalidCastException) {
                        EnsureCustomAttributes()[name] = value;
                    }
                } else {
                    PythonOps.SetAttr(context, this, name, value);
                }
            }

            internal bool TryGetFieldValue(
                string name,
                out object value) {
                if (_customAttributes is not null
                    && _customAttributes.TryGetValueNoMissing(
                        name,
                        out value)) {
                    if (IsDeletedField(value)) {
                        value = null;
                        return false;
                    }
                    return true;
                }

                System.Reflection.MemberInfo member =
                    GetCachedProperty(name) is System.Reflection.PropertyInfo property
                        ? property
                        : GetType().GetField(name);
                if (member is System.Reflection.PropertyInfo memberProperty) {
                    try {
                        value = memberProperty.GetValue(this, null);
                        return true;
                    } catch (System.Reflection.TargetInvocationException) {
                        value = null;
                        return false;
                    }
                }
                if (member is System.Reflection.FieldInfo field) {
                    value = field.GetValue(this);
                    return true;
                }

                value = null;
                return false;
            }

            private System.Reflection.PropertyInfo GetCachedProperty(
                string name) {
                var key = (GetType(), name);
                if (PropertyCache.TryGetValue(key, out var property)) {
                    return property;
                }

                property = key.Item1.GetProperty(name);
                if (property is not null) {
                    PropertyCache.TryAdd(key, property);
                }
                return property;
            }

            private string GetDisplayTypeName(
                CodeContext context) {
                PythonType type = DynamicHelpers.GetPythonType(this);
                object module = PythonType.Get__module__(
                    context,
                    type);
                return Equals(module, "_ast")
                    ? "ast." + type.Name
                    : type.Name;
            }

            public int lineno {
                get {
                    if (_lineno != null) return (int)_lineno;
                    throw PythonOps.AttributeErrorForMissingAttribute(PythonOps.GetPythonTypeName(this), "lineno");
                }
                set { _lineno = value; }
            }

            public int col_offset {
                get {
                    if (_col_offset != null) return (int)_col_offset;
                    throw PythonOps.AttributeErrorForMissingAttribute(PythonOps.GetPythonTypeName(this), "col_offset");
                }
                set { _col_offset = value; }
            }

            public int? end_lineno {
                get => _end_lineno;
                set => _end_lineno = value;
            }

            public int? end_col_offset {
                get => _end_col_offset;
                set => _end_col_offset = value;
            }

            public void __setstate__(PythonDictionary state) {
                restoreProperties(
                    AstNodeInitializer.GetAttributes(
                        GetType(),
                        _attributes),
                    state);
                restoreProperties(
                    AstNodeInitializer.GetFields(
                        GetType(),
                        _fields),
                    state);
            }

            internal void restoreProperties(IEnumerable<object> names, IDictionary source) {
                foreach (object name in names) {
                    if (name is string key
                        && source.Contains(key)) {
                        SetFieldValue(
                            DefaultContext.Default,
                            key,
                            source[key]);
                    }
                }
            }

            internal void storeProperties(IEnumerable<object> names, IDictionary target) {
                foreach (object name in names) {
                    if (name is string key
                        && TryGetFieldValue(
                            key,
                            out object value)) {
                        target[key] = value;
                    }
                }
            }

            internal PythonDictionary getstate() {
                PythonDictionary d = new PythonDictionary(10);
                storeProperties(
                    AstNodeInitializer.GetFields(
                        GetType(),
                        _fields),
                    d);
                storeProperties(
                    AstNodeInitializer.GetAttributes(
                        GetType(),
                        _attributes),
                    d);
                return d;
            }

            public virtual object/*!*/ __reduce__() {
                object[] constructorArgs = new object[_fields.Count];
                return PythonTuple.MakeTuple(
                    DynamicHelpers.GetPythonType(this),
                    PythonTuple.MakeTuple(constructorArgs),
                    getstate());
            }

            public virtual object/*!*/ __reduce_ex__(int protocol) {
                return __reduce__();
            }

            [PythonHidden]
            protected void GetSourceLocation(Node node) {
                // All nodes converted through this path expose source positions.
                _attributes = LocationAttributes;
                if (_conversionGlobalParent is not null) {
                    SourceLocation start =
                        _conversionGlobalParent.IndexToLocation(
                            node.StartIndex);
                    SourceLocation end =
                        _conversionGlobalParent.IndexToLocation(
                            node.EndIndex);
                    _lineno = start.Line;
                    _col_offset = start.Column - 1;
                    _end_lineno = end.Line;
                    _end_col_offset = end.Column - 1;
                } else {
                    _lineno = node.Start.Line;

                    // IronPython counts from 1; CPython counts from 0
                    _col_offset = node.Start.Column - 1;
                    _end_lineno = node.End.Line;
                    _end_col_offset = node.End.Column - 1;
                }
            }

            internal void SetSourceLocation(Node node)
                => GetSourceLocation(node);

            internal void SetSourceSpan(int start, int end) {
                _attributes = LocationAttributes;
                if (_conversionGlobalParent is null) {
                    return;
                }
                SourceLocation startLocation =
                    _conversionGlobalParent.IndexToLocation(start);
                SourceLocation endLocation =
                    _conversionGlobalParent.IndexToLocation(end);
                _lineno = startLocation.Line;
                _col_offset = startLocation.Column - 1;
                _end_lineno = endLocation.Line;
                _end_col_offset = endLocation.Column - 1;
            }

            internal void ShiftSourceLocation(
                int lineDelta,
                int firstLineColumnDelta) {
                if (_lineno is int startLine) {
                    _lineno = startLine + lineDelta;
                    if (startLine == 1
                        && _col_offset is int startColumn) {
                        _col_offset = startColumn + firstLineColumnDelta;
                    }
                }
                if (_end_lineno is int endLine) {
                    _end_lineno = endLine + lineDelta;
                    if (endLine == 1
                        && _end_col_offset is int endColumn) {
                        _end_col_offset =
                            endColumn + firstLineColumnDelta;
                    }
                }
            }

            internal void SetEndLocation(int line, int column) {
                _end_lineno = line;
                _end_col_offset = column;
            }

            /// <summary>
            /// CPython reports column offsets as UTF-8 byte offsets, while the
            /// parser records UTF-16 character columns. Convert the start and
            /// end columns of this node once the source line table is known.
            /// </summary>
            internal void NormalizeUtf8Columns(
                int[] lineStarts,
                string source) {
                if (_lineno is not int startLine
                    || _col_offset is not int startColumn
                    || _end_lineno is not int endLine
                    || _end_col_offset is not int endColumn) {
                    return;
                }

                _col_offset = ToUtf8Column(
                    source,
                    lineStarts,
                    startLine,
                    startColumn);
                _end_col_offset = ToUtf8Column(
                    source,
                    lineStarts,
                    endLine,
                    endColumn);
            }

            private static int ToUtf8Column(
                string source,
                int[] lineStarts,
                int line,
                int column) {
                if (column <= 0) {
                    return Math.Max(column, 0);
                }
                if (line < 1 || line > lineStarts.Length) {
                    return column;
                }

                int lineStart = lineStarts[line - 1];
                int lineEnd = source.IndexOf('\n', lineStart);
                if (lineEnd < 0) {
                    lineEnd = source.Length;
                }
                int charEnd = Math.Min(
                    lineEnd,
                    lineStart + column);
                return Encoding.UTF8.GetByteCount(
                    source.AsSpan(
                        lineStart,
                        charEnd - lineStart));
            }

            internal void CopyLocationFrom(AST source) {
                _lineno = source._lineno;
                _col_offset = source._col_offset;
                _end_lineno = source._end_lineno;
                _end_col_offset = source._end_col_offset;
                _attributes = source._attributes;
            }

            internal void SetConstructorAttribute(
                CodeContext context,
                string name,
                object value) {
                if (value is null && name == nameof(lineno)) {
                    _lineno = null;
                    _hasInvalidLocationArgument = true;
                } else if (value is null && name == nameof(col_offset)) {
                    _col_offset = null;
                    _hasInvalidLocationArgument = true;
                } else {
                    PythonOps.SetAttr(context, this, name, value);
                }
                EnsureLocationAttributes(name);
            }

            internal bool IsLocationAttribute(string name) {
                if (this is not stmt
                    && this is not expr
                    && this is not excepthandler
                    && this is not pattern
                    && this is not type_param
                    && this is not ArgType
                    && this is not alias
                    && this is not keyword
                    && this is not comprehension) {
                    return false;
                }

                return name is nameof(lineno)
                    or nameof(col_offset)
                    or nameof(end_lineno)
                    or nameof(end_col_offset);
            }

            private void EnsureLocationAttributes(string name) {
                if (!IsLocationAttribute(name)) {
                    return;
                }

                _attributes = LocationAttributes;
            }

            internal void ValidateSourceLocation() {
                if (this is stmt
                    || this is expr
                    || this is excepthandler
                    || this is pattern
                    || this is type_param
                    || this is ArgType
                    || this is alias
                    || this is keyword
                    || this is comprehension) {
                    if (_hasInvalidLocationArgument) {
                        throw PythonOps.ValueError(
                            "invalid integer value: None");
                    }
                    if (this is Assign
                        && (_lineno is < 0
                        || _col_offset is < 0
                        || _end_lineno is < 0
                        || _end_col_offset is < 0
                        || _lineno is int line
                            && _end_lineno is int endLine
                            && endLine < line
                        || _lineno is int currentLine
                            && _end_lineno is int currentEndLine
                            && currentLine == currentEndLine
                            && _col_offset is int column
                            && _end_col_offset is int endColumn
                            && endColumn < column)) {
                        throw PythonOps.ValueError(
                            "invalid source position");
                    }
                }
            }

            internal static PythonList ConvertStatements(Statement stmt) {
                return ConvertStatements(stmt, false);
            }

            internal static PythonList ConvertStatements(Statement stmt, bool allowNull) {
                if (stmt == null)
                    if (allowNull)
                        return new PythonList(0);
                    else
                        throw new ArgumentNullException(nameof(stmt));

                if (stmt is SuiteStatement) {
                    SuiteStatement suite = (SuiteStatement)stmt;
                    PythonList list = new PythonList(suite.Statements.Count);
                    foreach (Statement s in suite.Statements)
                        if (s is SuiteStatement)  // multiple stmt in a line
                            foreach (Statement s2 in ((SuiteStatement)s).Statements)
                                list.AddNoLock(Convert(s2));
                        else
                            list.AddNoLock(Convert(s));

                    return list;
                }

                return PythonList.FromArrayNoCopy(Convert(stmt));
            }

            internal static stmt Convert(Statement stmt) {
                stmt ast = stmt switch {
                    FunctionDefinition s => s.IsAsync
                        ? new AsyncFunctionDef(s)
                        : new FunctionDef(s),
                    ReturnStatement s => new Return(s),
                    AnnotatedAssignStatement s => new AnnAssign(s),
                    AssignmentStatement s => new Assign(s),
                    AugmentedAssignStatement s => new AugAssign(s),
                    DelStatement s => new Delete(s),
                    ExpressionStatement s => new Expr(s),
                    ForStatement s => new For(s),
                    WhileStatement s => new While(s),
                    IfStatement s => new If(s),
                    WithStatement s => new With(s),
                    RaiseStatement s => new Raise(s),
                    TryStatement s => s.IsStar ? new TryStar(s) : new Try(s),
                    AssertStatement s => new Assert(s),
                    ImportStatement s => new Import(s),
                    FromImportStatement s => new ImportFrom(s),
                    GlobalStatement s => new Global(s),
                    NonlocalStatement s => new Nonlocal(s),
                    ClassDefinition s => new ClassDef(s),
                    AsyncForStatement s => new AsyncFor(s),
                    AsyncWithStatement s => new AsyncWith(s),
                    MatchStatement s => new Match(s),
                    TypeAliasStatement s => new TypeAlias(s),
                    BreakStatement _ => new Break(),
                    ContinueStatement _ => new Continue(),
                    EmptyStatement _ => new Pass(),
                    _ => throw new ArgumentTypeException("Unexpected statement type: " + stmt.GetType()),
                };
                ast.GetSourceLocation(stmt);
                if (stmt is AnnotatedAssignStatement
                    or ExpressionStatement
                    or ForStatement
                    or WhileStatement
                    or IfStatement
                    or TryStatement
                    or ImportStatement
                    or FromImportStatement
                    or AsyncForStatement
                    or AsyncWithStatement) {
                    ApplyStatementLocation(ast, stmt);
                }
                if (ast is FunctionDef
                    or AsyncFunctionDef
                    or ClassDef
                    or Global
                    or ImportFrom
                    or Nonlocal) {
                    FinalizeParsedStatement(ast);
                }
                return ast;
            }

            internal static PythonList ConvertAliases(IList<DottedName> names, IList<string> asnames) {
                PythonList list = new PythonList(names.Count);

                if (names == FromImportStatement.Star) // does it ever happen?
                {
                    var alias = new alias("*", null);
                    FinalizeParsedAlias(alias);
                    list.AddNoLock(alias);
                }
                else
                    for (int i = 0; i < names.Count; i++)
                    {
                        alias alias = new(names[i].MakeString(), asnames[i]);
                        int end = asnames[i] is null
                            ? names[i].EndIndex
                            : FindAsNameEnd(
                                names[i].EndIndex,
                                names[i].EndIndex + asnames[i].Length + 8,
                                asnames[i]);
                        SetAliasLocation(
                            alias,
                            names[i].StartIndex,
                            end < 0 ? names[i].EndIndex : end);
                        FinalizeParsedAlias(alias);
                        list.AddNoLock(alias);
                    }

                return list;
            }

            internal static PythonList ConvertAliases(IList<string> names, IList<string> asnames) {
                PythonList list = new PythonList(names.Count);

                if (names == FromImportStatement.Star)
                {
                    var alias = new alias("*", null);
                    FinalizeParsedAlias(alias);
                    list.AddNoLock(alias);
                }
                else
                    for (int i = 0; i < names.Count; i++)
                    {
                        var alias = new alias(names[i], asnames[i]);
                        FinalizeParsedAlias(alias);
                        list.AddNoLock(alias);
                    }

                return list;
            }

            internal static expr TrySliceConvert(AstExpression expr) {
                if (expr is SliceExpression sliceExpression) {
                    var slice = new Slice(sliceExpression);
                    slice.SetSourceLocation(sliceExpression);
                    return slice;
                }
                if (expr is TupleExpression && ((TupleExpression)expr).IsExpandable)
                    return Convert(expr);
                return null;
            }

            internal static expr Convert(AstExpression expr) {
                return Convert(expr, Load.Instance);
            }

            internal static expr Convert(AstExpression expr, expr_context ctx) {
                if (expr is ConstantExpression constant) {
                    return Convert(constant);
                }

                var ast = expr switch {
                    NameExpression x => new Name(x, ctx),
                    UnaryExpression x => new UnaryOp(x).TryTrimTrivialUnaryOp(),
                    BinaryExpression x => Convert(x),
                    AndExpression x => new BoolOp(x),
                    OrExpression x => new BoolOp(x),
                    CallExpression x => new Call(x),
                    ParenthesisExpression x => Convert(x.Expression, ctx),
                    LambdaExpression x => new Lambda(x),
                    ListExpression x => new List(x, ctx),
                    TupleExpression x => new Tuple(x, ctx),
                    DictionaryExpression x => new Dict(x),
                    ListComprehension x => new ListComp(x),
                    GeneratorExpression x => new GeneratorExp(x),
                    MemberExpression x => new Attribute(x, ctx),
                    YieldExpression x => new Yield(x),
                    YieldFromExpression x => new YieldFrom(x),
                    AwaitExpression x => new Await(x),
                    ConditionalExpression x => new IfExp(x),
                    IndexExpression x => new Subscript(x, ctx),
                    SliceExpression x => new Slice(x),
                    SetExpression x => new Set(x),
                    DictionaryComprehension x => new DictComp(x),
                    SetComprehension x => new SetComp(x),
                    StarredExpression x => new Starred(x, ctx),
                    JoinedStringExpression x => new JoinedStr(x),
                    TemplateStringExpression x => new TemplateStr(x),
                    FormattedValueExpression x => new FormattedValue(x),
                    NamedExpression x => new NamedExpr(x),
                    _ => throw new ArgumentTypeException("Unexpected expression type: " + expr.GetType()),
                };
                if (expr is ParenthesisExpression) return ast; // don't overwrite the source loc
                ast.GetSourceLocation(expr);
                if (expr is AwaitExpression
                    or ListExpression
                    or TupleExpression
                    or ConstantExpression) {
                    ApplyExpressionLocation(ast, expr);
                }
                return ast;
            }

            internal static expr Convert(ConstantExpression expr) {
                var constant = new Constant(expr.Value);
                constant.SetSourceLocation(expr);
                ApplyExpressionLocation(
                    constant,
                    expr);
                return constant;
            }

            internal static expr Convert(BinaryExpression expr) {
                AST op = Convert(expr.Operator);
                if (BinaryExpression.IsComparison(expr)) {
                    return new Compare(expr);
                }

                if (op is @operator) {
                    return new BinOp(expr, (@operator)op);
                }

                throw new ArgumentTypeException("Unexpected operator type: " + op.GetType());
            }

            internal static AST Convert(Node node) {
                AST ast;

                if (node is TryStatementHandler)
                    ast = new ExceptHandler((TryStatementHandler)node);
                else
                    throw new ArgumentTypeException("Unexpected node type: " + node.GetType());

                ast.GetSourceLocation(node);
                FinalizeParsedExceptHandler(
                    (ExceptHandler)ast);
                return ast;
            }

            internal static PythonList Convert(IReadOnlyList<ComprehensionIterator> iters) {
                var cfCollector = new List<ComprehensionFor>();
                var cifCollector = new List<List<ComprehensionIf>>();
                List<ComprehensionIf> cif = null;
                for (int i = 0; i < iters.Count; i++) {
                    switch (iters[i]) {
                        case ComprehensionFor cf:
                            cfCollector.Add(cf);
                            cif = new List<ComprehensionIf>();
                            cifCollector.Add(cif);
                            break;
                        case ComprehensionIf ci:
                            cif.Add(ci);
                            break;
                        default:
                            throw new InvalidOperationException();
                    }
                }

                PythonList comps = new PythonList();
                for (int i = 0; i < cfCollector.Count; i++)
                    comps.AddNoLock(new comprehension(cfCollector[i], cifCollector[i].ToArray()));
                return comps;
            }

            internal static AST Convert(PythonOperator op) {
                // We treat operator classes as singletons here to keep overhead down
                // But we cannot fully make them singletons if we wish to keep compatibility wity CPython
                return op switch {
                    PythonOperator.Add => Add.Instance,
                    PythonOperator.BitwiseAnd => BitAnd.Instance,
                    PythonOperator.BitwiseOr => BitOr.Instance,
                    PythonOperator.TrueDivide => Div.Instance,
                    PythonOperator.Equal => Eq.Instance,
                    PythonOperator.FloorDivide => FloorDiv.Instance,
                    PythonOperator.GreaterThan => Gt.Instance,
                    PythonOperator.GreaterThanOrEqual => GtE.Instance,
                    PythonOperator.In => In.Instance,
                    PythonOperator.Invert => Invert.Instance,
                    PythonOperator.Is => Is.Instance,
                    PythonOperator.IsNot => IsNot.Instance,
                    PythonOperator.LeftShift => LShift.Instance,
                    PythonOperator.LessThan => Lt.Instance,
                    PythonOperator.LessThanOrEqual => LtE.Instance,
                    PythonOperator.MatMult => MatMult.Instance,
                    PythonOperator.Mod => Mod.Instance,
                    PythonOperator.Multiply => Mult.Instance,
                    PythonOperator.Negate => USub.Instance,
                    PythonOperator.Not => Not.Instance,
                    PythonOperator.NotEqual => NotEq.Instance,
                    PythonOperator.NotIn => NotIn.Instance,
                    PythonOperator.Pos => UAdd.Instance,
                    PythonOperator.Power => Pow.Instance,
                    PythonOperator.RightShift => RShift.Instance,
                    PythonOperator.Subtract => Sub.Instance,
                    PythonOperator.Xor => BitXor.Instance,
                    _ => throw new ArgumentException("Unexpected PythonOperator: " + op, nameof(op)),
                };
            }
        }

        [PythonType]
        public class alias : AST {
            private static readonly PythonTuple __attributes =
                PythonTuple.MakeTuple(
                    nameof(lineno),
                    nameof(col_offset),
                    nameof(end_lineno),
                    nameof(end_col_offset));

            public alias() {
                _fields = AstNodeInitializer.GetFields<alias>( nameof(name), nameof(asname));
                _attributes = __attributes;
            }

            public alias(string name, [Optional] string asname)
                : this() {
                this.name = name;
                this.asname = asname;
            }

            public string name { get; set; }

            public string asname { get; set; }
        }

        public static PythonType arg => DynamicHelpers.GetPythonTypeFromType(typeof(ArgType));

        [PythonType("arg"), PythonHidden]
        public class ArgType : AST {
            private static PythonTuple __attributes = PythonTuple.MakeTuple(
                nameof(lineno),
                nameof(col_offset),
                nameof(end_lineno),
                nameof(end_col_offset));
            private static PythonTuple __fields = PythonTuple.MakeTuple(new[] { nameof(arg), nameof(annotation), nameof(type_comment) });

            public ArgType() {
                _attributes = __attributes;
                _fields = __fields;
            }

            public ArgType(string arg, object annotation) : this() {
                this.arg = arg;
                this.annotation = annotation;
            }

            internal ArgType(Parameter parameter) : this() {
                arg = (string)AstNodeInitializer
                    .NormalizeIdentifierValue(
                        nameof(arg),
                        parameter.Name);
                annotation = parameter.Annotation == null ? null : Convert(parameter.Annotation);
                GetSourceLocation(parameter);
                if (parameter.Annotation is not null) {
                    _end_lineno = parameter.Annotation.End.Line;
                    _end_col_offset = parameter.Annotation.End.Column - 1;
                }
            }

            public string arg { get; set; }
            public object annotation { get; set; }
            public string type_comment { get; set; }
        }

        [PythonType]
        public class arguments : AST {
            public arguments() {
                _fields = AstNodeInitializer.GetFields<arguments>( nameof(posonlyargs), nameof(args), nameof(vararg), nameof(kwonlyargs), nameof(kw_defaults), nameof(kwarg), nameof(defaults));
            }

            public arguments(
                PythonList posonlyargs,
                PythonList args,
                ArgType vararg,
                PythonList kwonlyargs,
                PythonList kw_defaults,
                ArgType kwarg,
                PythonList defaults)
                : this() {
                this.posonlyargs = posonlyargs;
                this.args = args;
                this.vararg = vararg;
                this.kwonlyargs = kwonlyargs;
                this.kw_defaults = kw_defaults;
                this.kwarg = kwarg;
                this.defaults = defaults;
            }

            public arguments(
                PythonList args,
                ArgType vararg,
                PythonList kwonlyargs,
                PythonList kw_defaults,
                ArgType kwarg,
                PythonList defaults)
                : this(
                    new PythonList(),
                    args,
                    vararg,
                    kwonlyargs,
                    kw_defaults,
                    kwarg,
                    defaults) {
            }

            internal arguments(IList<Parameter> parameters)
                : this() {
                posonlyargs = new PythonList();
                args = new PythonList(parameters.Count);
                defaults = new PythonList(parameters.Count);
                kwonlyargs = new PythonList();
                kw_defaults = new PythonList();
                foreach (Parameter param in parameters) {
                    switch (param.Kind) {
                        case ParameterKind.List:
                            vararg = new ArgType(param);
                            break;
                        case ParameterKind.Dictionary:
                            kwarg = new ArgType(param);
                            break;
                        case ParameterKind.KeywordOnly:
                            kwonlyargs.AddNoLock(new ArgType(param));
                            kw_defaults.AddNoLock(param.DefaultValue == null ? null : Convert(param.DefaultValue));
                            break;
                        case ParameterKind.PositionalOnly:
                            posonlyargs.AddNoLock(new ArgType(param));
                            if (param.DefaultValue != null) {
                                defaults.AddNoLock(Convert(param.DefaultValue));
                            }
                            break;
                        default:
                            args.AddNoLock(new ArgType(param));
                            if (param.DefaultValue != null)
                                defaults.AddNoLock(Convert(param.DefaultValue));
                            break;
                    }
                }
            }

            internal Parameter[] Revert() {
                var parameters = new List<Parameter>();
                for (var i = kwonlyargs.Count - 1; i >= 0; i--) {
                    var kwonlyarg = (ArgType)kwonlyargs[i];
                    var param = new Parameter(kwonlyarg.arg, ParameterKind.KeywordOnly) {
                        Annotation = expr.Revert(kwonlyarg.annotation),
                        DefaultValue = expr.Revert(kw_defaults[i])
                    };
                    parameters.Add(param);
                }
                List<ArgType> positional = posonlyargs
                    .Cast<ArgType>()
                    .Concat(args.Cast<ArgType>())
                    .ToList();
                int firstDefault = positional.Count - defaults.Count;
                for (int argIdx = positional.Count - 1; argIdx >= 0; argIdx--) {
                    ArgType arg = positional[argIdx];
                    parameters.Add(new Parameter(arg.arg) {
                        Annotation = expr.Revert(arg.annotation),
                        DefaultValue = argIdx >= firstDefault
                            ? expr.Revert(defaults[argIdx - firstDefault])
                            : null
                    });
                }
                parameters.Reverse();
                if (vararg != null)
                    parameters.Add(new Parameter(vararg.arg, ParameterKind.List));
                if (kwarg != null)
                    parameters.Add(new Parameter(kwarg.arg, ParameterKind.Dictionary));
                return parameters.ToArray();
            }

            public PythonList posonlyargs { get; set; }
            public PythonList args { get; set; }

            public ArgType vararg { get; set; }

            public PythonList kwonlyargs { get; set; }

            public PythonList kw_defaults { get; set; }

            public ArgType kwarg { get; set; }

            public PythonList defaults { get; set; }
        }

        [PythonType]
        public abstract class boolop : AST {
        }

        [PythonType]
        [Documentation("cmpop = Eq | NotEq | Lt | LtE | Gt | GtE | Is | IsNot | In | NotIn")]
        public abstract class cmpop : AST {
            internal abstract PythonOperator Revert();
        }

        [PythonType]
        public class comprehension : AST {
            public comprehension() {
                _fields = AstNodeInitializer.GetFields<comprehension>( nameof(target), nameof(iter), nameof(ifs), nameof(is_async));
            }

            public comprehension(expr target, expr iter, PythonList ifs)
                : this() {
                this.target = target;
                this.iter = iter;
                this.ifs = ifs;
            }

            internal comprehension(ComprehensionFor listFor, ComprehensionIf[] listIfs)
                : this() {
                target = Convert(listFor.Left, Store.Instance);
                iter = Convert(listFor.List);
                ifs = new PythonList(listIfs.Length);
                foreach (ComprehensionIf listIf in listIfs)
                    ifs.AddNoLock(Convert(listIf.Test));
                is_async = listFor.IsAsync ? 1 : 0;
            }

            internal static ComprehensionIterator[] RevertComprehensions(PythonList comprehensions) {
                var comprehensionIterators = new List<ComprehensionIterator>();
                foreach (comprehension comp in comprehensions) {
                    ComprehensionFor cf = new ComprehensionFor(expr.Revert(comp.target), expr.Revert(comp.iter));
                    comprehensionIterators.Add(cf);
                    foreach (expr ifs in comp.ifs) {
                        comprehensionIterators.Add(new ComprehensionIf(expr.Revert(ifs)));
                    }
                }
                return comprehensionIterators.ToArray();
            }

            public expr target { get; set; }

            public expr iter { get; set; }

            public PythonList ifs { get; set; }

            public int is_async { get; set; }
        }

        [PythonType]
        public class excepthandler : AST {
            public excepthandler() {
                _attributes = PythonTuple.MakeTuple(
                    new[] {
                        nameof(lineno),
                        nameof(col_offset),
                        nameof(end_lineno),
                        nameof(end_col_offset)
                    });
            }
        }

        [PythonType]
        public abstract class expr : AST {
            protected expr() {
                _attributes = PythonTuple.MakeTuple(
                    new[] {
                        nameof(lineno),
                        nameof(col_offset),
                        nameof(end_lineno),
                        nameof(end_col_offset)
                    });
            }

            internal virtual AstExpression Revert() {
                throw PythonOps.TypeError("Unexpected expr type: {0}", GetType());
            }

            internal static AstExpression Revert(expr ex) {
                return ex?.Revert();
            }

            internal static AstExpression Revert(object ex) {
                if (ex == null)
                    return null;
                Debug.Assert(ex is expr);
                return ((expr)ex).Revert();
            }

            internal static AstExpression[] RevertExprs(PythonList exprs) {
                // it is assumed that list elements are expr
                AstExpression[] ret = new AstExpression[exprs.Count];
                for (int i = 0; i < exprs.Count; i++)
                    ret[i] = ((expr)exprs[i]).Revert();
                return ret;
            }

        }

        [PythonType]
        public abstract class expr_context : AST {
        }

        [PythonType]
        public class keyword : AST {
            private static readonly PythonTuple __attributes =
                PythonTuple.MakeTuple(
                    nameof(lineno),
                    nameof(col_offset),
                    nameof(end_lineno),
                    nameof(end_col_offset));

            public keyword() {
                _fields = AstNodeInitializer.GetFields<keyword>( nameof(arg), nameof(value));
                _attributes = __attributes;
            }

            public keyword(string arg, expr value)
                : this() {
                this.arg = arg;
                this.value = value;
            }

            internal keyword(IronPython.Compiler.Ast.Keyword arg)
                : this() {
                this.arg = (string)AstNodeInitializer
                    .NormalizeIdentifierValue(
                        nameof(this.arg),
                        arg.Name);
                value = Convert(arg.Expression);
                SetKeywordLocation(this, arg);
            }

            public string arg { get; set; }

            public expr value { get; set; }
        }

        [PythonType]
        public abstract class mod : AST {
            internal virtual PythonList GetStatements() => new PythonList();
        }

        [PythonType]
        public abstract class @operator : AST {
            internal abstract PythonOperator Revert();
        }

        [PythonType]
        public abstract class slice : AST {
        }

        [PythonType]
        public abstract class stmt : AST {
            protected stmt() {
                _attributes = PythonTuple.MakeTuple(
                    new[] {
                        nameof(lineno),
                        nameof(col_offset),
                        nameof(end_lineno),
                        nameof(end_col_offset)
                    });
            }

            internal virtual Statement Revert() {
                throw PythonOps.TypeError("Unexpected statement type: {0}", GetType());
            }

            internal static Statement RevertStmts(PythonList stmts) {
                if (stmts.Count == 1)
                    return ((stmt)stmts[0]).Revert();
                Statement[] statements = new Statement[stmts.Count];
                for (int i = 0; i < stmts.Count; i++)
                    statements[i] = ((stmt)stmts[i]).Revert();
                return new SuiteStatement(statements);
            }
        }

        [PythonType]
        public abstract class unaryop : AST {
            internal abstract PythonOperator Revert();
        }

        [PythonType]
        public class Add : @operator {
            internal static readonly Add Instance = new Add();
            internal override PythonOperator Revert() => PythonOperator.Add;
        }

        [PythonType]
        public class And : boolop {
            internal static readonly And Instance = new And();
        }

        [PythonType]
        public class AnnAssign : stmt {
            public AnnAssign() {
                _fields = AstNodeInitializer.GetFields<AnnAssign>( nameof(target), nameof(annotation), nameof(value), nameof(simple));
            }

            public AnnAssign(expr target, expr annotation, expr value, int simple, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.target = target;
                this.annotation = annotation;
                this.value = value;
                this.simple = simple;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal AnnAssign(AnnotatedAssignStatement stmt)
                : this() {
                target = Convert(stmt.Target, Store.Instance);
                annotation = Convert(stmt.Annotation);
                value = stmt.Value is null ? null : Convert(stmt.Value);
                simple = stmt.Simple ? 1 : 0;
            }

            internal override Statement Revert() {
                return new AnnotatedAssignStatement(expr.Revert(target), expr.Revert(annotation), expr.Revert(value), simple != 0);
            }

            public expr target { get; set; }

            public expr annotation { get; set; }

            public expr value { get; set; }

            public int simple { get; set; }
        }

        [PythonType]
        public class Assert : stmt {
            public Assert() {
                _fields = AstNodeInitializer.GetFields<Assert>( nameof(test), nameof(msg));
            }

            public Assert(expr test, expr msg, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.test = test;
                this.msg = msg;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal Assert(AssertStatement stmt)
                : this() {
                test = Convert(stmt.Test);
                if (stmt.Message != null)
                    msg = Convert(stmt.Message);
            }

            internal override Statement Revert() {
                return new AssertStatement(expr.Revert(test), expr.Revert(msg));
            }

            public expr test { get; set; }

            public expr msg { get; set; }
        }

        [PythonType]
        public class Assign : stmt {
            public Assign() {
                _fields = AstNodeInitializer.GetFields<Assign>( nameof(targets), nameof(value), nameof(type_comment));
            }

            public Assign(
                PythonList targets,
                expr value,
                [Optional] string type_comment,
                [Optional] int? lineno,
                [Optional] int? col_offset)
                : this() {
                this.targets = targets;
                this.value = value;
                this.type_comment = type_comment;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal Assign(AssignmentStatement stmt)
                : this() {
                targets = new PythonList(stmt.Left.Count);
                foreach (AstExpression expr in stmt.Left)
                    targets.AddNoLock(Convert(expr, Store.Instance));

                value = Convert(stmt.Right);
            }

            internal override Statement Revert() {
                return new AssignmentStatement(expr.RevertExprs(targets), expr.Revert(value));
            }

            public PythonList targets { get; set; }

            public expr value { get; set; }

            public string type_comment { get; set; }
        }

        [PythonType]
        public class AsyncFunctionDef : stmt {
            public AsyncFunctionDef() {
                _fields = AstNodeInitializer.GetFields<AsyncFunctionDef>( nameof(name), nameof(args), nameof(body), nameof(decorator_list), nameof(returns), nameof(type_comment), nameof(type_params));
                type_params = new PythonList();
            }

            public AsyncFunctionDef(
                string name,
                arguments args,
                PythonList body,
                PythonList decorator_list,
                expr returns,
                [Optional] string type_comment,
                [Optional] PythonList type_params,
                [Optional] int? lineno,
                [Optional] int? col_offset)
                : this() {
                this.name = name;
                this.args = args;
                this.body = body;
                this.decorator_list = decorator_list;
                this.returns = returns;
                this.type_comment = type_comment;
                if (type_params is not null) {
                    this.type_params = type_params;
                }
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal AsyncFunctionDef(FunctionDefinition def) : this() {
                name = def.Name;
                args = new arguments(def.Parameters);
                body = ConvertStatements(def.Body);
                decorator_list = ConvertDecorators(def.Decorators);
                if (def.ReturnAnnotation is not null) {
                    returns = Convert(def.ReturnAnnotation);
                }
                type_params = ConvertTypeParameters(def.TypeParameters);
            }

            internal override Statement Revert() {
                FunctionDefinition function = new(
                    name,
                    args.Revert(),
                    RevertStmts(body),
                    isAsync: true,
                    typeParameters: RevertTypeParameters(type_params));
                function.ReturnAnnotation = returns?.Revert();
                if (decorator_list.Count != 0) {
                    function.Decorators =
                        expr.RevertExprs(decorator_list);
                }
                return function;
            }

            // _fields
            public string name { get; set; }
            public arguments args { get; set; }
            public PythonList body { get; set; }
            public PythonList decorator_list { get; set; }
            public expr returns { get; set; }

            public string type_comment { get; set; }

            public PythonList type_params { get; set; }
        }

        [PythonType]
        public class Attribute : expr {
            public Attribute() {
                _fields = AstNodeInitializer.GetFields<Attribute>( nameof(value), nameof(attr), nameof(ctx));
            }

            public Attribute(expr value, string attr, [Optional] expr_context ctx,
                [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.value = value;
                this.attr = attr;
                this.ctx = ctx ?? Load.Instance;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal Attribute(MemberExpression attr, expr_context ctx)
                : this() {
                value = Convert(attr.Target);
                this.attr = (string)AstNodeInitializer
                    .NormalizeIdentifierValue(
                        nameof(this.attr),
                        attr.Name);
                this.ctx = ctx;
            }

            internal override AstExpression Revert() {
                return new MemberExpression(expr.Revert(value), attr);
            }

            public expr value { get; set; }

            public string attr { get; set; }

            public expr_context ctx { get; set; }
        }

        [PythonType]
        public class AugAssign : stmt {
            public AugAssign() {
                _fields = AstNodeInitializer.GetFields<AugAssign>( nameof(target), nameof(op), nameof(value));
            }

            public AugAssign(expr target, @operator op, expr value,
                [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.target = target;
                this.op = op;
                this.value = value;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal AugAssign(AugmentedAssignStatement stmt)
                : this() {
                target = Convert(stmt.Left, Store.Instance);
                value = Convert(stmt.Right);
                op = (@operator)Convert(stmt.Operator);
            }

            internal override Statement Revert() {
                return new AugmentedAssignStatement(op.Revert(), expr.Revert(target), expr.Revert(value));
            }

            public expr target { get; set; }

            public @operator op { get; set; }

            public expr value { get; set; }
        }

        /// <summary>
        /// Not used.
        /// </summary>
        [PythonType]
        public class AugLoad : expr_context {
        }

        /// <summary>
        /// Not used.
        /// </summary>
        [PythonType]
        public class AugStore : expr_context {
        }

        [PythonType]
        public class BinOp : expr {
            public BinOp() {
                _fields = AstNodeInitializer.GetFields<BinOp>( nameof(left), nameof(op), nameof(right));
            }

            public BinOp(expr left, @operator op, expr right, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.left = left;
                this.op = op;
                this.right = right;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal BinOp(BinaryExpression expr, @operator op)
                : this() {
                left = Convert(expr.Left);
                right = Convert(expr.Right);
                this.op = op;
            }

            internal override AstExpression Revert() {
                return new BinaryExpression(op.Revert(), expr.Revert(left), expr.Revert(right));
            }

            public expr left { get; set; }

            public expr right { get; set; }

            public @operator op { get; set; }
        }

        [PythonType]
        public class BitAnd : @operator {
            internal static readonly BitAnd Instance = new BitAnd();
            internal override PythonOperator Revert() => PythonOperator.BitwiseAnd;
        }

        [PythonType]
        public class BitOr : @operator {
            internal static readonly BitOr Instance = new BitOr();
            internal override PythonOperator Revert() => PythonOperator.BitwiseOr;
        }

        [PythonType]
        public class BitXor : @operator {
            internal static readonly BitXor Instance = new BitXor();
            internal override PythonOperator Revert() => PythonOperator.Xor;
        }

        [PythonType]
        public class BoolOp : expr {
            public BoolOp() {
                _fields = AstNodeInitializer.GetFields<BoolOp>( nameof(op), nameof(values));
            }

            public BoolOp(boolop op, PythonList values, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.op = op;
                this.values = values;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal BoolOp(AndExpression and)
                : this() {
                values = PythonList.FromArrayNoCopy(Convert(and.Left), Convert(and.Right));
                op = And.Instance;
            }

            internal BoolOp(OrExpression or)
                : this() {
                values = PythonList.FromArrayNoCopy(Convert(or.Left), Convert(or.Right));
                op = Or.Instance;
            }

            internal override AstExpression Revert() {
                if (op == And.Instance || op is And) {
                    AndExpression ae = new AndExpression(
                        expr.Revert(values[0]),
                        expr.Revert(values[1]));
                    return ae;
                }

                if (op == Or.Instance || op is Or) {
                    OrExpression oe = new OrExpression(
                        expr.Revert(values[0]),
                        expr.Revert(values[1]));
                    return oe;
                }
                throw PythonOps.TypeError("Unexpected boolean operator: {0}", op);
            }

            public boolop op { get; set; }

            public PythonList values { get; set; }
        }

        [PythonType]
        public class Break : stmt {
            internal static readonly Break Instance = new Break();

            internal Break()
                : this(null, null) { }

            public Break([Optional] int? lineno, [Optional] int? col_offset) {
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal override Statement Revert() {
                return new BreakStatement();
            }
        }

        [PythonType]
        public class Bytes : expr {
            public Bytes() {
                _fields = AstNodeInitializer.GetFields<Bytes>( nameof(s));
            }

            internal Bytes(object s)
                : this(s, null, null) { }

            public Bytes(object s, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.s = s;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal override AstExpression Revert() {
                return new ConstantExpression(s);
            }

            public object s { get; set; }
        }

        [PythonType]
        public class Call : expr {
            public Call() {
                _fields = AstNodeInitializer.GetFields<Call>( nameof(func), nameof(args), nameof(keywords));
            }

            public Call(expr func, PythonList args, PythonList keywords, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.func = func;
                this.args = args;
                this.keywords = keywords;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal Call(CallExpression call)
                : this() {
                args = new PythonList(call.Args.Count);
                foreach (var arg in call.Args) {
                    args.AddNoLock(Convert(arg));
                }
                keywords = new PythonList(call.Kwargs.Count);
                foreach (var arg in call.Kwargs) {
                    keywords.AddNoLock(new keyword(arg));
                }
                func = Convert(call.Target);
            }

            internal override AstExpression Revert() {
                AstExpression target = expr.Revert(func);
                List<AstExpression> newArgs = new();
                List<Keyword> newKwargs = new();
                foreach (expr ex in args) {
                    newArgs.Add(ex.Revert());
                }
                foreach (keyword kw in keywords) {
                    newKwargs.Add(new Keyword(kw.arg, kw.value.Revert()));
                }

                return new CallExpression(target, newArgs, newKwargs);
            }

            public expr func { get; set; }

            public PythonList args { get; set; }

            public PythonList keywords { get; set; }
        }

        [PythonType]
        public class ClassDef : stmt {
            public ClassDef() {
                _fields = AstNodeInitializer.GetFields<ClassDef>( nameof(name), nameof(bases), nameof(keywords), nameof(body), nameof(decorator_list), nameof(type_params));
                type_params = new PythonList();
            }

            public ClassDef(
                string name,
                PythonList bases,
                PythonList keywords,
                PythonList body,
                PythonList decorator_list,
                [Optional] PythonList type_params,
                [Optional] int? lineno,
                [Optional] int? col_offset)
                : this() {
                this.name = name;
                this.bases = bases;
                this.keywords = keywords;
                this.body = body;
                this.decorator_list = decorator_list;
                if (type_params is not null) {
                    this.type_params = type_params;
                }
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal ClassDef(ClassDefinition def)
                : this() {
                name = def.Name;
                bases = new PythonList(def.Bases.Count);
                foreach (var arg in def.Bases) {
                    bases.AddNoLock(Convert(arg));
                }
                keywords = new PythonList(def.Keywords.Count);
                foreach (var arg in def.Keywords) {
                    keywords.AddNoLock(new keyword(arg));
                }
                body = ConvertStatements(def.Body);
                decorator_list = ConvertDecorators(def.Decorators);
                type_params = ConvertTypeParameters(def.TypeParameters);
            }

            internal override Statement Revert() {
                List<AstExpression> newBases = new();
                List<Keyword> newKeywords = new();
                foreach (expr ex in bases) {
                    newBases.Add(ex.Revert());
                }
                foreach (keyword kw in keywords) {
                    newKeywords.Add(new Keyword(kw.arg, kw.value.Revert()));
                }

                ClassDefinition cd = new ClassDefinition(
                    name,
                    newBases,
                    newKeywords,
                    RevertStmts(body),
                    RevertTypeParameters(type_params));
                if (decorator_list.Count != 0)
                    cd.Decorators = expr.RevertExprs(decorator_list);
                return cd;
            }

            public string name { get; set; }

            public PythonList bases { get; set; }

            public PythonList keywords { get; set; }

            public PythonList body { get; set; }

            public PythonList decorator_list { get; set; }

            public PythonList type_params { get; set; }
        }

        [PythonType]
        public class Compare : expr {
            public Compare() {
                _fields = AstNodeInitializer.GetFields<Compare>( nameof(left), nameof(ops), nameof(comparators));
            }

            public Compare(expr left, PythonList ops, PythonList comparators,
                [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.left = left;
                this.ops = ops;
                this.comparators = comparators;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal Compare(BinaryExpression expr)
                : this() {
                left = Convert(expr.Left);
                ops = new PythonList();
                comparators = new PythonList();
                while (BinaryExpression.IsComparison(expr.Right)) {
                    BinaryExpression right = (BinaryExpression)expr.Right;
                    // start accumulating ops and comparators
                    ops.AddNoLock(Convert(expr.Operator));
                    comparators.AddNoLock(Convert(right.Left));
                    expr = right;
                }
                ops.AddNoLock(Convert(expr.Operator));
                comparators.AddNoLock(Convert(expr.Right));
            }

            internal override AstExpression Revert() {
                // the most likely case first
                if (ops.Count == 1) {
                    return new BinaryExpression(
                        ((cmpop)(ops[0])).Revert(),
                        expr.Revert(left),
                        expr.Revert(comparators[0]));
                }

                // chaining of comparators is processed here (a>b>c> ...)
                Debug.Assert(ops.Count > 1, "expected 2 or more ops in chained comparator");
                int i = ops.Count - 1;
                BinaryExpression right = new BinaryExpression(
                        ((cmpop)(ops[i])).Revert(),
                        expr.Revert(comparators[i - 1]),
                        expr.Revert(comparators[i]));
                i--;
                while (i > 0) {
                    right = new BinaryExpression(
                        ((cmpop)(ops[i])).Revert(),
                        expr.Revert(comparators[i - 1]),
                        right);
                    i--;
                }
                return new BinaryExpression(
                        ((cmpop)(ops[0])).Revert(),
                        expr.Revert(left),
                        right);
            }

            public expr left { get; set; }

            public PythonList ops { get; set; }

            public PythonList comparators { get; set; }
        }

        [PythonType]
        public class Constant : expr {
            public Constant() {
                _fields = AstNodeInitializer.GetFields<Constant>( nameof(value), nameof(kind));
            }

            internal Constant(object value)
                : this(value, null, null) { }

            public Constant(object value, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.value = value;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal override AstExpression Revert() {
                return new ConstantExpression(value);
            }

            public object value { get; set; }
            public string kind { get; set; }
        }

        [PythonType]
        public class Continue : stmt {
            internal static readonly Continue Instance = new Continue();

            internal Continue()
                : this(null, null) { }

            public Continue([Optional] int? lineno, [Optional] int? col_offset) {
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal override Statement Revert() {
                return new ContinueStatement();
            }
        }

        [PythonType]
        public class Del : expr_context {
            internal static readonly Del Instance = new Del();
        }

        [PythonType]
        public class Delete : stmt {
            public Delete() {
                _fields = AstNodeInitializer.GetFields<Delete>( nameof(targets));
            }

            public Delete(PythonList targets, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.targets = targets;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal Delete(DelStatement stmt)
                : this() {
                targets = new PythonList(stmt.Expressions.Count);
                foreach (AstExpression expr in stmt.Expressions)
                    targets.AddNoLock(Convert(expr, Del.Instance));
            }

            internal override Statement Revert() {
                return new DelStatement(expr.RevertExprs(targets));
            }

            public PythonList targets { get; set; }
        }

        [PythonType]
        public class Dict : expr {
            public Dict() {
                _fields = AstNodeInitializer.GetFields<Dict>( nameof(keys), nameof(values));
            }

            public Dict(PythonList keys, PythonList values, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.keys = keys;
                this.values = values;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal Dict(DictionaryExpression expr)
                : this() {
                keys = new PythonList(expr.Items.Count);
                values = new PythonList(expr.Items.Count);
                foreach (SliceExpression item in expr.Items) {
                    keys.AddNoLock(item.SliceStart is null ? null : Convert(item.SliceStart));
                    values.AddNoLock(Convert(item.SliceStop));
                }
            }

            internal override AstExpression Revert() {
                SliceExpression[] e = new SliceExpression[values.Count];
                for (int i = 0; i < values.Count; i++) {
                    e[i] = new SliceExpression(
                        expr.Revert(keys[i]),
                        expr.Revert(values[i]),
                        null);
                }
                return new DictionaryExpression(e);
            }

            public PythonList keys { get; set; }

            public PythonList values { get; set; }
        }

        [PythonType]
        public class DictComp : expr {
            public DictComp() {
                _fields = AstNodeInitializer.GetFields<DictComp>( nameof(key), nameof(value), nameof(generators));
            }

            public DictComp(expr key, expr value, PythonList generators,
                [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.key = key;
                this.value = value;
                this.generators = generators;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal DictComp(DictionaryComprehension comp)
                : this() {
                key = comp.Key is null ? null : Convert(comp.Key);
                value = comp.Value is null ? null : Convert(comp.Value);
                generators = Convert(comp.Iterators);
            }

            internal override AstExpression Revert() {
                return new DictionaryComprehension(expr.Revert(key), expr.Revert(value), comprehension.RevertComprehensions(generators));
            }

            public expr key { get; set; }

            public expr value { get; set; }

            public PythonList generators { get; set; }
        }

        [PythonType]
        public class Div : @operator {
            internal static readonly Div Instance = new Div();
            internal override PythonOperator Revert() => PythonOperator.TrueDivide;
        }

        [PythonType]
        public class Ellipsis : expr {
            internal static readonly Ellipsis Instance = new Ellipsis();
            internal override AstExpression Revert() => new ConstantExpression(PythonOps.Ellipsis);
        }

        [PythonType]
        public class Eq : cmpop {
            internal static readonly Eq Instance = new Eq();
            internal override PythonOperator Revert() => PythonOperator.Equal;
        }

        [PythonType]
        public class ExceptHandler : excepthandler {
            public ExceptHandler() {
                _fields = AstNodeInitializer.GetFields<ExceptHandler>( nameof(type), nameof(name), nameof(body));
            }

            public ExceptHandler([Optional] expr type, [Optional] string name, PythonList body,
                [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.type = type;
                this.name = name;
                this.body = body;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal ExceptHandler(TryStatementHandler stmt)
                : this() {
                if (stmt.Test != null)
                    type = Convert(stmt.Test);
                if (stmt.Target != null)
                    name = (stmt.Target as NameExpression)?.Name;

                body = ConvertStatements(stmt.Body);
            }

            internal TryStatementHandler RevertHandler(bool isStar = false) {
                return new TryStatementHandler(
                    expr.Revert(type),
                    name is null
                        ? null
                        : new NameExpression(name),
                    stmt.RevertStmts(body),
                    isStar);
            }

            public expr type { get; set; }

            public string name { get; set; }

            public PythonList body { get; set; }
        }

        [PythonType]
        public class Expr : stmt {
            public Expr() {
                _fields = AstNodeInitializer.GetFields<Expr>( nameof(value));
            }

            public Expr(expr value, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.value = value;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal Expr(ExpressionStatement stmt)
                : this() {
                value = Convert(stmt.Expression);
            }

            internal override Statement Revert() {
                return new ExpressionStatement(expr.Revert(value));
            }

            public expr value { get; set; }
        }

        [PythonType]
        public class Expression : mod {
            public Expression() {
                _fields = AstNodeInitializer.GetFields<Expression>( nameof(body));
            }

            public Expression(expr body)
                : this() {
                this.body = body;
            }

            internal Expression(SuiteStatement suite)
                : this() {
                body = Convert(((ExpressionStatement)suite.Statements[0]).Expression);
            }

            internal override PythonList GetStatements() {
                return PythonList.FromArrayNoCopy(body);
            }

            public expr body { get; set; }
        }

        [PythonType]
        public class ExtSlice : expr {
            public ExtSlice() {
                _fields = AstNodeInitializer.GetFields<ExtSlice>( nameof(dims));
            }

            public ExtSlice(PythonList dims)
                : this() {
                this.dims = dims;
            }

            internal AstExpression[] RevertExpressions() {
                List<AstExpression> ret = new List<AstExpression>(dims.Count);
                foreach (expr ex in dims)
                    ret.Add(expr.Revert(ex));
                return ret.ToArray();
            }

            public PythonList dims { get; set; }
        }

        [PythonType]
        public class FloorDiv : @operator {
            internal static readonly FloorDiv Instance = new FloorDiv();
            internal override PythonOperator Revert() => PythonOperator.FloorDivide;
        }

        [PythonType]
        public class For : stmt {
            public For() {
                _fields = AstNodeInitializer.GetFields<For>( nameof(target), nameof(iter), nameof(body), nameof(orelse), nameof(type_comment));
            }

            public For(
                expr target,
                expr iter,
                PythonList body,
                [Optional] PythonList orelse,
                [Optional] string type_comment,
                [Optional] int? lineno,
                [Optional] int? col_offset)
                : this() {
                this.target = target;
                this.iter = iter;
                this.body = body;
                if (null == orelse)
                    this.orelse = new PythonList();
                else
                    this.orelse = orelse;
                this.type_comment = type_comment;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal For(ForStatement stmt)
                : this() {
                target = Convert(stmt.Left, Store.Instance);
                iter = Convert(stmt.List);
                body = ConvertStatements(stmt.Body);
                orelse = ConvertStatements(stmt.Else, true);
            }

            internal override Statement Revert() {
                return new ForStatement(expr.Revert(target), expr.Revert(iter), RevertStmts(body), RevertStmts(orelse));
            }

            public expr target { get; set; }

            public expr iter { get; set; }

            public PythonList body { get; set; }

            public PythonList orelse { get; set; }

            public string type_comment { get; set; }
        }

        [PythonType]
        public class FormattedValue : expr {
            private static readonly PythonTuple __fields = PythonTuple.MakeTuple(nameof(value), nameof(conversion), nameof(format_spec));
            public FormattedValue() {
                _fields = __fields;
            }

            public FormattedValue(expr value, int conversion, expr format_spec, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.value = value;
                this.conversion = conversion;
                this.format_spec = format_spec;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal FormattedValue(FormattedValueExpression expr)
                : this(
                    Convert(expr.Value),
                    expr.Conversion ?? -1,
                    expr.FormatSpec == null
                        ? null
                        : Convert(expr.FormatSpec)) {
            }

            internal override AstExpression Revert() {
                char? conv = conversion == -1 ? null : checked((char)conversion);
                return new FormattedValueExpression(Revert(value), conv, format_spec == null ? null : (Revert(format_spec) as JoinedStringExpression));
            }

            public expr value { get; set; }
            public int conversion { get; set; }
            public expr format_spec { get; set; }
        }

        [PythonType]
        public class FunctionDef : stmt {
            public FunctionDef() {
                _fields = AstNodeInitializer.GetFields<FunctionDef>( nameof(name), nameof(args), nameof(body), nameof(decorator_list), nameof(returns), nameof(type_comment), nameof(type_params));
                type_params = new PythonList();
            }

            public FunctionDef(
                string name,
                arguments args,
                PythonList body,
                PythonList decorator_list,
                expr returns,
                [Optional] string type_comment,
                [Optional] PythonList type_params,
                [Optional] int? lineno,
                [Optional] int? col_offset)
                : this() {
                this.name = name;
                this.args = args;
                this.body = body;
                this.decorator_list = decorator_list;
                this.returns = returns;
                this.type_comment = type_comment;
                if (type_params is not null) {
                    this.type_params = type_params;
                }
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal FunctionDef(FunctionDefinition def)
                : this() {
                name = def.Name;
                args = new arguments(def.Parameters);
                body = ConvertStatements(def.Body);
                decorator_list = ConvertDecorators(def.Decorators);

                if (def.ReturnAnnotation != null)
                    returns = Convert(def.ReturnAnnotation);
                type_params = ConvertTypeParameters(def.TypeParameters);
            }

            internal override Statement Revert() {
                FunctionDefinition fd = new FunctionDefinition(
                    name,
                    args.Revert(),
                    RevertStmts(body),
                    isAsync: false,
                    typeParameters: RevertTypeParameters(type_params));
                fd.ReturnAnnotation = returns?.Revert();
                fd.IsGenerator = _containsYield;
                _containsYield = false;
                if (decorator_list.Count != 0)
                    fd.Decorators = expr.RevertExprs(decorator_list);
                return fd;
            }

            public string name { get; set; }

            public arguments args { get; set; }

            public PythonList body { get; set; }

            public PythonList decorator_list { get; set; }

            public expr returns { get; set; }

            public string type_comment { get; set; }

            public PythonList type_params { get; set; }
        }

        [PythonType]
        public class GeneratorExp : expr {
            public GeneratorExp() {
                _fields = AstNodeInitializer.GetFields<GeneratorExp>( nameof(elt), nameof(generators));
            }

            public GeneratorExp(expr elt, PythonList generators, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.elt = elt;
                this.generators = generators;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            // given following generator: (a for b in c for d in e for f in g)
            // PythonAST (Iron) Representation looks like this:
            //
            // Iterable
            //  NameExpression c
            //
            // Function
            //  FunctionDefinition<genexpr>
            //    Parameter__gen_$_parm__
            //    ForStatement
            //      NameExpression b
            //      NameExpression __gen_$_parm__
            //      ForStatement
            //        NameExpression d
            //        NameExpression e
            //        ForStatement
            //          NameExpression f
            //          NameExpression g
            //          ExpressionStatement
            //            YieldExpression
            //            NameExpression a
            //
            // and corresponding ast (implementation agnostic) looks like this:
            //        ('Expression', ('GeneratorExp', (1, 1),
            //            ('Name', (1, 1), 'a', ('Load',)),
            //            [('comprehension', ('Name', (1, 7), 'b', ('Store',)), ('Name', (1, 12), 'c', ('Load',)), []),
            //             ('comprehension', ('Name', (1, 18), 'd', ('Store',)), ('Name', (1, 23), 'e', ('Load',)), []),
            //             ('comprehension', ('Name', (1, 29), 'f', ('Store',)), ('Name', (1, 34), 'g', ('Load',)), [])
            //            ]))

            internal GeneratorExp(GeneratorExpression expr)
                : this() {
                ExtractListComprehensionIterators walker = new ExtractListComprehensionIterators();
                expr.Function.Body.Walk(walker);
                ComprehensionIterator[] iters = walker.Iterators;
                Debug.Assert(iters.Length != 0, "A generator expression cannot have zero iterators.");
                iters[0] = new ComprehensionFor(((ComprehensionFor)iters[0]).Left, expr.Iterable);
                elt = Convert(walker.Yield.Expression);
                generators = Convert(iters);
            }

            internal class ExtractListComprehensionIterators : PythonWalker {
                private readonly List<ComprehensionIterator> _iterators = new List<ComprehensionIterator>();
                public YieldExpression Yield;

                public ComprehensionIterator[] Iterators {
                    get { return _iterators.ToArray(); }
                }

                public override bool Walk(ForStatement node) {
                    _iterators.Add(new ComprehensionFor(node.Left, node.List));
                    node.Body.Walk(this);
                    return false;
                }

                public override bool Walk(IfStatement node) {
                    _iterators.Add(new ComprehensionIf(node.Tests[0].Test));
                    node.Tests[0].Body.Walk(this);
                    return false;
                }

                public override bool Walk(YieldExpression node) {
                    Yield = node;
                    return false;
                }
            }

            // TODO: following 2 names are copy paste from Parser.cs
            //       it would be better to have them in one place
            private const string generatorFnName = "<genexpr>";
            private const string generatorFnArgName = "__gen_$_parm__";

            internal override AstExpression Revert() {
                Statement stmt = new ExpressionStatement(new YieldExpression(expr.Revert(elt)));
                int comprehensionIdx = generators.Count - 1;
                AstExpression list;
                do {
                    comprehension c = (comprehension)generators[comprehensionIdx];
                    if (c.ifs != null && c.ifs.Count != 0) {
                        int ifIdx = c.ifs.Count - 1;
                        while (ifIdx >= 0) {
                            IfStatementTest ist = new IfStatementTest(expr.Revert(c.ifs[ifIdx]), stmt);
                            stmt = new IfStatement(new IfStatementTest[] { ist }, null);
                            ifIdx--;
                        }
                    }
                    list = expr.Revert(c.iter);
                    stmt = new ForStatement(expr.Revert(c.target), list, stmt, null);
                    comprehensionIdx--;
                } while (comprehensionIdx >= 0);
                ((ForStatement)stmt).List = new NameExpression(generatorFnArgName);
                Parameter parameter = new Parameter(generatorFnArgName, 0);
                FunctionDefinition functionDefinition = new(generatorFnName, [parameter], stmt) {
                    IsGenerator = true,
                    IsGeneratorExpression = true
                };
                return new GeneratorExpression(functionDefinition, list);
            }

            public expr elt { get; set; }

            public PythonList generators { get; set; }
        }

        [PythonType]
        public class Global : stmt {
            public Global() {
                _fields = AstNodeInitializer.GetFields<Global>( nameof(names));
            }

            public Global(PythonList names, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.names = names;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal Global(GlobalStatement stmt)
                : this() {
                names = PythonList.FromGenericCollection(stmt.Names);
            }

            internal override Statement Revert() {
                string[] newNames = new string[names.Count];
                for (int i = 0; i < names.Count; i++)
                    newNames[i] = (string)names[i];
                return new GlobalStatement(newNames);
            }

            public PythonList names { get; set; }
        }

        [PythonType]
        public class Gt : cmpop {
            internal static readonly Gt Instance = new Gt();
            internal override PythonOperator Revert() => PythonOperator.GreaterThan;
        }

        [PythonType]
        [Documentation("GtE")]
        public class GtE : cmpop {
            internal static readonly GtE Instance = new GtE();
            internal override PythonOperator Revert() => PythonOperator.GreaterThanOrEqual;
        }

        [PythonType]
        public class If : stmt {
            public If() {
                _fields = AstNodeInitializer.GetFields<If>( nameof(test), nameof(body), nameof(orelse));
            }

            public If(expr test, PythonList body, [Optional] PythonList orelse,
                [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.test = test;
                this.body = body;
                if (null == orelse)
                    this.orelse = new PythonList();
                else
                    this.orelse = orelse;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal If(IfStatement stmt)
                : this() {
                If current = this;
                If parent = null;
                foreach (IfStatementTest ifTest in stmt.Tests) {
                    if (parent != null) {
                        current = new If();
                        parent.orelse = PythonList.FromArrayNoCopy(current);
                    }

                    current.Initialize(ifTest);
                    parent = current;
                }

                current.orelse = ConvertStatements(stmt.ElseStatement, true);
            }

            internal void Initialize(IfStatementTest ifTest) {
                test = Convert(ifTest.Test);
                body = ConvertStatements(ifTest.Body);
                GetSourceLocation(ifTest);
            }

            internal override Statement Revert() {
                List<IfStatementTest> tests = new List<IfStatementTest>();
                tests.Add(new IfStatementTest(expr.Revert(test), RevertStmts(body)));
                If currIf = this;
                while (currIf.orelse != null && currIf.orelse.Count == 1 && currIf.orelse[0] is If) {
                    If orelse = (If)currIf.orelse[0];
                    tests.Add(new IfStatementTest(expr.Revert(orelse.test), RevertStmts(orelse.body)));
                    currIf = orelse;
                }
                return new IfStatement(tests.ToArray(), RevertStmts(currIf.orelse));
            }

            public expr test { get; set; }

            public PythonList body { get; set; }

            public PythonList orelse { get; set; }
        }

        [PythonType]
        public class IfExp : expr {
            public IfExp() {
                _fields = AstNodeInitializer.GetFields<IfExp>( nameof(test), nameof(body), nameof(orelse));
            }

            public IfExp(expr test, expr body, expr orelse, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.test = test;
                this.body = body;
                this.orelse = orelse;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal IfExp(ConditionalExpression cond)
                : this() {
                test = Convert(cond.Test);
                body = Convert(cond.TrueExpression);
                orelse = Convert(cond.FalseExpression);
            }

            internal override AstExpression Revert() {
                return new ConditionalExpression(expr.Revert(test), expr.Revert(body), expr.Revert(orelse));
            }

            public expr test { get; set; }

            public expr body { get; set; }

            public expr orelse { get; set; }
        }

        private static char[] MODULE_NAME_SPLITTER = new char[1] { '.' };


        [PythonType]
        public class Import : stmt {
            public Import() {
                _fields = AstNodeInitializer.GetFields<Import>( nameof(names), nameof(is_lazy));
                is_lazy = 0;
            }

            public Import(PythonList names, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.names = names;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal Import(ImportStatement stmt)
                : this() {
                names = ConvertAliases(stmt.Names, stmt.AsNames);
                int searchStart = Math.Max(0, stmt.StartIndex);
                int keyword = FindAliasStart(
                    searchStart,
                    stmt.EndIndex,
                    "import");
                if (keyword >= 0) {
                    searchStart = keyword + "import".Length;
                }
                SetAliasesFromSource(
                    names,
                    searchStart,
                    stmt.EndIndex);
                is_lazy = stmt.IsLazy ? 1 : 0;
            }

            internal override Statement Revert() {
                ModuleName[] moduleNames = new ModuleName[names.Count];
                String[] asNames = new String[names.Count];
                for (int i = 0; i < names.Count; i++) {
                    alias alias = (alias)names[i];
                    moduleNames[i] = new ModuleName(alias.name.Split(MODULE_NAME_SPLITTER));
                    asNames[i] = alias.asname;
                }
                return new ImportStatement(
                    moduleNames,
                    asNames,
                    is_lazy.GetValueOrDefault() != 0);
            }

            public PythonList names { get; set; }

            public int? is_lazy { get; set; }
        }

        [PythonType]
        public class ImportFrom : stmt {
            public ImportFrom() {
                _fields = AstNodeInitializer.GetFields<ImportFrom>( nameof(module), nameof(names), nameof(level), nameof(is_lazy));
                is_lazy = 0;
            }

            public ImportFrom([Optional] string module, PythonList names, [Optional] int? level,
                [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.module = module;
                this.names = names;
                this.level = level;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            public ImportFrom(FromImportStatement stmt)
                : this() {
                module = stmt.Root.MakeString();
                module = string.IsNullOrEmpty(module) ? null : module;
                names = ConvertAliases(stmt.Names, stmt.AsNames);
                int searchStart = Math.Max(0, stmt.StartIndex);
                int keyword = FindAliasStart(
                    searchStart,
                    stmt.EndIndex,
                    "import");
                if (keyword >= 0) {
                    searchStart = keyword + "import".Length;
                }
                SetAliasesFromSource(
                    names,
                    searchStart,
                    stmt.EndIndex);
                level = 0;
                if (stmt.Root is RelativeModuleName)
                    level = ((RelativeModuleName)stmt.Root).DotCount;
                is_lazy = stmt.IsLazy ? 1 : 0;
            }

            internal override Statement Revert() {
                ModuleName root;
                if (module is null) {
                    root = new RelativeModuleName(
                        Array.Empty<string>(),
                        level.GetValueOrDefault());
                } else {
                    if (module[0] == '.') // relative module
                        root = new RelativeModuleName(
                            module.Split(MODULE_NAME_SPLITTER),
                            level.GetValueOrDefault());
                    else {
                        root = new ModuleName(module.Split(MODULE_NAME_SPLITTER));
                    }
                }

                if (names.Count == 1 && ((alias)names[0]).name == "*")
                    return new FromImportStatement(
                        root,
                        (string[])FromImportStatement.Star,
                        null,
                        false,
                        is_lazy.GetValueOrDefault() != 0);

                String[] newNames = new String[names.Count];
                String[] asNames = new String[names.Count];
                for (int i = 0; i < names.Count; i++) {
                    alias alias = (alias)names[i];
                    newNames[i] = alias.name;
                    asNames[i] = alias.asname;
                }
                return new FromImportStatement(
                    root,
                    newNames,
                    asNames,
                    false,
                    is_lazy.GetValueOrDefault() != 0);
            }

            public string module { get; set; }

            public PythonList names { get; set; }

            public int? level { get; set; }

            public int? is_lazy { get; set; }
        }

        [PythonType]
        public class In : cmpop {
            internal static readonly In Instance = new In();
            internal override PythonOperator Revert() => PythonOperator.In;
        }

        [PythonType]
        public class Index : expr {
            public Index() {
                _fields = AstNodeInitializer.GetFields<Index>( nameof(value));
            }

            public Index(expr value)
                : this() {
                this.value = value;
            }

            public expr value { get; set; }
        }

        [PythonType]
        public class Interactive : mod {
            public Interactive() {
                _fields = AstNodeInitializer.GetFields<Interactive>( nameof(body));
            }

            public Interactive(PythonList body)
                : this() {
                this.body = body;
            }

            internal Interactive(SuiteStatement suite)
                : this() {
                body = ConvertStatements(suite);
            }

            internal override PythonList GetStatements() {
                return body;
            }

            public PythonList body { get; set; }
        }

        [PythonType]
        public class Invert : unaryop {
            internal static readonly Invert Instance = new Invert();
            internal override PythonOperator Revert() => PythonOperator.Invert;
        }

        [PythonType]
        public class Is : cmpop {
            internal static readonly Is Instance = new Is();
            internal override PythonOperator Revert() => PythonOperator.Is;
        }

        [PythonType]
        public class IsNot : cmpop {
            internal static readonly IsNot Instance = new IsNot();
            internal override PythonOperator Revert() => PythonOperator.IsNot;
        }

        [PythonType]
        public class JoinedStr : expr {
            private static readonly PythonTuple __fields = PythonTuple.MakeTuple(nameof(values));

            public JoinedStr() {
                _fields = __fields;
            }

            public JoinedStr(PythonList values, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.values = values;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal JoinedStr(JoinedStringExpression expr)
                : this() {
                values = new PythonList(expr.Values.Count);
                foreach (var val in expr.Values)
                    values.AddNoLock(Convert(val));
                ApplyJoinedStringLocations(expr, this);
            }

            internal override AstExpression Revert() {
                var e = new AstExpression[values.Count];
                int i = 0;
                foreach (expr el in values)
                    e[i++] = Revert(el);
                return new JoinedStringExpression(e);
            }

            public PythonList values { get; set; }
        }

        [PythonType]
        public class Lambda : expr {
            public Lambda() {
                _fields = AstNodeInitializer.GetFields<Lambda>( nameof(args), nameof(body));
            }

            public Lambda(arguments args, expr body, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.args = args;
                this.body = body;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal Lambda(LambdaExpression lambda)
                : this() {
                FunctionDef def = (FunctionDef)Convert(lambda.Function);
                args = def.args;
                Debug.Assert(def.body.Count == 1, "LambdaExpression body should be one statement.");
                stmt statement = (stmt)def.body[0];
                if (statement is Return)
                    body = ((Return)statement).value;
                else if (statement is Expr) {
                    // What should be sufficient is:
                    // _body = ((Expr)statement).value;
                    // but, AST comes with trees containing twice YieldExpression.
                    // For:
                    //   lambda x: (yield x)
                    // it comes back with:
                    //
                    //IronPython.Compiler.Ast.LambdaExpression
                    //IronPython.Compiler.Ast.FunctionDefinition<lambda$334>generator
                    //  IronPython.Compiler.Ast.Parameter  x
                    //  IronPython.Compiler.Ast.ExpressionStatement
                    //    IronPython.Compiler.Ast.YieldExpression     <<<<<<<<
                    //      IronPython.Compiler.Ast.YieldExpression   <<<<<<<< why twice?
                    //        IronPython.Compiler.Ast.NameExpression x

                    body = ((Yield)((Expr)statement).value).value;
                } else
                    throw PythonOps.TypeError("Unexpected statement type: {0}, expected Return or Expr", statement.GetType());
            }

            internal override AstExpression Revert() {
                Statement newBody;
                AstExpression exp = expr.Revert(body);
                if (!_containsYield)
                    newBody = new ReturnStatement(exp);
                else
                    newBody = new ExpressionStatement(exp);
                Parameter[] para = args.Revert();
                FunctionDefinition fd = new FunctionDefinition(null, para, newBody);
                fd.IsGenerator = _containsYield;
                _containsYield = false;
                return new LambdaExpression(fd);
            }

            public arguments args { get; set; }

            public expr body { get; set; }
        }

        [PythonType]
        public class List : expr {
            public List() {
                _fields = AstNodeInitializer.GetFields<List>( nameof(elts), nameof(ctx));
            }

            public List(PythonList elts, [Optional] expr_context ctx, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.elts = elts;
                this.ctx = ctx ?? Load.Instance;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal List(ListExpression list, expr_context ctx)
                : this() {
                elts = new PythonList(list.Items.Count);
                foreach (AstExpression expr in list.Items)
                    elts.AddNoLock(Convert(expr, ctx));

                this.ctx = ctx;
            }

            internal override AstExpression Revert() {
                AstExpression[] e = new AstExpression[elts.Count];
                int i = 0;
                foreach (expr el in elts)
                    e[i++] = expr.Revert(el);
                return new ListExpression(e);
            }

            public PythonList elts { get; set; }

            public expr_context ctx { get; set; }
        }

        [PythonType]
        public class ListComp : expr {
            public ListComp() {
                _fields = AstNodeInitializer.GetFields<ListComp>( nameof(elt), nameof(generators));
            }

            public ListComp(expr elt, PythonList generators, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.elt = elt;
                this.generators = generators;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal ListComp(ListComprehension comp)
                : this() {
                elt = Convert(comp.Item);
                generators = Convert(comp.Iterators);
            }

            internal override AstExpression Revert() {
                AstExpression item = expr.Revert(elt);
                ComprehensionIterator[] iters = comprehension.RevertComprehensions(generators);
                return new ListComprehension(item, iters);
            }

            public expr elt { get; set; }

            public PythonList generators { get; set; }
        }

        [PythonType]
        public class Load : expr_context {
            internal static readonly Load Instance = new Load();
        }

        [PythonType]
        public class Lt : cmpop {
            internal static readonly Lt Instance = new Lt();
            internal override PythonOperator Revert() => PythonOperator.LessThan;
        }

        [PythonType]
        public class LtE : cmpop {
            internal static readonly LtE Instance = new LtE();
            internal override PythonOperator Revert() => PythonOperator.LessThanOrEqual;
        }

        [PythonType]
        public class LShift : @operator {
            internal static readonly LShift Instance = new LShift();
            internal override PythonOperator Revert() => PythonOperator.LeftShift;
        }

        [PythonType]
        public class MatMult : @operator {
            internal static readonly MatMult Instance = new MatMult();
            internal override PythonOperator Revert() => PythonOperator.MatMult;
        }

        [PythonType]
        public class Mod : @operator {
            internal static readonly Mod Instance = new Mod();
            internal override PythonOperator Revert() => PythonOperator.Mod;
        }

        [PythonType]
        public class Module : mod {
            public Module() {
                _fields = AstNodeInitializer.GetFields<Module>( nameof(body), nameof(type_ignores));
                type_ignores = new PythonList();
            }

            public Module(
                PythonList body,
                [Optional] PythonList type_ignores)
                : this() {
                this.body = body;
                if (type_ignores is not null) {
                    this.type_ignores = type_ignores;
                }
            }

            internal Module(SuiteStatement suite)
                : this() {
                body = ConvertStatements(suite);
            }

            public PythonList body { get; set; }

            public PythonList type_ignores { get; set; }

            internal override PythonList GetStatements() {
                return body;
            }
        }

        [PythonType]
        public abstract class type_ignore : AST {
        }

        [PythonType]
        public class TypeIgnore : type_ignore {
            public TypeIgnore() {
                _fields = AstNodeInitializer.GetFields<TypeIgnore>( nameof(lineno), nameof(tag));
            }

            public TypeIgnore(int lineno, string tag) : this() {
                this.lineno = lineno;
                this.tag = tag;
            }

            public string tag { get; set; }
        }

        [PythonType]
        public class Mult : @operator {
            internal static readonly Mult Instance = new Mult();
            internal override PythonOperator Revert() => PythonOperator.Multiply;
        }

        [PythonType]
        [Documentation("Name(identifier id, expr_context ctx)")]
        public class Name : expr {
            public Name() {
                _fields = AstNodeInitializer.GetFields<Name>( nameof(id), nameof(ctx));
            }

            public Name(string id, [Optional] expr_context ctx, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.id = id;
                this.ctx = ctx ?? Load.Instance;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            public Name(String id, expr_context ctx)
                : this(id, ctx, null, null) { }

            internal Name(Parameter para)
                : this(
                    (string)AstNodeInitializer
                        .NormalizeIdentifierValue(
                            nameof(id),
                            para.Name),
                    Param.Instance) {
                GetSourceLocation(para);
            }

            internal Name(NameExpression expr, expr_context ctx)
                : this(
                    (string)AstNodeInitializer
                        .NormalizeIdentifierValue(
                            nameof(id),
                            expr.Name),
                    ctx) { }

            internal override AstExpression Revert() {
                return new NameExpression(id);
            }

            public expr_context ctx { get; set; }

            public string id { get; set; }
        }

        [PythonType]
        public class NameConstant : expr {
            public NameConstant() {
                _fields = AstNodeInitializer.GetFields<NameConstant>( nameof(value));
            }

            public NameConstant(object value, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.value = value;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            public NameConstant(object value)
                : this(value, null, null) { }

            internal override AstExpression Revert() {
                return new ConstantExpression(value);
            }

            public object value { get; set; }
        }

        [PythonType]
        public class NamedExpr : expr {
            public NamedExpr() {
                _fields = AstNodeInitializer.GetFields<NamedExpr>( nameof(target), nameof(value));
            }

            public NamedExpr(expr target, expr value, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.target = target;
                this.value = value;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            public NamedExpr(expr target, expr value)
                : this(target, value, null, null) { }

            internal NamedExpr(NamedExpression expr)
                : this() {
                target = Convert(expr.Target, Store.Instance);
                value = Convert(expr.Value);
            }

            internal override AstExpression Revert() {
                if (target is not Name)
                    throw PythonOps.TypeError("NamedExpr target must be a Name");
                return new NamedExpression((NameExpression)Revert(target), Revert(value));
            }

            public expr target { get; set; }

            public expr value { get; set; }
        }

        [PythonType]
        public class Nonlocal : stmt {
            public Nonlocal() {
                _fields = AstNodeInitializer.GetFields<Nonlocal>( nameof(names));
            }

            public Nonlocal(PythonList names, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.names = names;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal Nonlocal(NonlocalStatement stmt)
                : this() {
                names = PythonList.FromGenericCollection(stmt.Names);
            }

            internal override Statement Revert() {
                string[] newNames = new string[names.Count];
                for (int i = 0; i < names.Count; i++)
                    newNames[i] = (string)names[i];
                return new NonlocalStatement(newNames);
            }

            public PythonList names { get; set; }
        }

        [PythonType]
        public class Not : unaryop {
            internal static readonly Not Instance = new Not();
            internal override PythonOperator Revert() => PythonOperator.Not;
        }

        [PythonType]
        public class NotEq : cmpop {
            internal static readonly NotEq Instance = new NotEq();
            internal override PythonOperator Revert() => PythonOperator.NotEqual;
        }

        [PythonType]
        public class NotIn : cmpop {
            internal static readonly NotIn Instance = new NotIn();
            internal override PythonOperator Revert() => PythonOperator.NotIn;
        }

        [PythonType]
        public class Num : expr {
            public Num() {
                _fields = AstNodeInitializer.GetFields<Num>( nameof(n));
            }

            internal Num(object n)
                : this(n, null, null) { }

            public Num(object n, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.n = n;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal override AstExpression Revert() {
                return new ConstantExpression(n);
            }

            public object n { get; set; }
        }

        [PythonType]
        public class Or : boolop {
            internal static readonly Or Instance = new Or();
        }

        [PythonType]
        public class Param : expr_context {
            internal static readonly Param Instance = new Param();
        }

        [PythonType]
        public class Pass : stmt {
            internal static readonly Pass Instance = new Pass();

            internal Pass()
                : this(null, null) { }

            public Pass([Optional] int? lineno, [Optional] int? col_offset) {
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal override Statement Revert() {
                return new EmptyStatement();
            }
        }

        [PythonType]
        public class Pow : @operator {
            internal static readonly Pow Instance = new Pow();
            internal override PythonOperator Revert() => PythonOperator.Power;
        }

        [PythonType]
        public class Raise : stmt {
            public Raise() {
                _fields = AstNodeInitializer.GetFields<Raise>( nameof(exc), nameof(cause));
            }

            public Raise(expr exc, expr cause, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.exc = exc;
                this.cause = cause;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal Raise(RaiseStatement stmt)
                : this() {
                if (stmt.Exception != null)
                    exc = Convert(stmt.Exception);
                if (stmt.Cause != null)
                    cause = Convert(stmt.Cause);
            }

            internal override Statement Revert() {
                return new RaiseStatement(expr.Revert(exc), expr.Revert(cause));
            }

            public expr exc { get; set; }

            public expr cause { get; set; }
        }


        [PythonType]
        public class Return : stmt {
            public Return() {
                _fields = AstNodeInitializer.GetFields<Return>( nameof(value));
            }

            public Return([Optional] expr value, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.value = value;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            public Return(ReturnStatement statement)
                : this() {
                // statement.Expression is never null
                //or is it?
                if (statement.Expression == null)
                    value = null;
                else
                    value = Convert(statement.Expression);
            }

            internal override Statement Revert() {
                return new ReturnStatement(expr.Revert(value));
            }

            public expr value { get; set; }
        }

        [PythonType]
        public class RShift : @operator {
            internal static readonly RShift Instance = new RShift();
            internal override PythonOperator Revert() => PythonOperator.RightShift;
        }

        [PythonType]
        public class Set : expr {
            public Set() {
                _fields = AstNodeInitializer.GetFields<Set>( nameof(elts));
            }

            public Set(PythonList elts, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.elts = elts;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal Set(SetExpression setExpression)
                : this() {
                elts = new PythonList(setExpression.Items.Count);
                foreach (AstExpression item in setExpression.Items) {
                    elts.AddNoLock(Convert(item));
                }
            }

            internal override AstExpression Revert() {
                AstExpression[] e = new AstExpression[elts.Count];
                int i = 0;
                foreach (expr el in elts)
                    e[i++] = expr.Revert(el);
                return new SetExpression(e);
            }

            public PythonList elts { get; set; }
        }

        [PythonType]
        public class SetComp : expr {
            public SetComp() {
                _fields = AstNodeInitializer.GetFields<SetComp>( nameof(elt), nameof(generators));
            }

            public SetComp(expr elt, PythonList generators, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.elt = elt;
                this.generators = generators;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal SetComp(SetComprehension comp)
                : this() {
                elt = Convert(comp.Item);
                generators = Convert(comp.Iterators);
            }

            internal override AstExpression Revert() {
                AstExpression item = expr.Revert(elt);
                ComprehensionIterator[] iters = comprehension.RevertComprehensions(generators);
                return new SetComprehension(item, iters);
            }

            public expr elt { get; set; }

            public PythonList generators { get; set; }
        }


        [PythonType]
        public class Slice : expr {
            public Slice() {
                _fields = AstNodeInitializer.GetFields<Slice>( nameof(lower), nameof(upper), nameof(step));
            }

            public Slice(expr lower, expr upper, expr step)
                // default interpretation of missing step is [:]
                // in order to get [::], please provide explicit Name('None',Load.Instance)
                : this() {
                this.lower = lower;
                this.upper = upper;
                this.step = step;
            }

            internal Slice(SliceExpression expr)
                : this() {
                if (expr.SliceStart != null)
                    lower = Convert(expr.SliceStart);
                if (expr.SliceStop != null)
                    upper = Convert(expr.SliceStop);
                if (expr.SliceStep != null)
                    step = Convert(expr.SliceStep);
            }

            public expr lower { get; set; }

            public expr upper { get; set; }

            public expr step { get; set; }
        }

        [PythonType]
        public class Starred : expr {
            public Starred() {
                _fields = AstNodeInitializer.GetFields<Starred>( nameof(value), nameof(ctx));
            }

            public Starred(expr value, [Optional] expr_context ctx, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.value = value;
                this.ctx = ctx ?? Load.Instance;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            public Starred(expr value, expr_context ctx)
                : this(value, ctx, null, null) { }

            internal Starred(StarredExpression expr, expr_context ctx)
                : this(Convert(expr.Value, ctx), ctx, null, null) { }

            internal override AstExpression Revert() => new StarredExpression(value?.Revert());

            public expr_context ctx { get; set; }

            public expr value { get; set; }
        }

        [PythonType]
        public class Store : expr_context {
            internal static readonly Store Instance = new Store();
        }

        [PythonType]
        public class Str : expr {
            public Str() {
                _fields = AstNodeInitializer.GetFields<Str>( nameof(s));
            }

            internal Str(string s)
                : this(s, null, null) { }

            public Str(string s, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.s = s;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal override AstExpression Revert() {
                return new ConstantExpression(s);
            }

            public string s { get; set; }
        }

        [PythonType]
        public class Sub : @operator {
            internal static readonly Sub Instance = new Sub();
            internal override PythonOperator Revert() => PythonOperator.Subtract;
        }

        [PythonType]
        public class Subscript : expr {
            public Subscript() {
                _fields = AstNodeInitializer.GetFields<Subscript>( nameof(value), nameof(slice), nameof(ctx));
            }

            public Subscript(expr value, expr slice, [Optional] expr_context ctx,
                [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.value = value;
                this.slice = slice;
                this.ctx = ctx ?? Load.Instance;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal Subscript(IndexExpression expr, expr_context ctx)
                : this() {
                value = Convert(expr.Target);
                this.ctx = ctx;
                slice = TrySliceConvert(expr.Index);
                if (slice == null)
                    slice = Convert(expr.Index);
            }

            internal override AstExpression Revert() {
                AstExpression index = null;
                if (slice is Index)
                    index = expr.Revert(((Index)slice).value);
                else if (slice is Slice) {
                    Slice concreteSlice = (Slice)slice;
                    AstExpression start = null;
                    if (concreteSlice.lower != null)
                        start = expr.Revert(concreteSlice.lower);
                    AstExpression stop = null;
                    if (concreteSlice.upper != null)
                        stop = expr.Revert(concreteSlice.upper);
                    AstExpression step = null;
                    if (concreteSlice.step != null)
                        step = expr.Revert(concreteSlice.step);
                    index = new SliceExpression(start, stop, step);
                } else if (slice is ExtSlice) {
                    index = new TupleExpression(
                        true,
                        ((ExtSlice)slice).RevertExpressions());
                } else {
                    index = expr.Revert(slice);
                }
                return new IndexExpression(expr.Revert(value), index);
            }

            public expr value { get; set; }

            public expr slice { get; set; }

            public expr_context ctx { get; set; }
        }

        /// <summary>
        /// Not an actual node. We don't create this, but it's here for compatibility.
        /// </summary>
        [PythonType]
        public class Suite : mod {
            public Suite() {
                _fields = AstNodeInitializer.GetFields<Suite>( nameof(body));
            }

            public Suite(PythonList body)
                : this() {
                this.body = body;
            }

            public PythonList body { get; set; }

            internal override PythonList GetStatements() {
                return body;
            }
        }

        [PythonType]
        public class Try : stmt {
            public Try() {
                _fields = AstNodeInitializer.GetFields<Try>( nameof(body), nameof(handlers), nameof(orelse), nameof(finalbody));
            }

            public Try(PythonList body, PythonList handlers, PythonList orelse, PythonList finalbody,
                [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.body = body;
                this.handlers = handlers;
                this.orelse = orelse;
                this.finalbody = finalbody;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal Try(TryStatement stmt)
                : this() {
                body = ConvertStatements(stmt.Body);

                handlers = new PythonList(stmt.Handlers.Count);
                foreach (TryStatementHandler tryStmt in stmt.Handlers)
                    handlers.AddNoLock(Convert(tryStmt));

                orelse = ConvertStatements(stmt.Else, true);
                finalbody = ConvertStatements(stmt.Finally, true);
            }

            internal override Statement Revert() {
                TryStatementHandler[] tshs = new TryStatementHandler[handlers.Count];
                for (int i = 0; i < handlers.Count; i++) {
                    tshs[i] = ((ExceptHandler)handlers[i]).RevertHandler(IsStarNode);
                }
                return new TryStatement(RevertStmts(body), tshs, orelse.Count == 0 ? null : RevertStmts(orelse), RevertStmts(finalbody));
            }

            protected virtual bool IsStarNode => false;

            public PythonList body { get; set; }

            public PythonList handlers { get; set; }

            public PythonList orelse { get; set; }

            public PythonList finalbody { get; set; }
        }

        [PythonType]
        public class Tuple : expr {
            public Tuple() {
                _fields = AstNodeInitializer.GetFields<Tuple>( nameof(elts), nameof(ctx));
            }

            public Tuple(PythonList elts, [Optional] expr_context ctx, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.elts = elts;
                this.ctx = ctx ?? Load.Instance;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal Tuple(TupleExpression list, expr_context ctx)
                : this() {
                elts = new PythonList(list.Items.Count);
                foreach (AstExpression expr in list.Items)
                    elts.AddNoLock(Convert(expr, ctx));

                this.ctx = ctx;
            }

            internal override AstExpression Revert() {
                AstExpression[] e = new AstExpression[elts.Count];
                int i = 0;
                foreach (expr el in elts)
                    e[i++] = expr.Revert(el);
                return new TupleExpression(false, e);
            }

            public PythonList elts { get; set; }

            public expr_context ctx { get; set; }
        }

        [PythonType]
        public class UnaryOp : expr {
            public UnaryOp() {
                _fields = AstNodeInitializer.GetFields<UnaryOp>( nameof(op), nameof(operand));
            }

            internal UnaryOp(UnaryExpression expression)
                : this() {
                op = (unaryop)Convert(expression.Operator);
                operand = Convert(expression.Expression);
            }

            public UnaryOp(unaryop op, expr operand, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.op = op;
                this.operand = operand;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal override AstExpression Revert() {
                return new UnaryExpression(op.Revert(), expr.Revert(operand));
            }

            public unaryop op { get; set; }

            public expr operand { get; set; }

            internal expr TryTrimTrivialUnaryOp() {
                // in case of +constant or -constant returns underlying Num
                // representation, otherwise unmodified itself
                if (!(operand is Num num)) {
                    return this;
                }
                if (op is UAdd) {
                    return num;
                }
                if (!(op is USub)) {
                    return this;
                }
                // list of possible types can be found in:
                // class AST {
                //     internal static expr Convert(ConstantExpression expr);
                // }
                if (num.n is int) {
                    num.n = -(int)num.n;
                } else if (num.n is double) {
                    num.n = -(double)num.n;
                } else if (num.n is Int64) {
                    num.n = -(Int64)num.n;
                } else if (num.n is BigInteger) {
                    num.n = -(BigInteger)num.n;
                } else if (num.n is Complex) {
                    num.n = -(Complex)num.n;
                } else {
                    return this;
                }
                return num;
            }
        }

        [PythonType]
        public class UAdd : unaryop {
            internal static readonly UAdd Instance = new UAdd();
            internal override PythonOperator Revert() => PythonOperator.Pos;
        }

        [PythonType]
        public class USub : unaryop {
            internal static readonly USub Instance = new USub();
            internal override PythonOperator Revert() => PythonOperator.Negate;
        }

        [PythonType]
        public class While : stmt {
            public While() {
                _fields = AstNodeInitializer.GetFields<While>( nameof(test), nameof(body), nameof(orelse));
            }

            public While(expr test, PythonList body, [Optional] PythonList orelse,
                [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.test = test;
                this.body = body;
                if (null == orelse)
                    this.orelse = new PythonList();
                else
                    this.orelse = orelse;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal While(WhileStatement stmt)
                : this() {
                test = Convert(stmt.Test);
                body = ConvertStatements(stmt.Body);
                orelse = ConvertStatements(stmt.ElseStatement, true);
            }

            internal override Statement Revert() {
                return new WhileStatement(expr.Revert(test), RevertStmts(body), RevertStmts(orelse));
            }

            public expr test { get; set; }

            public PythonList body { get; set; }

            public PythonList orelse { get; set; }
        }

        [PythonType]
        public class With : stmt {
            public With() {
                _fields = AstNodeInitializer.GetFields<With>( nameof(items), nameof(body), nameof(type_comment));
            }

            public With(
                PythonList items,
                PythonList body,
                [Optional] string type_comment,
                [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.items = items;
                this.body = body;
                this.type_comment = type_comment;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal With(WithStatement with)
                : this() {
                items = new PythonList();
                WithStatement current = with;
                while (true) {
                    items.AddNoLock(new withitem(
                        Convert(current.ContextManager),
                        current.Variable == null
                            ? null
                            : Convert(current.Variable, Store.Instance)));
                    if (current.Body is WithStatement nested) {
                        current = nested;
                        continue;
                    }
                    body = ConvertStatements(current.Body);
                    break;
                }
            }

            internal override Statement Revert() {
                Statement statement = RevertStmts(this.body);
                foreach (withitem item in items) {
                    statement = new WithStatement(expr.Revert(item.context_expr), expr.Revert(item.optional_vars), statement);
                }
                return statement;
            }

            public PythonList items { get; set; }

            public PythonList body { get; set; }

            public string type_comment { get; set; }
        }

        [PythonType]
        [Documentation("withitem(expr context_expr, expr? optional_vars)")]
        public class withitem : AST {
            public withitem() {
                _fields = AstNodeInitializer.GetFields<withitem>( nameof(context_expr), nameof(optional_vars));
            }

            public withitem(expr context_expr, expr optional_vars,
                [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.context_expr = context_expr;
                this.optional_vars = optional_vars;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            public expr context_expr { get; set; }

            public expr optional_vars { get; set; }
        }

        // if yield is detected, the containing function has to be marked as generator
        internal static bool _containsYield = false;

        [PythonType]
        public class Yield : expr {
            public Yield() {
                _fields = AstNodeInitializer.GetFields<Yield>( nameof(value));
            }

            public Yield([Optional] expr value, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.value = value;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal Yield(YieldExpression expr)
                : this() {
                value = expr.Expression == null ? null : Convert(expr.Expression);
            }

            internal override AstExpression Revert() {
                _containsYield = true;
                return new YieldExpression(value == null ? null : expr.Revert(value));
            }

            public expr value { get; set; }
        }

        [PythonType]
        public class YieldFrom : expr {
            public YieldFrom() {
                _fields = AstNodeInitializer.GetFields<YieldFrom>( nameof(value));
            }

            public YieldFrom([Optional] expr value, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.value = value;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal YieldFrom(YieldFromExpression expr)
                : this() {
                // expr.Expression is never null
                value = Convert(expr.Expression);
            }

            internal override AstExpression Revert() {
                _containsYield = true;
                return new YieldFromExpression(expr.Revert(value));
            }

            public expr value { get; set; }
        }

        [PythonType]
        public class Await : expr {
            public Await() {
                _fields = AstNodeInitializer.GetFields<Await>( nameof(value));
            }

            public Await([Optional] expr value, [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.value = value;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal Await(AwaitExpression expr)
                : this() {
                value = Convert(expr.Expression);
            }

            internal override AstExpression Revert() {
                _containsYield = true;
                return new AwaitExpression(expr.Revert(value));
            }

            public expr value { get; set; }
        }

        [PythonType]
        public class AsyncFor : stmt {
            public AsyncFor() {
                _fields = AstNodeInitializer.GetFields<AsyncFor>( nameof(target), nameof(iter), nameof(body), nameof(orelse), nameof(type_comment));
            }

            public AsyncFor(
                expr target,
                expr iter,
                PythonList body,
                [Optional] PythonList orelse,
                [Optional] string type_comment,
                [Optional] int? lineno,
                [Optional] int? col_offset)
                : this() {
                this.target = target;
                this.iter = iter;
                this.body = body;
                if (null == orelse)
                    this.orelse = new PythonList();
                else
                    this.orelse = orelse;
                this.type_comment = type_comment;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal AsyncFor(AsyncForStatement stmt)
                : this() {
                target = Convert(stmt.Left, Store.Instance);
                iter = Convert(stmt.List);
                body = ConvertStatements(stmt.Body);
                orelse = ConvertStatements(stmt.Else, true);
            }

            internal override Statement Revert() {
                return new AsyncForStatement(expr.Revert(target), expr.Revert(iter), RevertStmts(body), RevertStmts(orelse));
            }

            public expr target { get; set; }

            public expr iter { get; set; }

            public PythonList body { get; set; }

            public PythonList orelse { get; set; }

            public string type_comment { get; set; }
        }

        [PythonType]
        public class AsyncWith : stmt {
            public AsyncWith() {
                _fields = AstNodeInitializer.GetFields<AsyncWith>( nameof(items), nameof(body), nameof(type_comment));
            }

            public AsyncWith(
                PythonList items,
                PythonList body,
                [Optional] string type_comment,
                [Optional] int? lineno, [Optional] int? col_offset)
                : this() {
                this.items = items;
                this.body = body;
                this.type_comment = type_comment;
                _lineno = lineno;
                _col_offset = col_offset;
            }

            internal AsyncWith(AsyncWithStatement with)
                : this() {
                items = new PythonList();
                AsyncWithStatement current = with;
                while (true) {
                    items.AddNoLock(new withitem(
                        Convert(current.ContextManager),
                        current.Variable == null
                            ? null
                            : Convert(current.Variable, Store.Instance)));
                    if (current.Body is AsyncWithStatement nested) {
                        current = nested;
                        continue;
                    }
                    body = ConvertStatements(current.Body);
                    break;
                }
            }

            internal override Statement Revert() {
                Statement statement = RevertStmts(this.body);
                foreach (withitem item in items) {
                    statement = new AsyncWithStatement(expr.Revert(item.context_expr), expr.Revert(item.optional_vars), statement);
                }
                return statement;
            }

            public PythonList items { get; set; }

            public PythonList body { get; set; }

            public string type_comment { get; set; }
        }
    }
}
