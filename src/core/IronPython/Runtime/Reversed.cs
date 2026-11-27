// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;

using IronPython.Runtime.Operations;
using IronPython.Runtime.Types;

namespace IronPython.Runtime {
    [PythonType("reversed")]
    public class ReversedEnumerator : IEnumerator<object?>, IEnumerable<object?> {
        private readonly int _savedIndex;
        private readonly CodeContext _context;
        private object? _obj;
        private object? _getItemMethod;
        private int _index;

        protected ReversedEnumerator(CodeContext context, int length, object obj, object getitem) {
            _context = context;
            _index = _savedIndex = length;
            _obj = obj;
            _getItemMethod = getitem;
        }

        protected ReversedEnumerator(int length, object obj, object getitem)
            : this(DefaultContext.Default, length, obj, getitem) {
        }

        public static object? __new__(CodeContext context, [NotNone] PythonType type, [NotNone] IReversible o) {
            return o.__reversed__();
        }

        public static object? __new__(CodeContext context, [NotNone] PythonType type, object? o) {
            if (PythonTypeOps.TryInvokeUnaryOperator(context, o, "__reversed__", out object? res))
                return res;

            if (o is PythonDictionary dictionary) {
                var keys = new PythonList();
                foreach (object key in dictionary.Keys) {
                    keys.AddNoLock(key);
                }
                return __new__(
                    context,
                    type,
                    keys);
            }

            object boundFunc;

            PythonTypeSlot getitem;
            PythonType pt = DynamicHelpers.GetPythonType(o);
            if (o is null
                || !pt.TryResolveSlot(context, "__getitem__", out getitem)
                || !getitem.TryGetValue(context, o, pt, out boundFunc)) {
                throw PythonOps.TypeError("argument to reversed() must be a sequence");
            }

            int length;
            if (!DynamicHelpers.GetPythonType(o).TryGetLength(context, o, out length)) {
                throw PythonOps.TypeError("object of type '{0}' has no len()", PythonOps.GetPythonTypeName(o));
            }

            if (type.UnderlyingSystemType == typeof(ReversedEnumerator)) {
                return new ReversedEnumerator(context, length, o, boundFunc);
            }

            return type.CreateInstance(context, length, getitem);
        }

        public int __length_hint__() {
            if (_obj is null) {
                return 0;
            }
            if (!DynamicHelpers.GetPythonType(_obj)
                .TryGetLength(_context, _obj, out int length)) {
                return _index;
            }
            return Math.Min(_index, length);
        }

        public ReversedEnumerator/*!*/ __iter__() => this;

        public PythonTuple __reduce__() {
            var reversed = DynamicHelpers.GetPythonType(this);
            if (_obj is null)
                return PythonTuple.MakeTuple(reversed, PythonTuple.MakeTuple(PythonTuple.EMPTY));
            return PythonTuple.MakeTuple(reversed, PythonTuple.MakeTuple(_obj), _index - 1);
        }

        public void __setstate__(int position) {
            if (_obj is null) return;
            if (position < 0) position = 0;
            else if (position > _savedIndex) position = _savedIndex;
            _index = position + 1;
        }

        #region IEnumerable<object?> implementation

        [PythonHidden]
        public IEnumerator GetEnumerator() => this;

        IEnumerator<object?> IEnumerable<object?>.GetEnumerator() => this;

        #endregion

        #region IEnumerator<object?> implementation

        [PythonHidden]
        public object? Current { get; private set; }

        [PythonHidden]
        public bool MoveNext() {
            if (_index > 0) {
                _index--;
                Current = PythonCalls.Call(_getItemMethod, _index);
                return true;
            } else {
                _obj = null;
                _getItemMethod = null;
                Current = null;
                return false;
            }
        }

        void IEnumerator.Reset() => throw new NotSupportedException();

        [PythonHidden]
        public void Dispose() { }

        #endregion
    }
}
