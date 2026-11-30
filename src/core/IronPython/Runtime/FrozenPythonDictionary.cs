// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Frozen;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

using IronPython.Runtime.Operations;
using IronPython.Runtime.Exceptions;
using IronPython.Runtime.Types;

using Microsoft.Scripting;
using Microsoft.Scripting.Runtime;
using Microsoft.Scripting.Utils;

namespace IronPython.Runtime {
    [PythonType("frozendict")]
    public class FrozenPythonDictionary :
        IDictionary<object, object>,
        IReadOnlyDictionary<object, object>,
        ICodeFormattable,
        IStructuralEquatable {
        [ThreadStatic]
        private static int _hashDepth;

        private readonly PythonDictionary _data;
        private readonly FrozenDictionary<object, object> _lookup;

        public FrozenPythonDictionary([NotNone] PythonDictionary data) {
            _data = data;
            _lookup = data.ToFrozenDictionary(
                item => item.Key,
                item => item.Value,
                (IEqualityComparer<object>)
                    DefaultContext.DefaultPythonContext.EqualityComparerNonGeneric);
        }

        public static FrozenPythonDictionary __new__(
            CodeContext context,
            [NotNone] PythonType cls) {
            var data = new PythonDictionary();
            return cls == TypeCache.FrozenDict
                ? new FrozenPythonDictionary(data)
                : (FrozenPythonDictionary)cls.CreateInstance(
                    context,
                    data);
        }

        public static FrozenPythonDictionary __new__(
            CodeContext context,
            [NotNone] PythonType cls,
            [ParamDictionary] IDictionary<object, object> keywordArguments) {
            var data = new PythonDictionary(
                context,
                keywordArguments);
            return cls == TypeCache.FrozenDict
                ? new FrozenPythonDictionary(data)
                : (FrozenPythonDictionary)cls.CreateInstance(
                    context,
                    data);
        }

        public static FrozenPythonDictionary __new__(
            CodeContext context,
            [NotNone] PythonType cls,
            [NotNone] object source) {
            if (source is FrozenPythonDictionary frozen
                && cls == TypeCache.FrozenDict
                && frozen.GetType() == typeof(FrozenPythonDictionary)) {
                return frozen;
            }
            var data = new PythonDictionary(context, source);
            return cls == TypeCache.FrozenDict
                ? new FrozenPythonDictionary(data)
                : (FrozenPythonDictionary)cls.CreateInstance(
                    context,
                    data);
        }

        public static FrozenPythonDictionary __new__(
            CodeContext context,
            [NotNone] PythonType cls,
            [NotNone] object source,
            [ParamDictionary] IDictionary<object, object> keywordArguments) {
            if (source is FrozenPythonDictionary frozen && keywordArguments.Count == 0) {
                return cls == TypeCache.FrozenDict
                    && frozen.GetType()
                        == typeof(FrozenPythonDictionary)
                    ? frozen
                    : (FrozenPythonDictionary)cls.CreateInstance(
                        context,
                        frozen._data);
            }
            var data = new PythonDictionary(context, source);
            data.update(context, keywordArguments);
            return cls == TypeCache.FrozenDict
                ? new FrozenPythonDictionary(data)
                : (FrozenPythonDictionary)cls.CreateInstance(
                    context,
                    data);
        }

        public int Count => _lookup.Count;

        public IEnumerable<object> Keys => _data.Keys;

        ICollection<object> IDictionary<object, object>.Keys => _data.Keys;

        ICollection<object> IDictionary<object, object>.Values => _data.Values;

        IEnumerable<object> IReadOnlyDictionary<object, object>.Keys => _data.Keys;

        IEnumerable<object> IReadOnlyDictionary<object, object>.Values => _data.Values;

        public IEnumerable<object> Values => _data.Values;

        object IDictionary<object, object>.this[object key] {
            get => _lookup[key];
            set => throw Immutable();
        }

        object IReadOnlyDictionary<object, object>.this[object key] => _lookup[key];

        public object __getitem__([NotNone] object key) {
            return GetValue(key);
        }

        public object? get([NotNone] object key) {
            return TryGetValue(key, out object? value) ? value : null;
        }

        public object? get([NotNone] object key, object? defaultValue) {
            return TryGetValue(key, out object? value) ? value : defaultValue;
        }

        public bool __contains__([NotNone] object key) {
            EnsureHashable(key);
            try {
                return _lookup.ContainsKey(key);
            } catch (TypeErrorException) {
                throw UnhashableKey(key);
            }
        }

        public int __len__() => Count;

        public object __iter__() => _data.__iter__();

        public DictionaryKeyView keys() => _data.keys();

        public DictionaryValueView values() => _data.values();

        public DictionaryItemView items() => _data.items();

        public FrozenPythonDictionary copy(CodeContext context) {
            return GetType() == typeof(FrozenPythonDictionary)
                ? this
                : new FrozenPythonDictionary(_data);
        }

        [ClassMethod]
        public static object fromkeys(
            CodeContext context,
            [NotNone] PythonType cls,
            [NotNone] object iterable,
            [Optional] object? value) {
            if (value is Missing) value = null;
            var data = new PythonDictionary();
            object created = PythonCalls.Call(
                context,
                cls)!;
            if (created is FrozenPythonDictionary initial) {
                foreach (KeyValuePair<object, object> item in initial._data) {
                    data[item.Key] = item.Value;
                }
            }
            IEnumerator enumerator = PythonOps.GetEnumerator(iterable);
            while (enumerator.MoveNext()) {
                data[enumerator.Current] = value;
            }
            return PythonCalls.Call(context, cls, data)!;
        }

        [return: MaybeNotImplemented]
        public object __eq__(CodeContext context, [NotNone] object other) {
            if (other is FrozenPythonDictionary frozen) other = frozen._data;
            if (other is PythonDictionary dictionary) {
                return PythonOps.IsOrEqualsRetBool(_data, dictionary);
            }
            return NotImplementedType.Value;
        }

        [return: MaybeNotImplemented]
        public object __ne__(CodeContext context, [NotNone] object other) {
            object result = __eq__(context, other);
            return ReferenceEquals(result, NotImplementedType.Value)
                ? result
                : !PythonOps.IsTrue(result);
        }

        [return: MaybeNotImplemented]
        public object __or__(CodeContext context, [NotNone] object other) {
            if (other is not IDictionary<object, object> mapping) {
                return NotImplementedType.Value;
            }
            if (mapping.Count == 0) {
                return this;
            }
            if (Count == 0
                && other is FrozenPythonDictionary frozen) {
                return frozen;
            }
            var result = new PythonDictionary(_data);
            result.update(context, mapping);
            return new FrozenPythonDictionary(result);
        }

        [return: MaybeNotImplemented]
        public object __ror__(CodeContext context, [NotNone] object other) {
            if (other is not IDictionary<object, object> mapping) {
                return NotImplementedType.Value;
            }
            if (Count == 0
                && other is FrozenPythonDictionary frozen) {
                return frozen;
            }
            var result = new PythonDictionary(context, mapping);
            result.update(context, this);
            return new FrozenPythonDictionary(result);
        }

        public string __repr__(CodeContext context) {
            string typeName = PythonOps.GetPythonTypeName(this);
            if (Count == 0) {
                return typeName + "()";
            }
            var builder = new StringBuilder(typeName + "({");
            bool first = true;
            foreach (KeyValuePair<object, object> item in _data) {
                if (!first) builder.Append(", ");
                first = false;
                builder.Append(PythonOps.Repr(context, item.Key));
                builder.Append(": ");
                builder.Append(PythonOps.Repr(context, item.Value));
            }
            builder.Append("})");
            return builder.ToString();
        }

        public int __hash__(CodeContext context) {
            if (_hashDepth >= context.LanguageContext.RecursionLimit) {
                throw PythonOps.RecursionError(
                    "while hashing a frozendict");
            }

            _hashDepth++;
            try {
                return ((IStructuralEquatable)this).GetHashCode(
                    context.LanguageContext.EqualityComparerNonGeneric);
            } finally {
                _hashDepth--;
            }
        }

        public PythonTuple __reduce__() {
            return PythonTuple.MakeTuple(
                DynamicHelpers.GetPythonType(this),
                PythonTuple.MakeTuple(_data));
        }

        public object __reduce_ex__(
            CodeContext context,
            int protocol) {
            if (protocol < 2) {
                throw PythonOps.TypeError(
                    "frozendict cannot be pickled with protocol 0 or 1");
            }
            object? state = null;
            if (PythonOps.TryGetBoundAttr(
                this,
                "__getstate__",
                out object? getState)) {
                state = PythonCalls.Call(context, getState);
            }
            if (this is IPythonObject pythonObject) {
                PythonDictionary? instanceDictionary =
                    UserTypeOps.GetDictionary(pythonObject);
                if (instanceDictionary is { Count: > 0 }) {
                    state = instanceDictionary;
                }
            }
            return PythonTuple.MakeTuple(
                DynamicHelpers.GetPythonType(this),
                PythonTuple.MakeTuple(_data),
                state);
        }

        bool IDictionary<object, object>.ContainsKey(object key) => _lookup.ContainsKey(key);

        void IDictionary<object, object>.Add(object key, object value) => throw Immutable();

        bool IDictionary<object, object>.Remove(object key) => throw Immutable();

        bool IDictionary<object, object>.TryGetValue(object key, out object value) {
            return _lookup.TryGetValue(key, out value!);
        }

        void ICollection<KeyValuePair<object, object>>.Add(
            KeyValuePair<object, object> item) => throw Immutable();

        void ICollection<KeyValuePair<object, object>>.Clear() => throw Immutable();

        bool ICollection<KeyValuePair<object, object>>.Contains(
            KeyValuePair<object, object> item) {
            return _lookup.TryGetValue(item.Key, out object? value)
                && PythonOps.IsOrEqualsRetBool(value, item.Value);
        }

        void ICollection<KeyValuePair<object, object>>.CopyTo(
            KeyValuePair<object, object>[] array,
            int arrayIndex) {
            _data.CopyTo(array, arrayIndex);
        }

        bool ICollection<KeyValuePair<object, object>>.IsReadOnly => true;

        bool ICollection<KeyValuePair<object, object>>.Remove(
            KeyValuePair<object, object> item) => throw Immutable();

        bool IReadOnlyDictionary<object, object>.ContainsKey(object key) {
            return _lookup.ContainsKey(key);
        }

        bool IReadOnlyDictionary<object, object>.TryGetValue(object key, out object value) {
            return _lookup.TryGetValue(key, out value!);
        }

        public IEnumerator<KeyValuePair<object, object>> GetEnumerator() {
            return _data.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator() => _data.Keys.GetEnumerator();

        bool IStructuralEquatable.Equals(object? other, IEqualityComparer comparer) {
            if (ReferenceEquals(this, other)) return true;
            if (other is FrozenPythonDictionary frozen) other = frozen._data;
            return ((IStructuralEquatable)_data).Equals(other, comparer);
        }

        int IStructuralEquatable.GetHashCode(IEqualityComparer comparer) {
            return ((IStructuralEquatable)_data).GetHashCode(comparer);
        }

        private static Exception Immutable() {
            return PythonOps.TypeError("'frozendict' object is immutable");
        }

        private object GetValue(object key) {
            EnsureHashable(key);
            try {
                return _lookup[key];
            } catch (TypeErrorException) {
                throw UnhashableKey(key);
            }
        }

        private bool TryGetValue(
            object key,
            out object? value) {
            EnsureHashable(key);
            try {
                return _lookup.TryGetValue(key, out value);
            } catch (TypeErrorException) {
                throw UnhashableKey(key);
            }
        }

        private static Exception UnhashableKey(object key) {
            string typeName = PythonOps.GetPythonTypeName(key);
            return PythonOps.TypeError(
                "cannot use '{0}' as a frozendict key (unhashable type: '{0}')",
                typeName);
        }

        private static void EnsureHashable(object key) {
            try {
                PythonOps.Hash(DefaultContext.Default, key);
            } catch (TypeErrorException) {
                throw UnhashableKey(key);
            }
        }
    }
}
