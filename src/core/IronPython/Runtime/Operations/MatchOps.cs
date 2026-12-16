// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;

using IronPython.Runtime.Exceptions;
using IronPython.Runtime.Types;

namespace IronPython.Runtime.Operations {
    /// <summary>
    /// Runtime protocol helpers used by structural pattern matching.
    /// </summary>
    internal static class MatchOps {
        private enum MatchProtocol {
            None,
            Mapping,
            Sequence
        }

        public static bool IsMapping(
            CodeContext context,
            object? subject) {
            return GetMatchProtocol(context, subject) == MatchProtocol.Mapping;
        }

        public static bool IsSingleton(object? subject, object? value) {
            if (ReferenceEquals(subject, value)) {
                return true;
            }
            return subject is bool subjectBool
                && value is bool valueBool
                && subjectBool == valueBool;
        }

        public static bool IsSequence(CodeContext context, object? subject) {
            if (subject is null
                or string
                or Bytes
                or ByteArray) {
                return false;
            }

            return GetMatchProtocol(context, subject) == MatchProtocol.Sequence;
        }

        private static MatchProtocol GetMatchProtocol(
            CodeContext context,
            object? subject) {
            if (subject is null
                or string
                or Bytes
                or ByteArray) {
                return MatchProtocol.None;
            }

            PythonType type = DynamicHelpers.GetPythonType(subject);
            foreach (PythonType baseType in type.ResolutionOrder) {
                // Resolve real ABCs in MRO order before a later concrete list/dict base.
                if (baseType.Name is "Mapping" or "Sequence") {
                    object abc = Importer.ImportModule(context, null, "_collections_abc", false, 0);
                    if (ReferenceEquals(baseType, PythonOps.GetBoundAttr(context, abc, baseType.Name))) {
                        return baseType.Name == "Mapping" ? MatchProtocol.Mapping : MatchProtocol.Sequence;
                    }
                }
                Type systemType = baseType.UnderlyingSystemType;
                if (systemType == typeof(PythonDictionary)
                    || systemType == typeof(FrozenPythonDictionary)
                    || systemType == typeof(MappingProxy)) {
                    return MatchProtocol.Mapping;
                }
                if (systemType == typeof(PythonList)
                    || systemType == typeof(PythonTuple)
                    || systemType == typeof(PythonRange)
                    || systemType == typeof(Array)
                    || systemType == typeof(MemoryView)) {
                    return MatchProtocol.Sequence;
                }
            }

            if (subject is IDictionary) {
                return MatchProtocol.Mapping;
            }
            if (IsAbcInstance(context, subject, "Mapping")) {
                return MatchProtocol.Mapping;
            }
            if (IsAbcInstance(context, subject, "Sequence")
                || IsAbcInstance(context, subject, "MutableSequence")) {
                return MatchProtocol.Sequence;
            }
            return MatchProtocol.None;
        }

        private static bool IsAbcInstance(
            CodeContext context,
            object? subject,
            string name) {
            object abc = Importer.ImportModule(
                context,
                null,
                "_collections_abc",
                false,
                0);
            object type = PythonOps.GetBoundAttr(context, abc, name);
            try {
                if (PythonOps.IsInstance(context, subject, type)) {
                    return true;
                }
                object builtins = Importer.ImportModule(
                    context,
                    null,
                    "builtins",
                    false,
                    0);
                object isinstance = PythonOps.GetBoundAttr(
                    context,
                    builtins,
                    "isinstance");
                return PythonCalls.Call(context, isinstance, subject, type) is true;
            } catch (TypeErrorException) {
                return false;
            }
        }

        public static bool IsInstance(
            CodeContext context,
            object? subject,
            object type) {
            try {
                if (PythonOps.IsInstance(context, subject, type)) {
                    return true;
                }
                object builtins = Importer.ImportModule(
                    context,
                    null,
                    "builtins",
                    false,
                    0);
                object isinstance = PythonOps.GetBoundAttr(
                    context,
                    builtins,
                    "isinstance");
                return PythonCalls.Call(context, isinstance, subject, type) is true;
            } catch (TypeErrorException e) when (
                e.Message.Contains(
                    "Protocols with non-method members",
                    StringComparison.Ordinal)) {
                object members = PythonOps.GetBoundAttr(
                    context,
                    type,
                    "__non_callable_proto_members__");
                foreach (object member in (IEnumerable)members) {
                    if (member is string name
                        && !PythonOps.HasAttr(context, subject, name)) {
                        return false;
                    }
                }
                return true;
            }
        }

        public static string[] GetClassArgs(
            CodeContext context,
            object cls,
            int positionalCount) {
            bool found = PythonOps.TryGetBoundAttr(
                context,
                cls,
                "__match_args__",
                out object? value);
            if (!found && cls is PythonType pythonType) {
                if (positionalCount == 1
                    && AcceptsSinglePositionalSelf(pythonType)) {
                    return new string[] { null! };
                }
                value = IronPython.Modules._ast.GetMatchArgs(
                    pythonType);
                found = value is not null;
            }
            if (!found) {
                if (positionalCount == 0) {
                    return System.Array.Empty<string>();
                }
                throw PythonOps.TypeError(
                    "{0}() accepts 0 positional sub-patterns ({1} given)",
                    PythonOps.GetPythonTypeName(cls),
                    positionalCount);
            }

            if (value is not PythonTuple matchArgs) {
                throw PythonOps.TypeError(
                    "{0}.__match_args__ must be a tuple (got {1})",
                    PythonOps.GetPythonTypeName(cls),
                    PythonOps.GetPythonTypeName(value));
            }
            if (matchArgs.Count < positionalCount) {
                throw PythonOps.TypeError(
                    "{0}() accepts at most {1} positional sub-patterns ({2} given)",
                    PythonOps.GetPythonTypeName(cls),
                    matchArgs.Count,
                    positionalCount);
            }

            string[] result = new string[positionalCount];
            for (int i = 0; i < positionalCount; i++) {
                if (matchArgs[i] is not string name) {
                    throw PythonOps.TypeError(
                        "__match_args__ elements must be strings (got {0})",
                        PythonOps.GetPythonTypeName(matchArgs[i]));
                }
                result[i] = name;
            }
            return result;
        }

        private static bool AcceptsSinglePositionalSelf(
            PythonType type) {
            return type.IsSystemType
                && type.Name is "bool"
                    or "bytearray"
                    or "bytes"
                    or "dict"
                    or "float"
                    or "frozendict"
                    or "frozenset"
                    or "int"
                    or "list"
                    or "set"
                    or "str"
                    or "tuple";
        }

        public static object GetClassAttribute(
            CodeContext context,
            object subject,
            string[] matchArgs,
            int index) {
            if (matchArgs[index] is null) {
                return subject;
            }
            return PythonOps.GetBoundAttr(context, subject, matchArgs[index]);
        }

        public static bool ValidateClassPattern(
            string[] matchArgs,
            string[] keywordNames) {
            HashSet<string> positionalNames = new(StringComparer.Ordinal);
            foreach (string name in matchArgs) {
                if (!positionalNames.Add(name)) {
                    throw PythonOps.TypeError(
                        "attribute name repeated in class pattern: {0}",
                        name);
                }
            }
            foreach (string name in keywordNames) {
                if (!positionalNames.Add(name)) {
                    throw PythonOps.TypeError(
                        "attribute name repeated in class pattern: {0}",
                        name);
                }
            }
            return true;
        }

        public static bool TryGetMappingItem(CodeContext context, object subject, object? key, out object? item) {
            if (PythonOps.TryGetBoundAttr(context, subject, "get", out object? get)) {
                // The default is visible to user code, so it must be fresh for each lookup.
                object missing = new();
                item = PythonCalls.Call(context, get, key, missing);
                return !ReferenceEquals(item, missing);
            }
            if (subject is IDictionary dictionary) {
                if (dictionary.Contains(key!)) {
                    item = dictionary[key!];
                    return true;
                }
                item = null;
                return false;
            }
            throw PythonOps.AttributeError("mapping has no attribute 'get'");
        }

        public static object GetSequenceStar(
            CodeContext context,
            object subject,
            int start,
            int stop) {
            PythonList result = new();
            for (int i = start; i < stop; i++) {
                result.AddNoLock(PythonOps.GetIndex(context, subject, i));
            }
            return result;
        }

        public static object GetSequenceRest(
            CodeContext context,
            object subject) {
            PythonList result = new();
            IEnumerator enumerator = PythonOps.GetEnumerator(context, subject);
            while (enumerator.MoveNext()) {
                result.AddNoLock(enumerator.Current);
            }
            return result;
        }

        public static bool ValidateMappingKeys(object?[] keys) {
            PythonDictionary seen = new();
            foreach (object? key in keys) {
                if (seen.Contains(key)) {
                    throw PythonOps.ValueError(
                        "mapping pattern checks duplicate key ({0})",
                        PythonOps.Repr(DefaultContext.Default, key));
                }
                seen.Add(key, null);
            }
            return true;
        }

        public static object GetMappingRest(
            CodeContext context,
            object subject,
            object?[] keys) {
            PythonDictionary result = new(context, subject);
            foreach (object? key in keys) {
                result.RemoveDirect(key);
            }
            return result;
        }
    }
}
