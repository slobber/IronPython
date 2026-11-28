// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections;
using System.Numerics;
using System.Reflection;

using Microsoft.Scripting.Generation;
using Microsoft.Scripting.Runtime;
using Microsoft.Scripting.Utils;

using IronPython.Runtime;
using IronPython.Runtime.Operations;
using IronPython.Runtime.Types;

[assembly: PythonModule("_bisect", typeof(IronPython.Modules.PythonBisectModule))]

namespace IronPython.Modules {

    public class PythonBisectModule {
        public const string __doc__ = @"Bisection algorithms.

This module provides support for maintaining a list in sorted order without
having to sort the list after each insertion. For long lists of items with
expensive comparison operations, this can be an improvement over the more
common approach.
";

        #region Private Implementation Details

        private static BigInteger InternalBisectLeft(
            CodeContext/*!*/ context,
            PythonList list,
            object? item,
            BigInteger lo,
            BigInteger hi,
            object? key) {
            BigInteger mid;
            object? litem;

            if (lo < 0) {
                throw PythonOps.ValueError("lo must be non-negative");
            }

            if (hi == -1) {
                hi = list.Count;
            }
            IComparer comparer = context.LanguageContext.GetLtComparer(
                key is null ? GetComparisonType(list) : typeof(object));
            while (lo < hi) {
                mid = (lo + hi) / 2;
                litem = GetKey(context, key, list[mid]);
                if (comparer.Compare(litem, item) < 0)
                    lo = mid + 1;
                else
                    hi = mid;
            }
            return lo;
        }

        private static BigInteger InternalBisectLeft(
            CodeContext/*!*/ context,
            object? list,
            object? item,
            BigInteger lo,
            BigInteger hi,
            object? key) {
            BigInteger mid;
            object litem;

            if (lo < 0) {
                throw PythonOps.ValueError("lo must be non-negative");
            }

            if (hi == -1) {
                hi = PythonOps.Length(list, out int intLength, out BigInteger bigLength)
                    ? intLength
                    : bigLength;
            }

            IComparer comparer = context.LanguageContext.GetLtComparer(
                key is null ? GetComparisonType(context, list) : typeof(object));
            while (lo < hi) {
                mid = (lo + hi) / 2;
                litem = GetKey(
                    context,
                    key,
                    PythonOps.GetIndex(context, list, mid))!;
                if (comparer.Compare(litem, item) < 0)
                    lo = mid + 1;
                else
                    hi = mid;
            }
            return lo;
        }

        private static BigInteger InternalBisectRight(
            CodeContext/*!*/ context,
            PythonList list,
            object? item,
            BigInteger lo,
            BigInteger hi,
            object? key) {
            object? litem;
            BigInteger mid;

            if (lo < 0) {
                throw PythonOps.ValueError("lo must be non-negative");
            }

            if (hi == -1) {
                hi = list.Count;
            }
            IComparer comparer = context.LanguageContext.GetLtComparer(
                key is null ? GetComparisonType(list) : typeof(object));
            while (lo < hi) {
                mid = (lo + hi) / 2;
                litem = GetKey(context, key, list[mid]);
                if (comparer.Compare(item, litem) < 0)
                    hi = mid;
                else
                    lo = mid + 1;
            }
            return lo;
        }

        private static BigInteger InternalBisectRight(
            CodeContext/*!*/ context,
            object list,
            object? item,
            BigInteger lo,
            BigInteger hi,
            object? key) {
            object litem;
            BigInteger mid;

            if (lo < 0) {
                throw PythonOps.ValueError("lo must be non-negative");
            }

            if (hi == -1) {
                hi = PythonOps.Length(list, out int intLength, out BigInteger bigLength)
                    ? intLength
                    : bigLength;
            }

            IComparer comparer = context.LanguageContext.GetLtComparer(
                key is null ? GetComparisonType(context, list) : typeof(object));
            while (lo < hi) {
                mid = (lo + hi) / 2;
                litem = GetKey(
                    context,
                    key,
                    PythonOps.GetIndex(context, list, mid))!;
                if (comparer.Compare(item, litem) < 0)
                    hi = mid;
                else
                    lo = mid + 1;
            }
            return lo;
        }

        private static Type GetComparisonType(CodeContext/*!*/ context, object? a) {
            bool hasItems = PythonOps.Length(a, out int length, out BigInteger bigLength)
                ? length > 0
                : bigLength > 0;
            if (hasItems) {
                // use the 1st index to determine the type - we're assuming lists are
                // homogeneous
                return CompilerHelpers.GetType(PythonOps.GetIndex(context, a, 0));
            }
            return typeof(object);
        }

        private static Type GetComparisonType(PythonList a) {
            if (a.Count > 0) {
                // use the 1st index to determine the type - we're assuming lists are
                // homogeneous
                return CompilerHelpers.GetType(a[0]);
            }
            return typeof(object);
        }

        private static object? GetKey(CodeContext context, object? key, object? value)
            => key is null ? value : PythonCalls.Call(context, key, value);

        private static BigInteger GetBisectIndex(object? value, int defaultValue)
            => value is null ? defaultValue : Converter.ConvertToBigInteger(PythonOps.Index(value));

        #endregion Private Implementation Details

        #region Public API Surface

        [PythonHidden]
        [Documentation(@"bisect_right(a, x[, lo[, hi]]) -> index

Return the index where to insert item x in list a, assuming a is sorted.

The return value i is such that all e in a[:i] have e <= x, and all e in
a[i:] have e > x.  So if x already appears in the list, i points just
beyond the rightmost x already there

Optional args lo (default 0) and hi (default len(a)) bound the
slice of a to be searched.
")]
        public static object BisectRight(
            CodeContext/*!*/ context,
            object a,
            object x,
            object? lo = null,
            object? hi = null,
            object? key = null) {
            BigInteger loIndex = GetBisectIndex(lo, 0);
            BigInteger hiIndex = GetBisectIndex(hi, -1);
            if (a is PythonList l && l.GetType() == typeof(PythonList)) {
                return InternalBisectRight(context, l, x, loIndex, hiIndex, key);
            }

            return InternalBisectRight(context, a, x, loIndex, hiIndex, key);
        }

        public static object bisect_right = BuiltinFunction.MakeFunction(
            nameof(bisect_right),
            ArrayUtils.ConvertAll(typeof(PythonBisectModule).GetMember(nameof(BisectRight)), x => (MethodBase)x),
            typeof(PythonBisectModule)
        );

        public static object bisect = bisect_right;

        [Documentation(@"bisect_left(a, x[, lo[, hi]]) -> index

Return the index where to insert item x in list a, assuming a is sorted.

The return value i is such that all e in a[:i] have e < x, and all e in
a[i:] have e >= x.  So if x already appears in the list, i points just
before the leftmost x already there.

Optional args lo (default 0) and hi (default len(a)) bound the
slice of a to be searched.
")]
        public static object bisect_left(
            CodeContext/*!*/ context,
            object? a,
            object? x,
            object? lo = null,
            object? hi = null,
            object? key = null) {
            BigInteger loIndex = GetBisectIndex(lo, 0);
            BigInteger hiIndex = GetBisectIndex(hi, -1);
            if (a is PythonList l && l.GetType() == typeof(PythonList)) {
                return InternalBisectLeft(context, l, x, loIndex, hiIndex, key);
            }

            return InternalBisectLeft(context, a, x, loIndex, hiIndex, key);
        }

        [PythonHidden]
        [Documentation(@"insort_right(a, x[, lo[, hi]])

Insert item x in list a, and keep it sorted assuming a is sorted.

If x is already in a, insert it to the right of the rightmost x.

Optional args lo (default 0) and hi (default len(a)) bound the
slice of a to be searched.
")]
        public static void InsortRight(
            CodeContext/*!*/ context,
            object a,
            object x,
            object? lo = null,
            object? hi = null,
            object? key = null) {
            BigInteger loIndex = GetBisectIndex(lo, 0);
            BigInteger hiIndex = GetBisectIndex(hi, -1);
            object? keyedX = GetKey(context, key, x);
            if (a is PythonList l && l.GetType() == typeof(PythonList)) {
                BigInteger index = InternalBisectRight(context, l, keyedX, loIndex, hiIndex, key);
                if (!index.AsInt32(out int intIndex)) {
                    throw PythonOps.OverflowError("cannot fit 'int' into an index-sized integer");
                }
                l.Insert(intIndex, x);
                return;
            }

            PythonOps.Invoke(
                context,
                a,
                "insert",
                InternalBisectRight(context, a, keyedX, loIndex, hiIndex, key),
                x);
        }

        public static object insort_right = BuiltinFunction.MakeFunction(
            nameof(insort_right),
            ArrayUtils.ConvertAll(typeof(PythonBisectModule).GetMember(nameof(InsortRight)), x => (MethodBase)x),
            typeof(PythonBisectModule)
        );

        public static object insort = insort_right;

        [Documentation(@"insort_left(a, x[, lo[, hi]])

Insert item x in list a, and keep it sorted assuming a is sorted.

If x is already in a, insert it to the left of the leftmost x.

Optional args lo (default 0) and hi (default len(a)) bound the
slice of a to be searched.
")]
        public static void insort_left(
            CodeContext/*!*/ context,
            object? a,
            object? x,
            object? lo = null,
            object? hi = null,
            object? key = null) {
            BigInteger loIndex = GetBisectIndex(lo, 0);
            BigInteger hiIndex = GetBisectIndex(hi, -1);
            object? keyedX = GetKey(context, key, x);
            if (a is PythonList l && l.GetType() == typeof(PythonList)) {
                BigInteger index = InternalBisectLeft(context, l, keyedX, loIndex, hiIndex, key);
                if (!index.AsInt32(out int intIndex)) {
                    throw PythonOps.OverflowError("cannot fit 'int' into an index-sized integer");
                }
                l.Insert(intIndex, x);
                return;
            }

            PythonOps.Invoke(
                context,
                a,
                "insert",
                InternalBisectLeft(context, a, keyedX, loIndex, hiIndex, key),
                x);
        }

        #endregion Public API Surface
    }
}
