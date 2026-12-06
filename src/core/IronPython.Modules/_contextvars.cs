// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;

using IronPython.Runtime;
using IronPython.Runtime.Exceptions;
using IronPython.Runtime.Operations;
using IronPython.Runtime.Types;

using Microsoft.Scripting;
using Microsoft.Scripting.Runtime;

[assembly: PythonModule("_contextvars", typeof(IronPython.Modules.PythonContextVars))]
namespace IronPython.Modules {
    public static class PythonContextVars {
        internal static readonly object Missing = new object();

        private static readonly ConcurrentDictionary<PythonContext, AsyncLocal<ContextFrame?>> States =
            new ConcurrentDictionary<PythonContext, AsyncLocal<ContextFrame?>>();

        public static PythonType Context =>
            DynamicHelpers.GetPythonTypeFromType(typeof(IronPython.Modules.Context));

        public static PythonType ContextVar =>
            DynamicHelpers.GetPythonTypeFromType(typeof(IronPython.Modules.ContextVar));

        public static PythonType Token =>
            DynamicHelpers.GetPythonTypeFromType(typeof(IronPython.Modules.Token));

        internal static ContextFrame Current(PythonContext context) {
            AsyncLocal<ContextFrame?> state = States.GetOrAdd(
                context,
                _ => new AsyncLocal<ContextFrame?>());
            return state.Value ??= new ContextFrame();
        }

        internal static ContextFrame? ReplaceCurrent(
            PythonContext context,
            ContextFrame? frame) {
            AsyncLocal<ContextFrame?> state = States.GetOrAdd(
                context,
                _ => new AsyncLocal<ContextFrame?>());
            ContextFrame? previous = state.Value;
            state.Value = frame;
            return previous;
        }

        public static Context copy_context(CodeContext context) {
            return new Context(Current(context.LanguageContext).Snapshot().Values);
        }

        internal sealed class ContextFrame {
            public ContextFrame(Dictionary<ContextVar, object?>? values = null) {
                Values = values ?? new Dictionary<ContextVar, object?>(ReferenceEqualityComparer.Instance);
            }

            public Dictionary<ContextVar, object?> Values { get; }

            public ContextFrame Snapshot() {
                return new ContextFrame(
                    new Dictionary<ContextVar, object?>(
                        Values,
                        ReferenceEqualityComparer.Instance));
            }
        }
    }

    [PythonType("ContextVar")]
    public sealed class ContextVar {
        public ContextVar([NotNone] string name) : this(name, PythonContextVars.Missing) { }

        private ContextVar([NotNone] string name, object? @default) {
            Name = name;
            Default = @default;
        }

        public static ContextVar __new__(
            CodeContext context,
            [NotNone] PythonType cls,
            [ParamDictionary] IDictionary<object, object> keywordArguments,
            [NotNone] params object[] args) {
            if (args.Length != 1) {
                throw PythonOps.TypeError(
                    "ContextVar() takes exactly 1 positional argument");
            }
            PythonOps.Hash(context, args[0]);
            if (args[0] is not string name) {
                throw PythonOps.TypeError(
                    "context variable name must be a str");
            }
            object? @default = PythonContextVars.Missing;
            if (keywordArguments.TryGetValue("default", out object? suppliedDefault)) {
                @default = suppliedDefault;
            }
            if (keywordArguments.Count > (keywordArguments.ContainsKey("default") ? 1 : 0)) {
                throw PythonOps.TypeError(
                    "ContextVar() got an unexpected keyword argument");
            }
            return new ContextVar(name, @default);
        }

        public string __name__ => Name;

        public string name => Name;

        internal string Name { get; }

        internal object? Default { get; }

        public object? get(CodeContext context) {
            PythonContextVars.ContextFrame frame =
                PythonContextVars.Current(context.LanguageContext);
            if (frame.Values.TryGetValue(this, out object? value)) return value;
            if (!ReferenceEquals(Default, PythonContextVars.Missing)) return Default;
            throw PythonOps.LookupError(
                "<ContextVar name='{0}' at {1}>",
                Name,
                Id());
        }

        public object? get(CodeContext context, object? @default) {
            return PythonContextVars.Current(context.LanguageContext).Values
                .TryGetValue(this, out object? value)
                ? value
                : @default;
        }

        public Token set(CodeContext context, object? value) {
            PythonContextVars.ContextFrame frame =
                PythonContextVars.Current(context.LanguageContext);
            bool hadValue = frame.Values.TryGetValue(this, out object? oldValue);
            frame.Values[this] = value;
            return new Token(
                this,
                hadValue,
                oldValue,
                frame,
                context);
        }

        public void reset(CodeContext context, [NotNone] Token token) {
            if (!ReferenceEquals(token.Var, this)) {
                throw PythonOps.ValueError(
                    "Token was created by a different ContextVar");
            }
            PythonContextVars.ContextFrame frame =
                PythonContextVars.Current(context.LanguageContext);
            if (!ReferenceEquals(frame, token.Frame)) {
                throw PythonOps.ValueError("Token was created in a different Context");
            }
            frame.Values.TryGetValue(this, out object? replacedValue);
            token.Use();
            if (token.HadValue) frame.Values[this] = token.OldValue;
            else frame.Values.Remove(this);
            GC.KeepAlive(replacedValue);
        }

        public string __repr__(CodeContext context) {
            string defaultText = ReferenceEquals(Default, PythonContextVars.Missing)
                ? string.Empty
                : $" default={PythonOps.Repr(context, Default)}";
            return $"<ContextVar name='{Name}'{defaultText} at {Id()}>";
        }

        internal string FastRepr()
            => $"<ContextVar name='{Name}' at {Id()}>";

        public int __hash__() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);

        private string Id() => "0x" + __hash__().ToString("x", System.Globalization.CultureInfo.InvariantCulture);
    }

    [PythonType("Token")]
    public sealed class Token {
        internal Token(
            ContextVar @var,
            bool hadValue,
            object? oldValue,
            PythonContextVars.ContextFrame frame,
            CodeContext context) {
            Var = @var;
            HadValue = hadValue;
            OldValue = oldValue;
            Frame = frame;
            Context = context;
        }

        internal ContextVar Var { get; }
        internal bool HadValue { get; private set; }
        internal object? OldValue { get; private set; }
        internal PythonContextVars.ContextFrame Frame { get; private set; }
        internal CodeContext Context { get; }
        internal bool Used { get; private set; }

        public ContextVar var => Var;

        public object? old_value => HadValue ? OldValue : PythonContextVars.Missing;

        public static object MISSING => PythonContextVars.Missing;

        public Token __enter__() => this;

        public bool __exit__(object? excType, object? excValue, object? traceback) {
            Var.reset(Context, this);
            return false;
        }

        internal void Use() {
            if (Used) {
                throw PythonOps.RuntimeError(
                    $"{__repr__()} has already been used once");
            }
            Used = true;
        }

        public string __repr__() =>
            $"<Token {(Used ? "used " : string.Empty)}var={Var.__repr__(Context)} "
            + $"at 0x{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this):x}>";

    }

    [PythonType("Context")]
    public sealed class Context : IEnumerable<ContextVar> {
        private readonly Dictionary<ContextVar, object?> _values;
        private int _entered;

        public Context()
            : this(new Dictionary<ContextVar, object?>(ReferenceEqualityComparer.Instance)) {
        }

        public Context(
            [ParamDictionary] IDictionary<object, object> keywordArguments,
            [NotNone] params object[] args) {
            throw PythonOps.TypeError(
                "Context() does not accept any arguments");
        }

        internal Context(Dictionary<ContextVar, object?> values) {
            _values = values;
        }

        public object? __getitem__(object? key) {
            ValidateKey(key);
            if (_values.TryGetValue((ContextVar)key!, out object? value)) {
                return value;
            }
            throw PythonExceptions.CreateThrowable(PythonExceptions.KeyError, key);
        }

        public bool __contains__(object? key) {
            ValidateKey(key);
            return _values.ContainsKey((ContextVar)key!);
        }

        public int __len__() => _values.Count;

        public IEnumerator<ContextVar> __iter__() => _values.Keys.GetEnumerator();

        public object? get(object? key) {
            ValidateKey(key);
            return _values.TryGetValue((ContextVar)key!, out object? value)
                ? value
                : null;
        }

        public object? get(object? key, object? @default) {
            ValidateKey(key);
            return _values.TryGetValue((ContextVar)key!, out object? value)
                ? value
                : @default;
        }

        public IEnumerable<ContextVar> keys() => _values.Keys;

        public IEnumerable<object?> values() => _values.Values;

        public IEnumerable<PythonTuple> items() {
            foreach (KeyValuePair<ContextVar, object?> item in _values) {
                yield return PythonTuple.MakeTuple(item.Key, item.Value);
            }
        }

        public object? run(
            CodeContext context,
            [NotNone] object callable,
            [NotNone] params object[] args) {
            if (Interlocked.Exchange(ref _entered, 1) != 0) {
                throw PythonOps.RuntimeError(
                    $"cannot enter context: {this} is already entered");
            }
            PythonContextVars.ContextFrame? previous = PythonContextVars.ReplaceCurrent(
                context.LanguageContext,
                new PythonContextVars.ContextFrame(_values));
            try {
                return PythonCalls.Call(context, callable, args);
            } finally {
                PythonContextVars.ReplaceCurrent(context.LanguageContext, previous);
                Volatile.Write(ref _entered, 0);
            }
        }

        public object? run(CodeContext context, [NotNone] object callable) {
            return run(context, callable, Array.Empty<object>());
        }

        public object? run(CodeContext context) {
            throw PythonOps.TypeError(
                "run() missing 1 required positional argument: 'callable'");
        }

        public object? run(
            CodeContext context,
            [NotNone] object callable,
            [ParamDictionary] IDictionary<object, object> keywordArguments,
            [NotNone] params object[] args) {
            string[] keywordNames = new string[keywordArguments.Count];
            object[] keywordValues = new object[keywordArguments.Count];
            int index = 0;
            foreach (KeyValuePair<object, object> item in keywordArguments) {
                keywordNames[index] = item.Key.ToString()!;
                keywordValues[index] = item.Value;
                index++;
            }
            object[] allArguments = new object[args.Length + keywordValues.Length];
            Array.Copy(args, allArguments, args.Length);
            Array.Copy(keywordValues, 0, allArguments, args.Length, keywordValues.Length);

            if (Interlocked.Exchange(ref _entered, 1) != 0) {
                throw PythonOps.RuntimeError(
                    $"cannot enter context: {this} is already entered");
            }
            PythonContextVars.ContextFrame? previous = PythonContextVars.ReplaceCurrent(
                context.LanguageContext,
                new PythonContextVars.ContextFrame(_values));
            try {
                return PythonCalls.CallWithKeywordArgs(
                    context,
                    callable,
                    allArguments,
                    keywordNames);
            } finally {
                PythonContextVars.ReplaceCurrent(context.LanguageContext, previous);
                Volatile.Write(ref _entered, 0);
            }
        }

        public Context copy() {
            return new Context(
                new Dictionary<ContextVar, object?>(
                    _values,
                    ReferenceEqualityComparer.Instance));
        }

        public string __repr__() => "<Context at 0x" +
            System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this).ToString("x") + ">";

        public bool __eq__(object? other) {
            if (other is not Context context) {
                return false;
            }
            if (ReferenceEquals(this, context)) return true;
            if (_values.Count != context._values.Count) return false;
            foreach (KeyValuePair<ContextVar, object?> item in _values) {
                if (!context._values.TryGetValue(item.Key, out object? value)
                    || !PythonOps.EqualRetBool(item.Value, value)) {
                    return false;
                }
            }
            return true;
        }

        public bool __ne__(object? other) => !__eq__(other);

        private static void ValidateKey(object? key) {
            if (key is not ContextVar) {
                throw PythonOps.TypeError("ContextVar key was expected");
            }
        }

        IEnumerator<ContextVar> IEnumerable<ContextVar>.GetEnumerator() => __iter__();

        IEnumerator IEnumerable.GetEnumerator() => __iter__();
    }
}
