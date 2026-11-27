// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;

using IronPython.Runtime.Operations;

using Microsoft.Scripting.Runtime;

namespace IronPython.Runtime.Types {
    [PythonType("UnionType")]
    public sealed class UnionType : ICodeFormattable {
        private UnionType(params object?[] arguments) {
            List<object?> flattened = new();
            foreach (object? argument in arguments) {
                object? normalized = argument ?? TypeCache.Null;
                if (normalized is UnionType union) {
                    flattened.AddRange(union.__args__.Cast<object?>());
                } else if (!flattened.Any(
                        item => PythonOps.EqualRetBool(item, normalized))) {
                    flattened.Add(normalized);
                }
            }
            __args__ = PythonTuple.MakeTuple(flattened.ToArray());
        }

        public PythonTuple __args__ { get; }

        public static UnionType MakeUnion(object? left, object? right) {
            return new UnionType(
                left ?? TypeCache.Null,
                right ?? TypeCache.Null);
        }

        public static UnionType _make_union([NotNone] PythonTuple arguments) {
            return new UnionType(arguments.ToArray());
        }

        public PythonTuple __reduce__(CodeContext context) {
            object left = __args__[0] ?? TypeCache.Null;
            for (int i = 1; i < __args__.Count - 1; i++) {
                left = MakeUnion(left, __args__[i]);
            }

            object operatorModule = Importer.ImportModule(
                context,
                context.GlobalDict,
                "operator",
                false,
                0) ?? throw new InvalidOperationException("Failed to import operator");
            return PythonTuple.MakeTuple(
                PythonOps.GetBoundAttr(
                    context,
                    operatorModule,
                    "or_"),
                PythonTuple.MakeTuple(left, __args__[__args__.Count - 1]));
        }

        public PythonTuple __reduce_ex__(CodeContext context, [NotNone] object protocol) {
            return __reduce__(context);
        }

        public UnionType __or__(object? other) {
            return MakeUnion(this, other);
        }

        public UnionType __ror__(object? other) {
            return MakeUnion(other, this);
        }

        public string __repr__(CodeContext context) {
            return string.Join(
                " | ",
                __args__.Select(argument => argument is PythonType argumentType
                    ? argumentType.Name
                    : PythonOps.Repr(context, argument)));
        }

        public override bool Equals(object? other) {
            return other is UnionType union
                && PythonOps.EqualRetBool(__args__, union.__args__);
        }

        public override int GetHashCode() {
            return __args__.GetHashCode();
        }
    }
}
