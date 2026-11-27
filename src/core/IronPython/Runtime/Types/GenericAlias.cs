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
        public GenericAlias(
            [NotNone] object origin,
            [NotNone] params object?[] arguments) {
            __origin__ = origin;
            __args__ = arguments.Length == 1 && arguments[0] is PythonTuple tuple
                ? tuple
                : PythonTuple.MakeTuple(arguments);
        }

        public GenericAlias(
            [NotNone] object origin,
            [NotNone] PythonTuple arguments,
            bool unpacked) {
            __origin__ = origin;
            __args__ = arguments;
            __unpacked__ = unpacked;
        }

        public object __origin__ { get; }

        public PythonTuple __args__ { get; }

        public PythonTuple __parameters__ => PythonTuple.EMPTY;

        public bool __unpacked__ { get; }

        public object __getitem__(
            CodeContext context,
            [NotNone] object instance,
            [NotNone] object item) {
            object getItem = PythonOps.GetBoundAttr(context, __origin__, "__getitem__");
            return PythonCalls.Call(context, getItem, instance, item)!;
        }

        public object __call__(
            CodeContext context,
            [NotNone] params object?[] args) {
            return PythonCalls.Call(context, __origin__, args)!;
        }

        public object __call__(
            CodeContext context,
            [ParamDictionary] IDictionary<object, object> keywordArgs,
            [NotNone] params object?[] args) {
            return PythonCalls.CallWithKeywordArgs(
                context,
                __origin__,
                args,
                keywordArgs)!;
        }

        [SpecialName]
        public object? GetCustomMember(
            CodeContext context,
            [NotNone] string name) {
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
            return PythonOps.TryGetBoundAttr(context, __origin__, name, out object? value)
                ? value
                : OperationFailed.Value;
        }

        public PythonTuple __mro_entries__([NotNone] object bases) {
            return PythonTuple.MakeTuple(__origin__);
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
    }
}
