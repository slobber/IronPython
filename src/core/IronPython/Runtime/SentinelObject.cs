// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System.Collections.Generic;

using IronPython.Runtime.Operations;
using IronPython.Runtime.Types;

using Microsoft.Scripting;
using Microsoft.Scripting.Runtime;

using SpecialNameAttribute = System.Runtime.CompilerServices.SpecialNameAttribute;

namespace IronPython.Runtime {
    [PythonType("sentinel")]
    public sealed class SentinelObject : ICodeFormattable {
        private readonly object _name;
        private readonly string _nameText;
        private readonly string? _repr;
        private object? _module;
        private bool _moduleDeleted;

        private SentinelObject(object name, string nameText, object? module, string? repr) {
            _name = name;
            _nameText = nameText;
            _module = module;
            _repr = repr;
        }

        public object __name__ => _name;

        public object? __module__ {
            get {
                if (_moduleDeleted) {
                    throw PythonOps.AttributeError(
                        "'sentinel' object has no attribute '__module__'");
                }
                return _module;
            }
            set {
                _module = value;
                _moduleDeleted = false;
            }
        }

        public static SentinelObject __new__(
            CodeContext context,
            [NotNone] PythonType cls,
            [ParamDictionary] IDictionary<object, object> keywordArguments,
            [NotNone] params object[] args) {
            if (args.Length != 1) {
                throw PythonOps.TypeError(
                    "sentinel() takes exactly one positional argument");
            }
            if (!PythonOps.IsInstance(args[0], TypeCache.String)) {
                throw PythonOps.TypeError(
                    "sentinel() argument 'name' must be str");
            }
            object name = args[0]!;
            string? repr = null;
            if (keywordArguments.TryGetValue("repr", out object? rawRepr)) {
                if (rawRepr is not null) {
                    if (!PythonOps.IsInstance(rawRepr, TypeCache.String)) {
                        throw PythonOps.TypeError(
                            "sentinel() argument 'repr' must be str or None");
                    }
                    Converter.TryConvertToString(rawRepr, out repr);
                }
            }
            foreach (object key in keywordArguments.Keys) {
                if (!Equals(key, "repr")) {
                    throw PythonOps.TypeError(
                        "sentinel() got an unexpected keyword argument '{0}'",
                        key);
                }
            }
            Converter.TryConvertToString(name, out string? nameText);
            return Create(context, cls, name, nameText!, repr);
        }

        private static SentinelObject Create(
            CodeContext context,
            PythonType cls,
            object name,
            string nameText,
            string? repr) {
            if (cls != TypeCache.Sentinel) {
                throw PythonOps.TypeError("sentinel cannot be subclassed");
            }
            context.GlobalDict.TryGetValue("__name__", out object? module);
            return new SentinelObject(name, nameText, module, repr);
        }

        public SentinelObject __copy__() => this;

        public SentinelObject __deepcopy__([NotNone] object memo) => this;

        public object __or__(object? other)
            => UnionType.MakeUnion(this, other);

        public void __delattr__(CodeContext context, [NotNone] string name) {
            if (name == "__module__") {
                _module = null;
                _moduleDeleted = true;
                return;
            }
            throw PythonOps.AttributeError(
                "'sentinel' object has no attribute '{0}'",
                name);
        }

        [SpecialName, PropertyMethod]
        public void Delete__module__() => __delattr__(DefaultContext.Default, "__module__");

        public string __reduce__() => _nameText;

        public string __repr__(CodeContext context) => _repr ?? _nameText;
    }
}
