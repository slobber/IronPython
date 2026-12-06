// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

using IronPython.Modules;
using IronPython.Runtime.Operations;

using Microsoft.Scripting;
using Microsoft.Scripting.Runtime;

namespace IronPython.Runtime {
    [PythonType("LazyImportMember")]
    public sealed class LazyImportMember {
        private readonly string _moduleName;
        private readonly string _memberName;
        private readonly int _level;
        private readonly PythonDictionary _globals;
        private readonly object _sync = new object();
        private object? _value;

        internal LazyImportMember(
            string moduleName,
            string memberName,
            int level,
            PythonDictionary globals) {
            _moduleName = moduleName;
            _memberName = memberName;
            _level = level;
            _globals = globals;
        }

        public object resolve(CodeContext context) => Load(context);

        public object __getattribute__(CodeContext context, [NotNone] string name) {
            if (name == "resolve") {
                return new LazyImportResolveMethod(this);
            }
            return PythonOps.GetBoundAttr(context, Load(context), name);
        }

        [SpecialName]
        public object GetCustomMember(CodeContext context, [NotNone] string name) {
            if (name == "resolve") {
                return new LazyImportResolveMethod(this);
            }
            return PythonOps.GetBoundAttr(context, Load(context), name);
        }

        public object __call__(
            CodeContext context,
            [NotNone] params object?[] args) {
            return PythonCalls.Call(context, Load(context), args)!;
        }

        public object __call__(
            CodeContext context,
            [ParamDictionary] IDictionary<object, object> keywordArguments,
            [NotNone] params object?[] args) {
            return PythonCalls.CallWithKeywordArgs(
                context,
                Load(context),
                args,
                keywordArguments)!;
        }

        public object __eq__(CodeContext context, object? other)
            => PythonOps.Equal(context, Load(context), other);

        public object __ne__(CodeContext context, object? other)
            => !PythonOps.IsTrue(PythonOps.Equal(context, Load(context), other));

        public string __repr__(CodeContext context) =>
            $"<lazy import {_moduleName}.{_memberName}>";

        private object Load(CodeContext context) {
            if (_value is not null) return _value;
            lock (_sync) {
                if (_value is null) {
                    object module = Importer.ImportWithGlobals(
                        context,
                        _moduleName,
                        PythonTuple.MakeTuple(_memberName),
                        _level,
                        _globals);
                    _value = PythonOps.ImportFrom(context, module, _memberName);
                    SysModule.UntrackLazyModule(
                        context,
                        _moduleName + "." + _memberName);
                }
                return _value!;
            }
        }
    }
}
