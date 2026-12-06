// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;

using IronPython.Runtime.Exceptions;
using IronPython.Runtime.Types;

using Microsoft.Scripting.Runtime;

namespace IronPython.Runtime.Operations {
    public static partial class PythonOps {
        public static object MakeTypeParameter(
            CodeContext context,
            string kind,
            string name,
            bool hasBound,
            object? bound,
            bool hasConstraints,
            string? constraintsSource,
            bool hasDefault,
            object? defaultValue) {
            object typeParameters = Importer.ImportModule(
                context,
                null,
                "_typing",
                false,
                0);
            object constructor = GetBoundAttr(context, typeParameters, kind);
            List<object?> arguments = [name];
            List<string> keywordNames = [];
            if (hasBound) {
                keywordNames.Add("bound");
                arguments.Add(bound);
            }
            if (hasConstraints) {
                object builtins = Importer.ImportModule(
                    context,
                    null,
                    "builtins",
                    false,
                    0);
                object constraints = PythonCalls.Call(
                    context,
                    GetBoundAttr(context, builtins, "eval"),
                    constraintsSource!,
                    context.GlobalDict,
                    context.Dict)!;
                foreach (object? constraint in (PythonTuple)constraints) {
                    arguments.Add(constraint);
                }
            }
            if (hasDefault) {
                keywordNames.Add("default");
                arguments.Add(defaultValue);
            }
            if (kind is "TypeVar" or "ParamSpec") {
                keywordNames.Add("infer_variance");
                arguments.Add(true);
            }
            return PythonCalls.CallWithKeywordArgs(
                context,
                constructor,
                arguments.ToArray(),
                keywordNames.ToArray())!;
        }

        public static object MakeTypeAlias(
            CodeContext context,
            string name,
            string qualname,
            string source,
            object[] typeParameters) {
            return new TypeAliasObject(
                name,
                string.IsNullOrEmpty(qualname) ? name : qualname,
                context.ModuleName,
                thunk: null,
                PythonTuple.MakeTuple(typeParameters),
                context,
                source,
                useSource: true,
                includeClassScope: true,
                cacheValue: false,
                evaluateThunk: false);
        }

        public static object SetFunctionTypeParameters(
            CodeContext context,
            object function,
            PythonTuple typeParameters) {
            SetAttr(context, function, "__type_params__", typeParameters);
            return function;
        }

        public static PythonTuple SaveName(
            CodeContext context,
            string name) {
            return context.TryLookupName(name, out object? value)
                ? PythonTuple.MakeTuple(true, value)
                : PythonTuple.MakeTuple(false, null);
        }

        public static void RestoreName(
            CodeContext context,
            string name,
            PythonTuple state) {
            if (state[0] is true) {
                SetName(context, name, state[1]!);
            } else {
                context.TryRemoveVariable(name);
            }
        }

        public static void RemoveNameIfSame(
            CodeContext context,
            string name,
            object value) {
            if (context.TryLookupName(name, out object? current)
                && ReferenceEquals(current, value)) {
                RemoveName(context, name);
            }
        }

        public static void AddAnnotation(
            CodeContext context,
            string name,
            object annotation) {
            if (!context.Dict.TryGetValue(
                    "__annotations__",
                    out object annotations)
                || annotations is null) {
                annotations = new PythonDictionary();
                context.Dict["__annotations__"] = annotations;
            }
            if (annotations is not PythonDictionary annotationDictionary) {
                throw TypeError(
                    "__annotations__ must be set to a dict object");
            }
            annotationDictionary[name] = annotation;
        }

        public static object MakeDeferredAnnotation(string source)
            => new DeferredAnnotation(source);

        public static object EnsureExceptionGroup(
            CodeContext context,
            [NotNone] object exception) {
            if (exception is PythonExceptions._BaseExceptionGroup) {
                return exception;
            }
            PythonType groupType = IsInstance(
                context,
                exception,
                PythonExceptions.Exception)
                    ? PythonExceptions.ExceptionGroup
                    : PythonExceptions.BaseExceptionGroup;
            return PythonExceptions._BaseExceptionGroup.__new__(
                context,
                groupType,
                string.Empty,
                PythonTuple.MakeTuple(exception));
        }

        public static object?[] SplitExceptionGroup(
            CodeContext context,
            object? group,
            [NotNone] object condition) {
            if (group is null) {
                return [null, null];
            }
            PythonTuple split =
                ((PythonExceptions._BaseExceptionGroup)group).split(
                    context,
                    condition);
            return [split[0], split[1]];
        }

        public static object? ExceptionGroupPart(
            [NotNone] object?[] parts,
            int index)
            => parts[index];

        public static Exception GetExceptionForRethrow(
            [NotNone] object exception) {
            return exception switch {
                PythonExceptions.BaseException pythonException =>
                    pythonException.GetClrException(),
                Exception clrException =>
                    ExceptionHelpers.UpdateForRethrow(clrException),
                _ => throw TypeError(
                    "except* can only re-raise exceptions, not {0}",
                    GetPythonTypeName(exception))
            };
        }

        internal static object? GetCurrentExceptionObject() {
            HandledException? handled = GetCurrentHandledException();
            return handled is null
                ? null
                : PythonExceptions.ToPython(handled.Exception);
        }

        public static object? MakeClass(
            FunctionCode funcCode,
            Func<CodeContext, CodeContext> body,
            CodeContext parentContext,
            string name,
            PythonTuple bases,
            PythonDictionary? keywords,
            string selfNames) {
            Func<CodeContext, PythonTuple, CodeContext>? classBody = body is null
                ? null
                : (context, _) => body(context);
            return MakeClass(
                funcCode,
                classBody!,
                parentContext,
                name,
                bases,
                keywords,
                selfNames,
                typeParameters: null);
        }

        public static object MakeFunction(
            CodeContext context,
            FunctionCode funcInfo,
            object modName,
            object[] defaults,
            PythonDictionary kwdefaults,
            PythonDictionary annotations) {
            AnnotationFunction annotate =
                CreateAnnotationFunctionForEagerAnnotations(context, annotations);
            return MakeFunction(
                context,
                funcInfo,
                modName,
                defaults,
                kwdefaults,
                annotations!,
                annotate);
        }

        public static object MakeFunctionDebug(
            CodeContext context,
            FunctionCode funcInfo,
            object modName,
            object[] defaults,
            PythonDictionary kwdefaults,
            PythonDictionary annotations,
            Delegate target) {
            return MakeFunctionDebug(
                context,
                funcInfo,
                modName,
                defaults,
                kwdefaults,
                annotations,
                target,
                annotate: null);
        }

        private static AnnotationFunction CreateAnnotationFunctionForEagerAnnotations(
            CodeContext context,
            PythonDictionary? annotations) {
            if (annotations is null) {
                return new AnnotationFunction(context, [], []);
            }
            var names = new List<string>(annotations.Count);
            var sources = new List<string>(annotations.Count);
            var evaluators = new List<Func<object?>>(annotations.Count);
            foreach (KeyValuePair<object, object> annotation in annotations) {
                string name = Converter.ConvertToString(annotation.Key);
                names.Add(name);
                sources.Add(name);
                object? value = annotation.Value;
                evaluators.Add(() => value);
            }
            return new AnnotationFunction(
                context,
                new PythonDictionary(),
                names.ToArray(),
                sources.ToArray(),
                evaluators.ToArray());
        }
    }
}
