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
        public static bool IsSequence(CodeContext context, object? subject) {
            if (subject is null
                or string
                or Bytes
                or ByteArray) {
                return false;
            }

            if (subject is PythonList
                or PythonTuple
                or PythonRange
                or Array) {
                return true;
            }

            if (PythonOps.IsMappingType(context, subject)) {
                return false;
            }

            PythonType type = DynamicHelpers.GetPythonType(subject);
            foreach (PythonType baseType in type.ResolutionOrder) {
                if (baseType.Name is "Sequence" or "MutableSequence") {
                    return true;
                }
            }
            return false;
        }

        public static bool IsInstance(
            CodeContext context,
            object? subject,
            object type) {
            return PythonOps.IsInstance(context, subject, type);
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
            if ((!found || value is not PythonTuple)
                && cls is PythonType pythonType) {
                value = IronPython.Modules._ast.GetMatchArgs(
                    pythonType);
                found = value is not null;
            }
            if (!found) {
                if (positionalCount == 0) {
                    return System.Array.Empty<string>();
                }
                if (positionalCount == 1) {
                    return new string[] { null! };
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
            if (matchArgs.Count == 0 && positionalCount == 1) {
                return new string[] { null! };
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
            if (keywordNames.Length == 0) {
                return true;
            }

            HashSet<string> positionalNames = new(matchArgs, StringComparer.Ordinal);
            foreach (string name in keywordNames) {
                if (positionalNames.Contains(name)) {
                    throw PythonOps.TypeError(
                        "attribute name repeated in class pattern: {0}",
                        name);
                }
            }
            return true;
        }

        public static bool MappingContains(
            CodeContext context,
            object subject,
            object? key) {
            if (PythonOps.TryGetBoundAttr(context, subject, "__contains__", out object? contains)) {
                return PythonOps.IsTrue(PythonCalls.Call(context, contains, key));
            }

            try {
                PythonOps.GetIndex(context, subject, key);
                return true;
            } catch (Exception exception) when (
                exception is KeyNotFoundException
                || PythonOps.IsInstance(exception, PythonExceptions.LookupError)) {
                return false;
            }
        }

        public static object GetSequenceStar(
            CodeContext context,
            object subject,
            int start,
            int stop) {
            object part = PythonOps.GetIndex(
                context,
                subject,
                PythonOps.MakeSlice(start, stop, null!));
            PythonList result = new();
            IEnumerator enumerator = PythonOps.GetEnumerator(context, part);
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
