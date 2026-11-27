// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;

using IronPython.Runtime.Operations;

using Microsoft.Scripting;
using Microsoft.Scripting.Runtime;

using SpecialName = System.Runtime.CompilerServices.SpecialNameAttribute;

namespace IronPython.Runtime.Types {
    [PythonType("GenericAlias")]
    public class GenericAlias : ICodeFormattable {
        private readonly PythonDictionary _attributes = new();

        public GenericAlias(
            [NotNone] object origin,
            [NotNone] params object?[] arguments) {
            __origin__ = origin;
            __args__ = arguments.Length == 1 && arguments[0] is PythonTuple tuple
                ? tuple
                : PythonTuple.MakeTuple(arguments);
            while (__args__.Count == 1 && __args__[0] is PythonTuple nested) {
                __args__ = nested;
            }
        }

        public GenericAlias(
            [NotNone] object origin,
            [NotNone] PythonTuple arguments,
            bool unpacked) {
            __origin__ = origin;
            __args__ = arguments;
            while (__args__.Count == 1 && __args__[0] is PythonTuple nested) {
                __args__ = nested;
            }
            __unpacked__ = unpacked;
        }

        public object __origin__ { get; }

        public PythonTuple __args__ { get; }

        public PythonDictionary _typing_attrs__ => _attributes;

        public PythonTuple __parameters__ {
            get {
                List<object> parameters = new();
                foreach (object? argument in __args__) {
                    CollectTypeParameters(argument, parameters);
                }
                return PythonTuple.MakeTuple(parameters.ToArray());
            }
        }

        public bool __unpacked__ { get; }

        public object __getitem__(
            CodeContext context,
            [NotNone] object instance,
            [NotNone] object item) {
            object getItem = PythonOps.GetBoundAttr(context, __origin__, "__getitem__");
            return PythonCalls.Call(context, getItem, instance, item)!;
        }

        public object __getitem__(CodeContext context, [NotNone] object item) {
            List<object> parameters = new();
            foreach (object? argument in __args__) {
                CollectTypeParameters(argument, parameters);
            }
            if (parameters.Count == 0) {
                throw PythonOps.TypeError(
                    "{0} is not a generic class",
                    this);
            }

            List<object?> arguments = item is PythonTuple tuple
                ? tuple.Cast<object?>().ToList()
                : new List<object?> { item };
            List<object?> substituted = new();
            int argumentIndex = 0;

            for (int index = 0; index < __args__.Count; index++) {
                object? argument = __args__[index];
                if (IsTypeParameter(argument, "TypeVar")
                    || IsTypeParameter(argument, "ParamSpec")) {
                    if (argumentIndex >= arguments.Count) {
                        throw PythonOps.TypeError("Too few arguments for {0}", this);
                    }
                    substituted.Add(arguments[argumentIndex++]);
                } else if (IsUnpackedTypeVarTuple(context, argument)) {
                    int trailingFixed = 0;
                    for (int trailing = index + 1; trailing < __args__.Count; trailing++) {
                        if (IsTypeParameter(__args__[trailing], "TypeVar")
                            || IsTypeParameter(__args__[trailing], "ParamSpec")
                            || IsTypeParameter(__args__[trailing], "TypeVarTuple")) {
                            trailingFixed++;
                        }
                    }

                    int count = arguments.Count - argumentIndex - trailingFixed;
                    if (count < 0) {
                        throw PythonOps.TypeError("Too few arguments for {0}", this);
                    }
                    for (int i = 0; i < count; i++) {
                        substituted.Add(arguments[argumentIndex++]);
                    }
                } else {
                    substituted.Add(argument);
                }
            }

            if (argumentIndex != arguments.Count) {
                throw PythonOps.TypeError("Too many arguments for {0}", this);
            }

            return new GenericAlias(
                __origin__,
                PythonTuple.MakeTuple(substituted.ToArray()),
                false);
        }

        public object __call__(
            CodeContext context,
            [NotNone] params object?[] args) {
            object result = PythonCalls.Call(context, __origin__, args)!;
            SetOrigClass(context, result);
            return result;
        }

        public object __call__(
            CodeContext context,
            [ParamDictionary] IDictionary<object, object> keywordArgs,
            [NotNone] params object?[] args) {
            object result = PythonCalls.CallWithKeywordArgs(
                context,
                __origin__,
                args,
                keywordArgs)!;
            SetOrigClass(context, result);
            return result;
        }

        private void SetOrigClass(CodeContext context, object instance) {
            try {
                PythonOps.SetAttr(context, instance, "__orig_class__", this);
            } catch (Exception) {
                // Mirrors typing.GenericAlias: instances without writable attributes
                // are still valid construction targets.
            }
        }

        [SpecialName]
        public object? GetCustomMember(
            CodeContext context,
            [NotNone] string name) {
            if (_attributes.TryGetValue(name, out object? value)) {
                return value;
            }

            if (name is "__args__"
                or "__call__"
                or "__eq__"
                or "__getitem__"
                or "__hash__"
                or "__mro_entries__"
                or "__or__"
                or "__origin__"
                or "__parameters__"
                or "__repr__"
                or "__ror__"
                or "__unpacked__") {
                return OperationFailed.Value;
            }
            return PythonOps.TryGetBoundAttr(context, __origin__, name, out object? originValue)
                ? originValue
                : OperationFailed.Value;
        }

        [SpecialName]
        public void SetMember([NotNone] string name, object? value) {
            _attributes[name] = value;
        }

        [SpecialName]
        public void DeleteMember([NotNone] string name) {
            _attributes.__delitem__(name);
        }

        public PythonTuple __reduce__(CodeContext context) {
            object operatorModule = Importer.ImportModule(
                context,
                context.GlobalDict,
                "operator",
                false,
                0) ?? throw new InvalidOperationException("Failed to import operator");
            PythonTuple reduced = PythonTuple.MakeTuple(
                PythonOps.GetBoundAttr(context, operatorModule, "getitem"),
                PythonTuple.MakeTuple(__origin__, __args__));
            return _attributes.Count == 0
                ? reduced
                : PythonTuple.MakeTuple(reduced[0], reduced[1], _attributes);
        }

        public PythonTuple __reduce_ex__(CodeContext context, [NotNone] object protocol) {
            return __reduce__(context);
        }

        public PythonTuple __mro_entries__([NotNone] object bases) {
            return PythonTuple.MakeTuple(__origin__);
        }

        public bool __instancecheck__([NotNone] object instance) {
            throw PythonOps.TypeError(
                "Subscripted generics cannot be used with class and instance checks");
        }

        public bool __subclasscheck__([NotNone] object subclass) {
            throw PythonOps.TypeError(
                "Subscripted generics cannot be used with class and instance checks");
        }

        public UnionType __or__(object? other) {
            return UnionType.MakeUnion(this, other);
        }

        public UnionType __ror__(object? other) {
            return UnionType.MakeUnion(other, this);
        }

        public string __repr__(CodeContext context) {
            string origin = __origin__ is PythonType originType
                ? originType.Name
                : PythonOps.Repr(context, __origin__);
            string arguments = string.Join(
                ", ",
                __args__.Select(argument => argument is PythonType argumentType
                    ? argumentType.Name
                    : PythonOps.Repr(context, argument)));
            return $"{origin}[{arguments}]";
        }

        public override bool Equals(object? other) {
            return other is GenericAlias alias
                && PythonOps.EqualRetBool(__origin__, alias.__origin__)
                && PythonOps.EqualRetBool(__args__, alias.__args__);
        }

        public override int GetHashCode() {
            return HashCode.Combine(__origin__, __args__);
        }

        private static void CollectTypeParameters(object? value, List<object> parameters) {
            if (value is GenericAlias alias) {
                foreach (object? argument in alias.__args__) {
                    CollectTypeParameters(argument, parameters);
                }
                return;
            }

            if (value is null) {
                return;
            }

            PythonType valueType = DynamicHelpers.GetPythonType(value);
            string typeName = valueType.Name;
            if (IsTypeParameterName(typeName)) {
                if (!parameters.Any(item => ReferenceEquals(item, value)
                    || PythonOps.EqualRetBool(item, value))) {
                    parameters.Add(value);
                }
                return;
            }

            if (typeName.Contains("GenericAlias", StringComparison.Ordinal)
                && value is IPythonObject genericAliasObject
                && genericAliasObject.Dict is PythonDictionary genericAliasDictionary
                && genericAliasDictionary.TryGetValue("__args__", out object genericAliasArgs)
                && genericAliasArgs is PythonTuple genericAliasTuple) {
                foreach (object? parameter in genericAliasTuple) {
                    CollectTypeParameters(parameter, parameters);
                }
                return;
            }

            CodeContext slotContext = valueType.Context.SharedContext;
            if (typeName.Contains("GenericAlias", StringComparison.Ordinal)
                && PythonOps.TryGetBoundAttr(
                    slotContext,
                    value,
                    "__args__",
                    out object? boundArgs)
                && boundArgs is PythonTuple boundTuple) {
                foreach (object? parameter in boundTuple) {
                    CollectTypeParameters(parameter, parameters);
                }
                return;
            }

            if (valueType.TryResolveSlot(
                    slotContext,
                    "__parameters__",
                    out PythonTypeSlot parametersSlot)
                && parametersSlot.TryGetValue(
                    slotContext,
                    value,
                    valueType,
                    out object nestedParameters)
                && nestedParameters is PythonTuple nestedTuple
                && nestedTuple.Count > 0) {
                foreach (object? parameter in nestedTuple) {
                    CollectTypeParameters(parameter, parameters);
                }
                return;
            }

            if (value is IPythonObject pythonObject
                && pythonObject.Dict is PythonDictionary dictionary
                && dictionary.TryGetValue(
                    "__parameters__",
                    out object storedParameters)
                && storedParameters is PythonTuple storedTuple
                && storedTuple.Count > 0) {
                foreach (object? parameter in storedTuple) {
                    CollectTypeParameters(parameter, parameters);
                }
                return;
            }

            return;
        }

        private static bool IsTypeParameter(object? value, string typeName) {
            return value is not null
                && DynamicHelpers.GetPythonType(value).Name.EndsWith(
                    typeName,
                    StringComparison.Ordinal);
        }

        private static bool IsTypeParameterName(string typeName) {
            return typeName.EndsWith("TypeVar", StringComparison.Ordinal)
                || typeName.EndsWith("ParamSpec", StringComparison.Ordinal)
                || typeName.EndsWith("TypeVarTuple", StringComparison.Ordinal);
        }

        private static bool IsUnpackedTypeVarTuple(
            CodeContext context,
            object? value) {
            if (value is null) {
                return false;
            }
            if (IsTypeParameter(value, "TypeVarTuple")) {
                return false;
            }
            return PythonOps.TryGetBoundAttr(context, value, "__args__", out object? args)
                && args is PythonTuple tuple
                && tuple.Count == 1
                && IsTypeParameter(tuple[0], "TypeVarTuple");
        }
    }
}
