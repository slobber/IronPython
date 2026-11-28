// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections;
using System.Linq;

using IronPython.Runtime.Operations;
using IronPython.Runtime.Types;

using Microsoft.Scripting;
using Microsoft.Scripting.Runtime;

namespace IronPython.Runtime {

    [PythonType("map")]
    [Documentation(@"map(func, *iterables) -> map object

Make an iterator that computes the function using arguments from
each of the iterables.  Stops when the shortest iterable is exhausted.")]
    public class Map : IEnumerator {
        private readonly CodeContext _context;
        private readonly object? _func;
        private readonly IEnumerator? _enumerator;
        private readonly IEnumerator[] _enumerators;
        private bool _strict;

        public static Map __new__(
            CodeContext context,
            [NotNone] PythonType cls,
            [ParamDictionary] System.Collections.Generic.IDictionary<object, object> keywordArguments,
            object? func,
            [NotNone] params object[] iterables)
            => new Map(context, func, keywordArguments, iterables);

        public Map(
            CodeContext context,
            object? func,
            [ParamDictionary] System.Collections.Generic.IDictionary<object, object> keywordArguments,
            [NotNone] params object[] iterables) {
            if (iterables.Length == 0) {
                throw PythonOps.TypeError("map() must have at least two arguments.");
            }

            if (keywordArguments.TryGetValue("strict", out object? rawStrict)) {
                _strict = PythonOps.IsTrue(rawStrict);
            }
            foreach (object key in keywordArguments.Keys) {
                if (!Equals(key, "strict")) {
                    throw PythonOps.TypeError(
                        "map() got an unexpected keyword argument '{0}'",
                        key);
                }
            }

            _enumerators = new IEnumerator[iterables.Length];
            for (var i = 0; i < iterables.Length; i++) {
                var iter = iterables[i];
                if (!PythonOps.TryGetEnumerator(context, iter, out var enumerator)) {
                    throw PythonOps.TypeErrorForNotIterable(iter);
                }
                _enumerators[i] = enumerator;
            }

            // fast path for single iterable
            if (_enumerators.Length == 1) {
                _enumerator = _enumerators[0];
            }

            _context = context;
            _func = func;
        }

        [PythonHidden]
        public object? Current { get; private set; }

        [PythonHidden]
        public bool MoveNext() {
            if (_enumerator is null) {
                int stoppedAt = -1;
                for (int i = 0; i < _enumerators.Length; i++) {
                    if (!_enumerators[i].MoveNext()) {
                        stoppedAt = i;
                        break;
                    }
                }
                if (stoppedAt < 0) {
                    Current = PythonCalls.Call(_context, _func, _enumerators.Select(x => x.Current).ToArray());
                    return true;
                }
                if (_strict) ThrowLonger(stoppedAt);
            } else if (_enumerator.MoveNext()) {
                Current = PythonCalls.Call(_context, _func, _enumerator.Current);
                return true;
            } else if (_strict) {
                ThrowLonger(0);
            }
            Current = default;
            return false;
        }

        private void ThrowLonger(int shortest) {
            // Earlier enumerators have already produced the item for this
            // iteration; only later enumerators need an extra probe.
            if (shortest > 0) {
                ThrowLonger(0, shortest);
            }
            for (int i = shortest + 1; i < _enumerators.Length; i++) {
                if (_enumerators[i].MoveNext()) {
                    ThrowLonger(i, shortest);
                }
            }
        }

        private static void ThrowLonger(int longer, int shortest)
            => throw PythonOps.ValueError(
                "map() argument {0} is longer than argument {1}",
                longer + 1,
                shortest + 1);

        [PythonHidden]
        public void Reset() { throw new NotSupportedException(); }

        public PythonTuple __reduce__() {
            var args = new object?[_enumerators.Length + 1];
            args[0] = _func;
            Array.Copy(_enumerators, 0, args, 1, _enumerators.Length);
            return PythonTuple.MakeTuple(
                DynamicHelpers.GetPythonTypeFromType(typeof(Map)),
                PythonTuple.MakeTuple(args),
                _strict
            );
        }

        public void __setstate__(bool state) => _strict = state;
    }
}
