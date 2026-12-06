// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

using IronPython.Runtime;
using IronPython.Runtime.Exceptions;
using IronPython.Runtime.Operations;
using IronPython.Runtime.Types;

namespace IronPython.Modules {
    internal static partial class AstNodeInitializer {
        private static readonly Dictionary<string, HashSet<string>> OptionalFields =
            new(StringComparer.Ordinal) {
                ["FunctionDef"] = Set("returns", "type_comment"),
                ["AsyncFunctionDef"] = Set("returns", "type_comment"),
                ["Return"] = Set("value"),
                ["Assign"] = Set("type_comment"),
                ["AnnAssign"] = Set("value"),
                ["For"] = Set("type_comment"),
                ["AsyncFor"] = Set("type_comment"),
                ["With"] = Set("type_comment"),
                ["AsyncWith"] = Set("type_comment"),
                ["Raise"] = Set("exc", "cause"),
                ["Assert"] = Set("msg"),
                ["Import"] = Set("is_lazy"),
                ["ImportFrom"] = Set("module", "level", "is_lazy"),
                ["Dict"] = Set("keys"),
                ["DictComp"] = Set("value"),
                ["Yield"] = Set("value"),
                ["FormattedValue"] = Set("format_spec"),
                ["Interpolation"] = Set("format_spec"),
                ["Constant"] = Set("kind"),
                ["Slice"] = Set("lower", "upper", "step"),
                ["ExceptHandler"] = Set("type", "name"),
                ["arguments"] = Set("vararg", "kwarg"),
                ["arg"] = Set("annotation", "type_comment"),
                ["keyword"] = Set("arg"),
                ["alias"] = Set("asname"),
                ["withitem"] = Set("optional_vars"),
                ["match_case"] = Set("guard"),
                ["MatchMapping"] = Set("rest"),
                ["MatchStar"] = Set("name"),
                ["MatchAs"] = Set("pattern", "name"),
                ["TypeVar"] = Set("bound", "default_value"),
                ["ParamSpec"] = Set("default_value"),
                ["TypeVarTuple"] = Set("default_value"),
            };

        private static readonly HashSet<string> SequenceFields =
            Set(
                "args",
                "argtypes",
                "bases",
                "body",
                "cases",
                "comparators",
                "decorator_list",
                "defaults",
                "dims",
                "elts",
                "finalbody",
                "generators",
                "handlers",
                "ifs",
                "items",
                "keys",
                "keywords",
                "kw_defaults",
                "kwd_attrs",
                "kwd_patterns",
                "kwonlyargs",
                "names",
                "ops",
                "orelse",
                "patterns",
                "posonlyargs",
                "targets",
                "type_ignores",
                "type_params",
                "values");

        private static readonly PythonType ListType =
            DynamicHelpers.GetPythonTypeFromType(typeof(PythonList));

        private static readonly PythonType ObjectType =
            DynamicHelpers.GetPythonTypeFromType(typeof(object));

        private static readonly PythonType ExprType =
            DynamicHelpers.GetPythonTypeFromType(typeof(_ast.expr));

        private static readonly ConcurrentDictionary<Type, PythonDictionary>
            BuiltinFieldTypes = new();

        private static readonly ConcurrentDictionary<
            Type,
            (PythonTuple Fields, PythonTuple Attributes)> BuiltinMetadata = new();

        internal static void RegisterMetadata(
            Type type,
            PythonTuple fields,
            PythonTuple attributes) {
            BuiltinMetadata[type] = (fields, attributes);
        }

        internal static bool IsOptionalField(
            _ast.AST node,
            string fieldName) {
            string typeName = DynamicHelpers
                .GetPythonType(node)
                .Name;
            return OptionalFields.TryGetValue(
                    typeName,
                    out HashSet<string>? fields)
                && fields.Contains(fieldName);
        }

        internal static bool IsSequenceField(string fieldName)
            => SequenceFields.Contains(fieldName);

        private static bool TryGetInheritedMetadata(
            Type type,
            out (PythonTuple Fields, PythonTuple Attributes) metadata) {
            for (Type? current = type; current is not null; current = current.BaseType) {
                if (BuiltinMetadata.TryGetValue(current, out metadata)) {
                    return true;
                }
            }

            metadata = default;
            return false;
        }

        internal static PythonTuple GetFields(
            Type type,
            PythonTuple fallback)
            => TryGetInheritedMetadata(type, out var metadata)
                ? metadata.Fields
                : fallback;

        internal static PythonTuple GetAttributes(
            Type type,
            PythonTuple fallback)
            => TryGetInheritedMetadata(type, out var metadata)
                ? metadata.Attributes
                : fallback;

        internal static PythonDictionary GetFieldTypes(_ast.AST node) {
            PythonType nodeType = DynamicHelpers.GetPythonType(node);
            if (IsUserDefinedNode(nodeType)
                && PythonOps.TryGetBoundAttr(
                    DefaultContext.Default,
                    nodeType,
                    "_field_types",
                    out object? fieldTypes)
                && fieldTypes is PythonDictionary declaredTypes) {
                return declaredTypes;
            }

            return BuiltinFieldTypes.GetOrAdd(
                nodeType.UnderlyingSystemType,
                _ => CreateFieldTypes(nodeType, node._fields));
        }

        internal static PythonDictionary CreateFieldTypes(
            PythonType nodeType,
            IEnumerable<object?> fields) {
            PythonDictionary result = new();
            string typeName = PythonType.Get__name__(nodeType);
            OptionalFields.TryGetValue(
                typeName,
                out HashSet<string>? optionalFields);

            foreach (object? field in fields) {
                if (field is not string fieldName) {
                    continue;
                }

                Type? propertyType = nodeType.UnderlyingSystemType
                    .GetProperty(fieldName)
                    ?.PropertyType;
                if (propertyType is not null
                    && typeof(PythonList).IsAssignableFrom(propertyType)) {
                    result[fieldName] = new GenericAlias(
                        ListType,
                        GetElementType(fieldName));
                } else {
                    PythonType valueType = GetValueType(
                        propertyType,
                        fieldName);
                    result[fieldName] = optionalFields?.Contains(fieldName) == true
                        ? UnionType.MakeUnion(valueType, TypeCache.Null)
                        : valueType;
                }
            }

            return result;
        }

        internal static void Initialize(
            CodeContext context,
            _ast.AST node,
            object?[] positionalArgs,
            IDictionary<object, object> keywordArgs) {
            PythonType nodeType = DynamicHelpers.GetPythonType(node);
            if (PythonType.IsAstFieldsDeleted(
                nodeType.UnderlyingSystemType)) {
                throw PythonOps.AttributeError(
                    "type object '{0}' has no attribute '_fields'",
                    GetTypeName(nodeType));
            }
            List<object?> fields;
            List<object?> attributes;
            if (BuiltinMetadata.TryGetValue(
                nodeType.UnderlyingSystemType,
                out var metadata)) {
                fields = metadata.Fields.Cast<object?>().ToList();
                attributes = metadata.Attributes.Cast<object?>().ToList();
            } else if (PythonOps.TryGetBoundAttr(
                context,
                node,
                "_fields",
                out _)) {
                fields = GetItems(context, node, "_fields");
                attributes = GetItems(context, node, "_attributes");
            } else if (TryGetInheritedMetadata(
                nodeType.UnderlyingSystemType,
                out metadata)) {
                fields = metadata.Fields.Cast<object?>().ToList();
                attributes = metadata.Attributes.Cast<object?>().ToList();
            } else {
                throw PythonOps.AttributeError(
                    "type object '{0}' has no attribute '_fields'",
                    GetTypeName(nodeType));
            }

            if (positionalArgs.Length > fields.Count) {
                throw PythonOps.TypeError(
                    "{0} constructor takes at most {1} positional argument{2}",
                    GetTypeName(nodeType),
                    fields.Count,
                    fields.Count == 1 ? string.Empty : "s");
            }

            HashSet<object> remaining = new(SequenceComparer.Instance);
            foreach (object? field in fields) {
                if (field is not null) {
                    remaining.Add(field);
                }
            }

            for (int i = 0; i < positionalArgs.Length; i++) {
                object fieldName = fields[i]!;
                SetAttr(context, node, fieldName, positionalArgs[i]);
                remaining.Remove(fieldName);
            }

            foreach (KeyValuePair<object, object> item in keywordArgs) {
                object key = item.Key;
                bool isField = Contains(context, fields, key);
                if (isField) {
                    if (!remaining.Remove(key)) {
                        throw PythonOps.TypeError(
                            "{0} got multiple values for argument {1}",
                            GetTypeName(nodeType),
                            PythonOps.Repr(context, key));
                    }
                } else if (!Contains(context, attributes, key)
                    && !(key is string locationName
                        && node.IsLocationAttribute(locationName))) {
                    if (key is not string) {
                        PythonOps.Warn(
                            context,
                            PythonExceptions.DeprecationWarning,
                            "{0}.__init__ got an unexpected keyword argument {1}",
                            GetTypeName(nodeType),
                            PythonOps.Repr(context, key));
                    }
                    throw PythonOps.TypeError(
                        "{0}.__init__ got an unexpected keyword argument {1}",
                        GetTypeName(nodeType),
                        PythonOps.Repr(context, key));
                }

                SetAttr(context, node, key, item.Value);
            }

            if (remaining.Count == 0) {
                return;
            }

            if (IsUserDefinedNode(nodeType)) {
                InitializeUserDefinedFields(
                    context,
                    node,
                    nodeType,
                    fields,
                    remaining);
                return;
            }

            InitializeBuiltinFields(
                context,
                node,
                nodeType,
                fields,
                remaining);
        }

        private static void InitializeUserDefinedFields(
            CodeContext context,
            _ast.AST node,
            PythonType nodeType,
            IReadOnlyList<object?> fields,
            HashSet<object> remaining) {
            if (!PythonOps.TryGetBoundAttr(
                context,
                nodeType,
                "_field_types",
                out object? fieldTypesObject)
                || fieldTypesObject is not IDictionary fieldTypes) {
                return;
            }

            List<object> missing = new();
            foreach (object? field in fields) {
                if (field is null || !remaining.Contains(field)) {
                    continue;
                }

                if (!TryGetDictionaryValue(fieldTypes, field, out object? fieldType)) {
                    throw PythonOps.TypeError(
                        "Field {0} is missing from {1}._field_types",
                        PythonOps.Repr(context, field),
                        GetTypeName(nodeType));
                }

                InitializeFieldDefault(
                    context,
                    node,
                    field,
                    fieldType,
                    missing);
            }

            ThrowForMissingFields(context, nodeType, fields, missing);
        }

        private static void InitializeBuiltinFields(
            CodeContext context,
            _ast.AST node,
            PythonType nodeType,
            IReadOnlyList<object?> fields,
            HashSet<object> remaining) {
            string typeName = PythonType.Get__name__(nodeType);
            OptionalFields.TryGetValue(
                typeName,
                out HashSet<string>? optionalFields);

            List<object> missing = new();
            foreach (object? field in fields) {
                if (field is not string fieldName
                    || !remaining.Contains(fieldName)) {
                    continue;
                }

                if (optionalFields?.Contains(fieldName) == true) {
                    SetAttr(context, node, fieldName, null);
                    continue;
                }

                Type? fieldType = nodeType.UnderlyingSystemType
                    .GetProperty(fieldName)
                    ?.PropertyType;
                if (fieldType is not null
                    && typeof(PythonList).IsAssignableFrom(fieldType)) {
                    SetAttr(context, node, fieldName, new PythonList());
                } else if (fieldType == typeof(_ast.expr_context)) {
                    SetAttr(context, node, fieldName, _ast.Load.Instance);
                } else {
                    missing.Add(fieldName);
                }
            }

            ThrowForMissingFields(context, nodeType, fields, missing);
        }

        private static void InitializeFieldDefault(
            CodeContext context,
            _ast.AST node,
            object field,
            object? fieldType,
            ICollection<object> missing) {
            if (fieldType?.GetType() == typeof(UnionType)) {
                SetAttr(context, node, field, null);
                return;
            }

            if (fieldType is GenericAlias alias
                && alias.__origin__
                    == DynamicHelpers.GetPythonTypeFromType(typeof(PythonList))) {
                SetAttr(context, node, field, new PythonList());
                return;
            }

            if (fieldType == DynamicHelpers.GetPythonTypeFromType(
                typeof(_ast.expr_context))) {
                SetAttr(context, node, field, _ast.Load.Instance);
                return;
            }

            missing.Add(field);
        }

        private static void ThrowForMissingFields(
            CodeContext context,
            PythonType nodeType,
            IReadOnlyList<object?> fields,
            IReadOnlyCollection<object> missing) {
            if (missing.Count == 0) {
                return;
            }

            string names = FormatMissingFields(fields, missing);
            throw PythonOps.TypeError(
                "{0}.__init__ missing {1} required positional argument{2}: {3}",
                GetTypeName(nodeType),
                missing.Count,
                missing.Count == 1 ? string.Empty : "s",
                names);
        }

        private static string FormatMissingFields(
            IReadOnlyList<object?> fields,
            IReadOnlyCollection<object> missing) {
            List<string> names = new();
            foreach (object? field in fields) {
                if (field is not null && missing.Contains(field)) {
                    names.Add($"'{field}'");
                }
            }

            return names.Count switch {
                1 => names[0],
                2 => $"{names[0]} and {names[1]}",
                _ => string.Join(", ", names.Take(names.Count - 1))
                    + $", and {names[^1]}",
            };
        }

        private static string GetTypeName(PythonType type) {
            string name = PythonType.Get__name__(type);
            if (type.UnderlyingSystemType.Namespace
                == typeof(_ast.AST).Namespace) {
                return $"ast.{name}";
            }

            if (PythonOps.TryGetBoundAttr(
                DefaultContext.Default,
                type,
                "__module__",
                out object? moduleName)
                && moduleName is string module
                && module.Length > 0) {
                return $"{module}.{name}";
            }

            return name;
        }

        private static bool IsUserDefinedNode(PythonType type)
            => type.UnderlyingSystemType.Namespace
                != typeof(_ast.AST).Namespace;

        private static PythonType GetValueType(
            Type? propertyType,
            string fieldName) {
            if (propertyType == typeof(string)) {
                return TypeCache.String;
            }
            if (propertyType == typeof(int)) {
                return TypeCache.BigInteger;
            }
            if (propertyType == typeof(double)) {
                return TypeCache.Double;
            }
            if (propertyType == typeof(bool)) {
                return TypeCache.Boolean;
            }
            if (propertyType == typeof(object)
                && fieldName == "annotation") {
                return ExprType;
            }
            if (propertyType is null || propertyType == typeof(object)) {
                return TypeCache.Object;
            }
            return DynamicHelpers.GetPythonTypeFromType(propertyType);
        }

        private static PythonType GetElementType(string fieldName) {
            if (fieldName is "posonlyargs"
                or "args"
                or "kwonlyargs") {
                return DynamicHelpers.GetPythonTypeFromType(
                    typeof(_ast.ArgType));
            }
            if (fieldName is "kw_defaults"
                or "defaults") {
                return ExprType;
            }
            if (fieldName == "body"
                || fieldName == "orelse"
                || fieldName == "finalbody"
                || fieldName == "handlers") {
                return DynamicHelpers.GetPythonTypeFromType(typeof(_ast.stmt));
            }
            if (fieldName is "keys"
                or "patterns"
                or "elts"
                or "values"
                or "decorator_list"
                or "bases"
                or "type_params"
                or "ifs"
                or "generators") {
                return ExprType;
            }
            return ObjectType;
        }

        private static List<object?> GetItems(
            CodeContext context,
            _ast.AST node,
            string name) {
            if (!PythonOps.TryGetBoundAttr(
                context,
                node,
                name,
                out object? value)
                || value is null) {
                return new List<object?>();
            }

            return value is IEnumerable enumerable
                ? enumerable.Cast<object?>().ToList()
                : new List<object?>();
        }

        private static bool Contains(
            CodeContext context,
            IEnumerable<object?> values,
            object key)
            => values.Any(
                value => value is not null
                    && PythonOps.EqualRetBool(context, value, key));

        private static void SetAttr(
            CodeContext context,
            object instance,
            object name,
            object? value) {
            if (name is not string stringName) {
                throw PythonOps.TypeError(
                    "attribute name must be string, not {0}",
                    PythonOps.GetPythonTypeName(name));
            }
            ((_ast.AST)instance).SetConstructorAttribute(
                context,
                stringName,
                value);
        }

        private static bool TryGetDictionaryValue(
            IDictionary dictionary,
            object key,
            out object? value) {
            if (dictionary.Contains(key)) {
                value = dictionary[key];
                return true;
            }

            foreach (DictionaryEntry item in dictionary) {
                if (PythonOps.EqualRetBool(item.Key, key)) {
                    value = item.Value;
                    return true;
                }
            }

            value = null;
            return false;
        }

        private static HashSet<string> Set(params string[] names)
            => new(names, StringComparer.Ordinal);

        private sealed class SequenceComparer : IEqualityComparer<object> {
            internal static readonly SequenceComparer Instance = new();

            public new bool Equals(object? x, object? y)
                => PythonOps.EqualRetBool(x, y);

            public int GetHashCode(object value)
                => value is string
                    ? value.GetHashCode()
                    : 0;
        }

    }
}
