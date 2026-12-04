// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;

using IronPython.Runtime;
using IronPython.Runtime.Operations;
using IronPython.Runtime.Types;

namespace IronPython.Modules {
    internal static partial class AstNodeInitializer {
        private static bool IsIdentifierField(string fieldName)
            => fieldName is "arg"
                or "asname"
                or "attr"
                or "id"
                or "module"
                or "name"
                or "names"
                or "rest";

        private static bool IsConstantIdentifierField(string fieldName)
            => fieldName is "arg"
                or "asname"
                or "attr"
                or "id"
                or "name";

        private static class FieldSchema<T>
            where T : _ast.AST {
            internal static PythonTuple? Fields;
        }

        // Field names are immutable per AST type, so mirror CPython's shared
        // class-level _fields tuple instead of allocating one per node.
        internal static PythonTuple GetFields<T>(
            string field0,
            string? field1 = null,
            string? field2 = null,
            string? field3 = null,
            string? field4 = null,
            string? field5 = null,
            string? field6 = null,
            string? field7 = null,
            string? field8 = null,
            string? field9 = null)
            where T : _ast.AST {
            PythonTuple? fields = System.Threading.Volatile
                .Read(ref FieldSchema<T>.Fields);
            if (fields is not null) {
                return fields;
            }

            int count = field9 is not null ? 10
                : field8 is not null ? 9
                : field7 is not null ? 8
                : field6 is not null ? 7
                : field5 is not null ? 6
                : field4 is not null ? 5
                : field3 is not null ? 4
                : field2 is not null ? 3
                : field1 is not null ? 2
                : 1;
            var names = new object?[10] {
                field0,
                field1,
                field2,
                field3,
                field4,
                field5,
                field6,
                field7,
                field8,
                field9,
            };
            fields = PythonTuple.MakeTuple(
                names.AsSpan(0, count).ToArray());
            return System.Threading.Interlocked
                .CompareExchange(
                    ref FieldSchema<T>.Fields,
                    fields,
                    null)
                ?? fields;
        }

        internal static void Validate(_ast.AST root) {
            EnsureNoAbstractNodes(
                root,
                new HashSet<object>(
                    ReferenceComparer.Instance));
            CodeContext context = DefaultContext.Default;
            Visit(
                root,
                context,
                new HashSet<object>(ReferenceComparer.Instance));
        }

        private static void EnsureNoAbstractNodes(
            _ast.AST root,
            HashSet<object> visited) {
            if (!visited.Add(root)) {
                return;
            }
            if (root.IsAbstractType) {
                throw PythonOps.TypeError(
                    "compile() expected a valid AST, but got {0}()",
                    DynamicHelpers.GetPythonType(root).Name);
            }

            foreach (object? field in root._fields) {
                if (field is not string fieldName
                    || !root.TryGetFieldValue(
                        fieldName,
                        out object? value)) {
                    continue;
                }

                if (value is _ast.AST child) {
                    EnsureNoAbstractNodes(
                        child,
                        visited);
                } else if (value is IEnumerable sequence
                    && value is not string) {
                    foreach (object? item in sequence) {
                        if (item is _ast.AST itemNode) {
                            EnsureNoAbstractNodes(
                                itemNode,
                                visited);
                        }
                    }
                }
            }
        }

        private static void Visit(
            object? value,
            CodeContext context,
            HashSet<object> visiting) {
            if (value is _ast.AST abstractNode
                && abstractNode.IsAbstractType) {
                throw PythonOps.TypeError(
                    "compile() expected a valid AST, but got {0}()",
                    DynamicHelpers.GetPythonType(abstractNode).Name);
            }

            if (value is _ast.AST node) {
                if (!visiting.Add(node)) {
                    throw PythonOps.RecursionError(
                        "maximum recursion depth exceeded");
                }

                try {
                    node.ValidateSourceLocation();
                    ValidateNode(context, node);
                    foreach (object? field in node._fields) {
                        if (field is not string fieldName) {
                            continue;
                        }

                        if (!PythonOps.TryGetBoundAttr(
                                context,
                                node,
                                fieldName,
                                out object? child)) {
                            if (!AstNodeInitializer.IsOptionalField(
                                    node,
                                    fieldName)
                                && !AllowsNullField(
                                    node,
                                    fieldName)) {
                                throw PythonOps.ValueError(
                                    "field '{0}' is required for {1}",
                                    fieldName,
                                    DynamicHelpers.GetPythonType(node).Name);
                            }
                            continue;
                        }

                        if (child is null
                            && !AstNodeInitializer.IsOptionalField(
                                node,
                                fieldName)
                            && !AllowsNullField(node, fieldName)) {
                            throw PythonOps.ValueError(
                                "field '{0}' is required for {1}",
                                fieldName,
                                DynamicHelpers.GetPythonType(node).Name);
                        }
                        ValidateIdentifierField(
                            node,
                            fieldName,
                            child);

                        if (child is IEnumerable sequence
                            && child is not string
                            && !AllowsNullItems(node, fieldName)) {
                            foreach (object? item in sequence) {
                                if (item is null) {
                                    throw PythonOps.ValueError(
                                        "None disallowed");
                                }
                                Visit(item, context, visiting);
                            }
                        } else {
                            Visit(child, context, visiting);
                        }
                    }
                } finally {
                    visiting.Remove(node);
                }
            }
        }

        private static void ValidateNode(
            CodeContext context,
            _ast.AST node) {
            if (node.IsAbstractType) {
                throw PythonOps.TypeError(
                    "compile() expected a valid AST, but got {0}()",
                    DynamicHelpers.GetPythonType(node).Name);
            }

            switch (node) {
                case _ast.Module module:
                    break;
                case _ast.Interactive interactive:
                    break;
                case _ast.Expression expression:
                    CheckLoad(context, expression.body);
                    break;
                case _ast.AsyncFunctionDef asyncFunction:
                    ValidateFunction(context, asyncFunction);
                    break;
                case _ast.FunctionDef function:
                    ValidateFunction(context, function);
                    break;
                case _ast.ClassDef classDef:
                    RequireBody(classDef.body, "ClassDef");
                    RequireLoadItems(context, classDef.bases);
                    RequireLoadItems(
                        context,
                        classDef.decorator_list);
                    ValidateKeywords(context, classDef.keywords);
                    break;
                case _ast.Return statement:
                    if (statement.value is not null) {
                        CheckLoad(context, statement.value);
                    }
                    break;
                case _ast.Delete statement:
                    RequireItems(statement.targets, "Delete");
                    CheckTargets(context, statement.targets, Context.Del);
                    break;
                case _ast.Assign statement:
                    RequireItems(statement.targets, "Assign");
                    CheckTargets(context, statement.targets, Context.Store);
                    CheckLoad(context, statement.value);
                    break;
                case _ast.AugAssign statement:
                    CheckTarget(context, statement.target, Context.Store);
                    CheckLoad(context, statement.value);
                    break;
                case _ast.AnnAssign statement:
                    CheckTarget(context, statement.target, Context.Store);
                    CheckLoad(context, statement.annotation);
                    if (statement.value is not null) {
                        CheckLoad(context, statement.value);
                    }
                    break;
                case _ast.For statement:
                    ValidateFor(
                        context,
                        statement.target,
                        statement.iter,
                        statement.body);
                    break;
                case _ast.AsyncFor statement:
                    ValidateFor(
                        context,
                        statement.target,
                        statement.iter,
                        statement.body);
                    break;
                case _ast.While statement:
                    CheckLoad(context, statement.test);
                    RequireBody(statement.body, "While");
                    break;
                case _ast.If statement:
                    CheckLoad(context, statement.test);
                    RequireBody(statement.body, "If");
                    break;
                case _ast.With statement:
                    ValidateWith(
                        context,
                        statement.items,
                        statement.body,
                        "With");
                    break;
                case _ast.AsyncWith statement:
                    ValidateWith(
                        context,
                        statement.items,
                        statement.body,
                        "AsyncWith");
                    break;
                case _ast.Raise statement:
                    if (statement.exc is null && statement.cause is not null) {
                        throw PythonOps.ValueError(
                            "Raise with cause but no exception");
                    }
                    if (statement.exc is not null) {
                        CheckLoad(context, statement.exc);
                    }
                    if (statement.cause is not null) {
                        CheckLoad(context, statement.cause);
                    }
                    break;
                case _ast.TryStar statement:
                    ValidateTry(
                        context,
                        statement.body,
                        statement.handlers,
                        statement.orelse,
                        statement.finalbody,
                        "TryStar");
                    break;
                case _ast.Try statement:
                    ValidateTry(
                        context,
                        statement.body,
                        statement.handlers,
                        statement.orelse,
                        statement.finalbody,
                        "Try");
                    break;
                case _ast.Assert statement:
                    CheckLoad(context, statement.test);
                    if (statement.msg is not null) {
                        CheckLoad(context, statement.msg);
                    }
                    break;
                case _ast.Import statement:
                    RequireItems(statement.names, "Import");
                    break;
                case _ast.ImportFrom statement:
                    if (statement.level is < 0) {
                        throw PythonOps.ValueError(
                            "Negative ImportFrom level");
                    }
                    RequireItems(statement.names, "ImportFrom");
                    break;
                case _ast.Global statement:
                    RequireItems(statement.names, "Global");
                    break;
                case _ast.Nonlocal statement:
                    RequireItems(statement.names, "Nonlocal");
                    break;
                case _ast.Expr statement:
                    CheckLoad(context, statement.value);
                    break;
                case _ast.Match statement:
                    CheckLoad(context, statement.subject);
                    RequireItems(statement.cases, "Match");
                    foreach (object? matchCaseObject in statement.cases) {
                        if (matchCaseObject is _ast.match_case matchCase
                            && matchCase.pattern is _ast.MatchStar) {
                            throw PythonOps.ValueError(
                                "MatchStar is only valid in a sequence pattern");
                        }
                    }
                    break;
                case _ast.BoolOp expression:
                    if (expression.values.Count < 2) {
                        throw PythonOps.ValueError(
                            "BoolOp with less than 2 values");
                    }
                    RequireLoadItems(context, expression.values);
                    break;
                case _ast.UnaryOp expression:
                    CheckLoad(context, expression.operand);
                    break;
                case _ast.BinOp expression:
                    CheckLoad(context, expression.left);
                    CheckLoad(context, expression.right);
                    break;
                case _ast.Lambda expression:
                    ValidateArguments(context, expression.args);
                    CheckLoad(context, expression.body);
                    break;
                case _ast.IfExp expression:
                    CheckLoad(context, expression.test);
                    CheckLoad(context, expression.body);
                    CheckLoad(context, expression.orelse);
                    break;
                case _ast.Dict expression:
                    ValidateDict(context, expression);
                    break;
                case _ast.Set expression:
                    RequireLoadItems(context, expression.elts);
                    break;
                case _ast.List expression:
                    ValidateSequence(
                        context,
                        expression.elts,
                        GetContext(context, expression));
                    break;
                case _ast.Tuple expression:
                    ValidateSequence(
                        context,
                        expression.elts,
                        GetContext(context, expression));
                    break;
                case _ast.ListComp expression:
                    ValidateComprehensions(
                        context,
                        expression.generators);
                    CheckLoad(context, expression.elt);
                    break;
                case _ast.SetComp expression:
                    ValidateComprehensions(
                        context,
                        expression.generators);
                    CheckLoad(context, expression.elt);
                    break;
                case _ast.DictComp expression:
                    ValidateComprehensions(
                        context,
                        expression.generators);
                    CheckLoad(context, expression.key);
                    CheckLoad(context, expression.value);
                    break;
                case _ast.GeneratorExp expression:
                    ValidateComprehensions(
                        context,
                        expression.generators);
                    CheckLoad(context, expression.elt);
                    break;
                case _ast.Await expression:
                    CheckLoad(context, expression.value);
                    break;
                case _ast.Yield expression:
                    if (expression.value is not null) {
                        CheckLoad(context, expression.value);
                    }
                    break;
                case _ast.YieldFrom expression:
                    if (expression.value is null) {
                        throw PythonOps.ValueError(
                            "field 'value' is required for YieldFrom");
                    }
                    CheckLoad(context, expression.value);
                    break;
                case _ast.Compare expression:
                    CheckLoad(context, expression.left);
                    if (expression.comparators.Count == 0) {
                        throw PythonOps.ValueError("no comparators");
                    }
                    if (expression.ops.Count
                        != expression.comparators.Count) {
                        throw PythonOps.ValueError(
                            "different number of comparators and operands");
                    }
                    RequireLoadItems(context, expression.comparators);
                    break;
                case _ast.Call expression:
                    CheckLoad(context, expression.func);
                    RequireLoadItems(context, expression.args);
                    ValidateKeywords(context, expression.keywords);
                    break;
                case _ast.Attribute expression:
                    CheckLoad(context, expression.value);
                    break;
                case _ast.Subscript expression:
                    CheckLoad(context, expression.value);
                    CheckLoad(context, expression.slice);
                    break;
                case _ast.Slice expression:
                    if (expression.lower is not null) {
                        CheckLoad(context, expression.lower);
                    }
                    if (expression.upper is not null) {
                        CheckLoad(context, expression.upper);
                    }
                    if (expression.step is not null) {
                        CheckLoad(context, expression.step);
                    }
                    break;
                case _ast.Starred expression:
                    Context starredContext = GetContext(context, expression);
                    CheckTarget(
                        context,
                        expression.value,
                        starredContext);
                    break;
                case _ast.Constant expression:
                    ValidateConstant(expression.value);
                    break;
                case _ast.comprehension comprehension:
                    CheckTarget(
                        context,
                        comprehension.target,
                        Context.Store);
                    CheckLoad(context, comprehension.iter);
                    RequireLoadItems(context, comprehension.ifs);
                    break;
                case _ast.keyword keyword:
                    CheckLoad(context, keyword.value);
                    break;
                case _ast.withitem item:
                    if (item.context_expr is null) {
                        throw PythonOps.ValueError(
                            "field 'context_expr' is required for withitem");
                    }
                    CheckLoad(context, item.context_expr);
                    if (item.optional_vars is not null) {
                        CheckTarget(
                            context,
                            item.optional_vars,
                            Context.Store);
                    }
                    break;
                case _ast.ExceptHandler handler:
                    RequireBody(handler.body, "ExceptHandler");
                    if (handler.type is not null) {
                        CheckLoad(context, handler.type);
                    }
                    break;
                case _ast.MatchValue pattern:
                    ValidateMatchValue(context, pattern);
                    break;
                case _ast.MatchSingleton pattern:
                    if (pattern.value is not null
                        && pattern.value is not bool) {
                        throw PythonOps.ValueError(
                            "MatchSingleton can only contain None, True or False");
                    }
                    break;
                case _ast.MatchSequence pattern:
                    RequireItems(pattern.patterns, "MatchSequence");
                    break;
                case _ast.MatchMapping pattern:
                    ValidateMatchMapping(context, pattern);
                    break;
                case _ast.MatchClass pattern:
                    ValidateMatchClass(context, pattern);
                    if (pattern.kwd_attrs.Count
                        != pattern.kwd_patterns.Count) {
                        throw PythonOps.ValueError(
                            "MatchClass has different numbers of attributes and patterns");
                    }
                    break;
                case _ast.MatchStar pattern:
                    ValidateCaptureName(pattern.name, "MatchStar");
                    break;
                case _ast.MatchAs pattern:
                    ValidateCaptureName(pattern.name, "MatchAs");
                    break;
                case _ast.MatchOr pattern:
                    if (pattern.patterns.Count < 2) {
                        throw PythonOps.ValueError(
                            "MatchOr requires at least 2 patterns");
                    }
                    break;
                case _ast.match_case matchCase:
                    RequireBody(matchCase.body, "match_case");
                    if (matchCase.guard is not null) {
                        CheckLoad(context, matchCase.guard);
                    }
                    break;
                case _ast.ArgType arg:
                    if (arg.annotation is not null) {
                        CheckLoad(context, arg.annotation as _ast.expr);
                    }
                    break;
            }
        }

        private static void ValidateFunction(
            CodeContext context,
            _ast.FunctionDef function) {
            RequireBody(function.body, "FunctionDef");
            ValidateArguments(context, function.args);
            RequireLoadItems(context, function.decorator_list);
            if (function.returns is not null) {
                CheckLoad(context, function.returns);
            }
        }

        private static void ValidateFunction(
            CodeContext context,
            _ast.AsyncFunctionDef function) {
            RequireBody(function.body, "AsyncFunctionDef");
            ValidateArguments(context, function.args);
            RequireLoadItems(context, function.decorator_list);
            if (function.returns is not null) {
                CheckLoad(context, function.returns);
            }
        }

        private static void ValidateArguments(
            CodeContext context,
            _ast.arguments arguments) {
            ValidateArguments(context, arguments.posonlyargs);
            ValidateArguments(context, arguments.args);
            ValidateArguments(context, arguments.kwonlyargs);
            if (arguments.vararg is not null) {
                ValidateArgument(context, arguments.vararg);
            }
            if (arguments.kwarg is not null) {
                ValidateArgument(context, arguments.kwarg);
            }
            if (arguments.defaults.Count
                > arguments.posonlyargs.Count + arguments.args.Count) {
                throw PythonOps.ValueError(
                    "more positional defaults than args");
            }
            if (arguments.kw_defaults.Count
                != arguments.kwonlyargs.Count) {
                throw PythonOps.ValueError(
                    "length of kwonlyargs is not the same as kw_defaults");
            }
            RequireLoadItems(context, arguments.defaults);
            foreach (object? value in arguments.kw_defaults) {
                if (value is not null) {
                    CheckLoad(context, value as _ast.expr);
                }
            }
        }

        private static void ValidateArguments(
            CodeContext context,
            IEnumerable<object?> arguments) {
            foreach (object? argument in arguments) {
                if (argument is not _ast.ArgType arg) {
                    throw PythonOps.ValueError("None disallowed");
                }
                ValidateArgument(context, arg);
            }
        }

        private static void ValidateArgument(
            CodeContext context,
            _ast.ArgType argument) {
            if (argument.annotation is not null) {
                CheckLoad(context, argument.annotation as _ast.expr);
            }
        }

        private static void ValidateFor(
            CodeContext context,
            _ast.expr target,
            _ast.expr iter,
            PythonList body) {
            CheckTarget(context, target, Context.Store);
            CheckLoad(context, iter);
            RequireBody(body, "For");
        }

        private static void ValidateWith(
            CodeContext context,
            PythonList items,
            PythonList body,
            string nodeName) {
            RequireItems(items, nodeName);
            RequireBody(body, nodeName);
        }

        private static void ValidateTry(
            CodeContext context,
            PythonList body,
            PythonList handlers,
            PythonList orelse,
            PythonList finalbody,
            string nodeName) {
            RequireBody(body, nodeName);
            if (handlers.Count == 0 && finalbody.Count == 0) {
                throw PythonOps.ValueError(
                    $"{nodeName} has neither except handlers nor finalbody");
            }
            if (handlers.Count == 0 && orelse.Count != 0) {
                throw PythonOps.ValueError(
                    $"{nodeName} has orelse but no except handlers");
            }
        }

        private static void ValidateDict(
            CodeContext context,
            _ast.Dict expression) {
            if (expression.keys.Count != expression.values.Count) {
                throw PythonOps.ValueError(
                    "Dict must have the same number of keys as values");
            }
            foreach (object? key in expression.keys) {
                if (key is not null) {
                    CheckLoad(context, key as _ast.expr);
                }
            }
            RequireLoadItems(context, expression.values);
        }

        private static void ValidateKeywords(
            CodeContext context,
            PythonList keywords) {
            foreach (object? value in keywords) {
                if (value is not _ast.keyword keyword) {
                    throw PythonOps.ValueError("None disallowed");
                }
                if (keyword.value is null) {
                    throw PythonOps.ValueError(
                        "field 'value' is required for keyword");
                }
                CheckLoad(context, keyword.value);
            }
        }

        private static void ValidateComprehensions(
            CodeContext context,
            PythonList generators) {
            if (generators.Count == 0) {
                throw PythonOps.ValueError(
                    "comprehension with no generators");
            }
            foreach (object? generator in generators) {
                if (generator is not _ast.comprehension comprehension) {
                    throw PythonOps.ValueError("None disallowed");
                }
                if (comprehension.target is null) {
                    throw PythonOps.ValueError(
                        "field 'target' is required for comprehension");
                }
                if (comprehension.iter is null) {
                    throw PythonOps.ValueError(
                        "field 'iter' is required for comprehension");
                }
                CheckTarget(
                    context,
                    comprehension.target,
                    Context.Store);
                CheckLoad(context, comprehension.iter);
                RequireLoadItems(context, comprehension.ifs);
            }
        }

        private static void ValidateSequence(
            CodeContext context,
            PythonList items,
            Context itemContext) {
            foreach (object? item in items) {
                if (item is not _ast.expr expression) {
                    throw PythonOps.ValueError("None disallowed");
                }
                CheckContext(context, expression, itemContext);
            }
        }

        private static void ValidateMatchValue(
            CodeContext context,
            _ast.MatchValue pattern) {
            if (pattern.value is _ast.Name name) {
                if (name.id is not "True"
                    and not "False"
                    and not "None") {
                    throw PythonOps.ValueError(
                        "MatchValue name must be True, False or None");
                }
            } else if (pattern.value is _ast.Attribute attribute) {
                _ast.expr value = attribute.value;
                while (value is _ast.Attribute nested) {
                    value = nested.value;
                }
                if (value is not _ast.Name) {
                    throw PythonOps.ValueError(
                        "MatchValue attribute must start with a name");
                }
            } else if (pattern.value is _ast.Constant constant) {
                if (!IsMatchValueConstant(constant.value)) {
                    throw PythonOps.ValueError(
                        "MatchValue constant is not allowed");
                }
            } else {
                throw PythonOps.ValueError(
                    "MatchValue expression is not allowed");
            }
            CheckLoad(context, pattern.value);
        }

        private static void ValidateMatchMapping(
            CodeContext context,
            _ast.MatchMapping pattern) {
            if (pattern.keys.Count != pattern.patterns.Count) {
                throw PythonOps.ValueError(
                    "MatchMapping has different numbers of keys and patterns");
            }
            foreach (object? key in pattern.keys) {
                if (key is not (_ast.Constant or _ast.Attribute)) {
                    throw PythonOps.ValueError(
                        "MatchMapping key is not allowed");
                }
                CheckLoad(context, key as _ast.expr);
            }
            if (pattern.rest is not null) {
                ValidateCaptureName(pattern.rest, "MatchMapping");
            }
        }

        private static void ValidateMatchClass(
            CodeContext context,
            _ast.MatchClass pattern) {
            _ast.expr value = pattern.cls;
            while (value is _ast.Attribute attribute) {
                CheckLoad(context, attribute.value);
                value = attribute.value;
            }
            if (value is not _ast.Name name
                || name.id is "True" or "False" or "None") {
                throw PythonOps.ValueError(
                    "MatchClass cls must be a dotted name");
            }
            CheckLoad(context, name);
            foreach (object? attributeName in pattern.kwd_attrs) {
                if (attributeName is not string identifier
                    || identifier is "True" or "False" or "None") {
                    throw PythonOps.ValueError(
                        "MatchClass keyword attribute is invalid");
                }
            }
            foreach (object? childPattern in pattern.patterns) {
                if (childPattern is _ast.MatchStar) {
                    throw PythonOps.ValueError(
                        "MatchClass cannot contain MatchStar");
                }
            }
            foreach (object? childPattern in pattern.kwd_patterns) {
                if (childPattern is _ast.MatchStar) {
                    throw PythonOps.ValueError(
                        "MatchClass cannot contain MatchStar");
                }
            }
        }

        private static void ValidateCaptureName(
            string? name,
            string nodeName) {
            if (name is "_") {
                throw PythonOps.ValueError(
                    $"{nodeName} capture cannot use '_'");
            }
            if (name is "True" or "False" or "None") {
                throw PythonOps.ValueError(
                    $"{nodeName} capture cannot use a constant name");
            }
        }

        private static void ValidateConstant(object? value) {
            if (value is null
                or string
                or Bytes
                or bool
                or int
                or BigInteger
                or double
                or float
                or Complex
                or IronPython.Runtime.Types.Ellipsis) {
                return;
            }

            if (value is PythonTuple tuple) {
                foreach (object? item in tuple) {
                    ValidateConstant(item);
                }
                return;
            }

            if (value is FrozenSetCollection frozenSet) {
                foreach (object? item in frozenSet) {
                    ValidateConstant(item);
                }
                return;
            }

            throw PythonOps.TypeError(
                "got an invalid type in Constant: {0}",
                PythonOps.GetPythonTypeName(value));
        }

        private static bool AllowsNullField(
            _ast.AST node,
            string fieldName)
            => fieldName == "value"
                && node is _ast.Constant or _ast.MatchSingleton;

        private static void ValidateIdentifierField(
            _ast.AST node,
            string fieldName,
            object? value) {
            if (!IsIdentifierField(fieldName)
                || node is _ast.TypeAlias && fieldName == "name"
                || node is _ast.Import or _ast.ImportFrom
                    && fieldName == "names"
                || value is null) {
                return;
            }

            if (value is string name) {
                ThrowIfConstantIdentifier(
                    NormalizeIdentifierName(name));
                return;
            }

            if (value is IEnumerable values) {
                foreach (object? item in values) {
                    ValidateIdentifierField(
                        node,
                        fieldName,
                        item);
                }
                return;
            }

            throw PythonOps.TypeError(
                "identifier must be of type str ({0}.{1}: {2})",
                node.GetType().Name,
                fieldName,
                value.GetType().FullName);
        }

        internal static object NormalizeIdentifierValue(
            string fieldName,
            object value) {
            if (IsIdentifierField(fieldName)
                && value is string name) {
                Dictionary<string, string>? cache =
                    _ast.IdentifierNormalizationCache;
                if (cache is not null
                    && cache.TryGetValue(name, out string? cached)) {
                    if (IsConstantIdentifierField(fieldName)) {
                        ThrowIfConstantIdentifier(cached);
                    }
                    return cached;
                }

                string normalizedName = NormalizeIdentifierName(name);
                if (IsConstantIdentifierField(fieldName)) {
                    ThrowIfConstantIdentifier(normalizedName);
                }
                string internedName = string.Intern(
                    normalizedName);
                if (cache is not null) {
                    cache[name] = internedName;
                }
                return internedName;
            }
            return value;
        }

        private static string NormalizeIdentifierName(string name) {
            foreach (char ch in name) {
                if (ch > 0x7f) {
                    return name.Normalize(
                        NormalizationForm.FormKC);
                }
            }
            return name;
        }

        private static void ThrowIfConstantIdentifier(
            string normalizedName) {
            if (normalizedName is "True" or "False" or "None") {
                throw PythonOps.ValueError(
                    "identifier field can't represent '{0}' constant",
                    normalizedName);
            }
        }

        internal static void NormalizeIdentifierField(
            _ast.AST node,
            string fieldName,
            object value) {
            if (value is string name
                && IsIdentifierField(fieldName)) {
                object normalized = NormalizeIdentifierValue(
                    fieldName,
                    name);
                if (!ReferenceEquals(value, normalized)) {
                    node.SetFieldValueDirect(
                        DefaultContext.Default,
                        fieldName,
                        normalized);
                }
            }
        }

        internal static void NormalizeIdentifierListItem(
            PythonList list,
            int index,
            string fieldName,
            string value) {
            if (IsIdentifierField(fieldName)) {
                object normalized = NormalizeIdentifierValue(
                    fieldName,
                    value);
                if (!ReferenceEquals(value, normalized)) {
                    list[index] = normalized;
                }
            }
        }

        private static bool IsMatchValueConstant(object? value)
            => value is not null
                && value is not bool
                && value is not PythonTuple
                && value is not IronPython.Runtime.Types.Ellipsis
                && (value is string
                    or Bytes
                    or int
                    or BigInteger
                    or double
                    or float
                    or Complex);

        private static void CheckTargets(
            CodeContext context,
            IEnumerable<object?> targets,
            Context expected) {
            foreach (object? target in targets) {
                CheckTarget(context, target as _ast.expr, expected);
            }
        }

        private static void CheckTarget(
            CodeContext context,
            _ast.expr? expression,
            Context expected) {
            CheckContext(context, expression, expected);
            if (expression is _ast.List list) {
                CheckTargets(context, list.elts, expected);
            } else if (expression is _ast.Tuple tuple) {
                CheckTargets(context, tuple.elts, expected);
            } else if (expression is _ast.Starred starred) {
                CheckTarget(context, starred.value, expected);
            }
        }

        private static void CheckLoad(
            CodeContext context,
            _ast.expr? expression)
            => CheckContext(context, expression, Context.Load);

        private static void CheckContext(
            CodeContext context,
            _ast.expr? expression,
            Context expected) {
            if (expression is null) {
                throw PythonOps.ValueError("None disallowed");
            }

            if (expression.IsAbstractType) {
                throw PythonOps.TypeError(
                    "compile() expected a valid AST, but got {0}()",
                    DynamicHelpers.GetPythonType(expression).Name);
            }

            if (!PythonOps.TryGetBoundAttr(
                context,
                expression,
                "ctx",
                out object? contextObject)) {
                if (expected == Context.Load) {
                    return;
                }
                throw PythonOps.ValueError(
                    $"expression which can't be assigned to in {expected} context");
            }

            bool valid = expected switch {
                Context.Load => contextObject is _ast.Load,
                Context.Store => contextObject is _ast.Store,
                Context.Del => contextObject is _ast.Del,
                _ => false,
            };
            if (!valid) {
                throw PythonOps.ValueError(
                    $"expression must have {expected} context");
            }
        }

        private static Context GetContext(
            CodeContext context,
            _ast.expr expression) {
            if (!PythonOps.TryGetBoundAttr(
                context,
                expression,
                "ctx",
                out object? value)) {
                return Context.Load;
            }
            return value switch {
                _ast.Store => Context.Store,
                _ast.Del => Context.Del,
                _ => Context.Load,
            };
        }

        private static void RequireLoadItems(
            CodeContext context,
            IEnumerable<object?> expressions) {
            foreach (object? expression in expressions) {
                CheckLoad(context, expression as _ast.expr);
            }
        }

        private static void RequireItems(
            ICollection items,
            string nodeName) {
            if (items.Count == 0) {
                throw PythonOps.ValueError(
                    $"empty {NodeFieldName(nodeName)} on {nodeName}");
            }
        }

        private static void RequireBody(
            ICollection body,
            string nodeName) {
            if (body.Count == 0) {
                throw PythonOps.ValueError(
                    $"empty body on {nodeName}");
            }
        }

        private static bool AllowsNullItems(
            _ast.AST node,
            string fieldName)
            => node is _ast.Dict && fieldName == "keys"
                || node is _ast.arguments
                    && fieldName == "kw_defaults";

        private static string NodeFieldName(string nodeName)
            => nodeName switch {
                "Delete" => "targets",
                "Assign" => "targets",
                "Import" or "ImportFrom" => "names",
                "Global" or "Nonlocal" => "names",
                "With" or "AsyncWith" => "items",
                "MatchSequence" => "patterns",
                _ => "body",
            };

        private enum Context {
            Load,
            Store,
            Del,
        }

        private sealed class ReferenceComparer : IEqualityComparer<object> {
            internal static readonly ReferenceComparer Instance = new();

            public new bool Equals(object? x, object? y)
                => ReferenceEquals(x, y);

            public int GetHashCode(object value)
                => System.Runtime.CompilerServices.RuntimeHelpers
                    .GetHashCode(value);
        }
    }
}
