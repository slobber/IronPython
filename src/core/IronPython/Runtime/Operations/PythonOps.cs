// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Dynamic;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Numerics;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Scripting;
using Microsoft.Scripting.Actions;
using Microsoft.Scripting.Ast;
using Microsoft.Scripting.Generation;
using Microsoft.Scripting.Hosting.Providers;
using Microsoft.Scripting.Hosting.Shell;
using Microsoft.Scripting.Runtime;
using Microsoft.Scripting.Utils;

using IronPython.Compiler;
using IronPython.Hosting;
using IronPython.Modules;
using IronPython.Runtime.Binding;
using IronPython.Runtime.Exceptions;
using IronPython.Runtime.Types;

using NotNullAttribute = System.Diagnostics.CodeAnalysis.NotNullAttribute;

namespace IronPython.Runtime.Operations {

    internal class ExceptionState {
        public HandledException? Exception { get; set; }
        public ExceptionState? PrevException { get; set; }
    }

    /// <summary>
    /// An exception being handled, along with its stack frames when the handler was entered. Raising the same
    /// exception object again inside the handler (e.g. raise e or gen.throw) updates its frames, but sys.exc_info()
    /// and a bare raise must still see the traceback from the handler's entry.
    /// </summary>
    internal sealed class HandledException {
        private readonly List<DynamicStackFrame>? _frames;
        private readonly int _frameCount;
        private readonly TraceBack? _traceBack;

        public HandledException(Exception exception) {
            Exception = exception;
            _frames = exception.GetFrameList();
            _frameCount = _frames?.Count ?? 0;
            _traceBack = exception.GetTraceBack();
        }

        public Exception Exception { get; }

        private bool FramesChanged {
            get {
                var frames = Exception.GetFrameList();
                return frames != _frames || (frames?.Count ?? 0) != _frameCount;
            }
        }

        internal TraceBack? GetTraceBack() {
            if (!FramesChanged) return PythonOps.CreateTraceBack(Exception);
            if (_traceBack is not null) return _traceBack;
            if (_frames is null) return null;
            return PythonOps.CreateTraceBack(_frames, PythonOps.GetFunctionStackNoCreate(), _frameCount);
        }

        internal void RestoreFrames() {
            if (!FramesChanged) return;
            if (_frames is null) {
                Exception.RemoveFrameList();
            } else {
                Exception.SetFrameList(_frames.GetRange(0, _frameCount));
            }
        }
    }

    /// <summary>
    /// Contains functions that are called directly from
    /// generated code to perform low-level runtime functionality.
    /// </summary>
    public static partial class PythonOps {
        #region Shared static data

        [ThreadStatic]
        private static List<object>? InfiniteRepr;

        // The "current" exception on this thread that will be returned via sys.exc_info()
        [ThreadStatic]
        internal static ExceptionState? CurrentExceptionState;

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Microsoft.Security", "CA2104:DoNotDeclareReadOnlyMutableReferenceTypes")]
        public static readonly PythonTuple EmptyTuple = PythonTuple.EMPTY;
        private static readonly Type[] _DelegateCtorSignature = new Type[] { typeof(object), typeof(IntPtr) };

        #endregion

        [EditorBrowsable(EditorBrowsableState.Never)]
        public static PythonDictionary MakeEmptyDict() {
            return new PythonDictionary();
        }

        public static PythonDictionary MakeConstantDict(object items) {
            return new PythonDictionary((ConstantDictionaryStorage)items);
        }

        /// <summary>
        /// Creates the storage for a constant dictionary from adjacent key/value pairs, with the key coming first.
        /// </summary>
        public static object MakeConstantDictStorageFromKeyValueItems(object[] data) {
            return new ConstantDictionaryStorage(new CommonDictionaryStorage(data, false));
        }

        public static SetCollection MakeSet(params object[] items) {
            return new SetCollection(items);
        }

        public static SetCollection MakeEmptySet() {
            return new SetCollection();
        }

        /// <summary>
        /// Creates a new dictionary from adjacent key/value pairs in the array, with the key coming first.
        /// </summary>
        public static PythonDictionary MakeDictFromKeyValueItems(object[] data) {
            return new PythonDictionary(new CommonDictionaryStorage(data, false));
        }

        /// <summary>
        /// Like <see cref="MakeDictFromKeyValueItems"/>, for keys that all have the same type.
        /// </summary>
        public static PythonDictionary MakeHomogeneousDictFromKeyValueItems(object[] data) {
            return new PythonDictionary(new CommonDictionaryStorage(data, true));
        }

        public static bool IsCallable(CodeContext/*!*/ context, [NotNullWhen(true)] object? o) {
            // This tells if an object can be called, but does not make a claim about the parameter list.
            // In 1.x, we could check for certain interfaces like ICallable*, but those interfaces were deprecated
            // in favor of dynamic sites.
            // This is difficult to infer because we'd need to simulate the entire callbinder, which can include
            // looking for [SpecialName] call methods and checking for a rule from IDynamicMetaObjectProvider. But even that wouldn't
            // be complete since sites require the argument list of the call, and we only have the instance here.
            // Thus check a dedicated IsCallable operator. This lets each object describe if it's callable.

            // Invoke Operator.IsCallable on the object.
            return context.LanguageContext.IsCallable(o);
        }

        public static bool UserObjectIsCallable(CodeContext/*!*/ context, object o) {
            return PythonTypeOps.TryGetOperator(context, o, "__call__", out object callFunc) && callFunc != null;
        }

        public static bool IsTrue(object? o) {
            return Converter.ConvertToBoolean(o);
        }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Microsoft.Design", "CA1002:DoNotExposeGenericLists")]
        internal static List<object> GetReprInfinite() {
            if (InfiniteRepr == null) {
                InfiniteRepr = new List<object>();
            }
            return InfiniteRepr;
        }

        [LightThrowing]
        internal static object LookupEncodingError(CodeContext/*!*/ context, string name) {
            ConcurrentDictionary<string, object> errorHandlers = context.LanguageContext.ErrorHandlers;
            if (errorHandlers.TryGetValue(name, out object? handler))
                return handler;
            else
                return LightExceptions.Throw(PythonOps.LookupError("unknown error handler name '{0}'", name));
        }

        internal static void RegisterEncodingError(CodeContext/*!*/ context, string name, object? handler) {
            ConcurrentDictionary<string, object> errorHandlers = context.LanguageContext.ErrorHandlers;

            if (!PythonOps.IsCallable(context, handler))
                throw PythonOps.TypeError("handler must be callable");

            errorHandlers[name] = handler;
        }

        internal static PythonTuple LookupEncoding(CodeContext/*!*/ context, string encoding) {
            if (encoding.Contains('\0')) {
                throw PythonOps.TypeError("lookup string cannot contain null character");
            }
            // Compute encoding.ToLower().Replace(' ', '-') but lowercase only ASCII
            // letters. Registered codec search functions expect underscores and
            // repeated separators to be preserved.
            var sb = new StringBuilder(encoding.Length);
            foreach (var c in encoding) {
                if (c == ' ') sb.Append('-');
                else if (c < 0x80) sb.Append(char.ToLowerInvariant(c));
                else sb.Append(c);
            }
            string normalized = sb.ToString();
            if (normalized == "locale") {
                normalized = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                    ? $"cp{Encoding.GetEncoding(0).CodePage}"
                    : "utf-8";
            }

            context.LanguageContext.EnsureEncodings();
            List<object> searchFunctions = context.LanguageContext.SearchFunctions;
            lock (searchFunctions) {
                for (int i = 0; i < searchFunctions.Count; i++) {
                    object? res = PythonCalls.Call(context, searchFunctions[i], normalized);
                    if (res != null) {
                        if (res is PythonTuple pt && pt.__len__() == 4) {
                            return pt;
                        } else {
                            throw PythonOps.TypeError("codec search functions must return 4-tuples");
                        }
                    }
                }
            }

            throw PythonOps.LookupError("unknown encoding: {0}", encoding);
        }

        internal static PythonTuple LookupTextEncoding(CodeContext/*!*/ context, string encoding, string alternateCommand) {
            var tuple = LookupEncoding(context, encoding);
            if (TryGetBoundAttr(tuple, "_is_text_encoding", out object? isTextEncodingObj)
                    && isTextEncodingObj is bool isTextEncoding && !isTextEncoding) {
                throw LookupError("'{0}' is not a text encoding; use {1} to handle arbitrary codecs", encoding, alternateCommand);
            }
            return tuple;
        }

        internal static void RegisterEncoding(CodeContext/*!*/ context, object? search_function) {
            if (!PythonOps.IsCallable(context, search_function))
                throw PythonOps.TypeError("search_function must be callable");

            List<object> searchFunctions = context.LanguageContext.SearchFunctions;

            lock (searchFunctions) {
                searchFunctions.Add(search_function);
            }
        }

        internal static void UnregisterEncoding(CodeContext/*!*/ context, object? search_function) {
            if (!PythonOps.IsCallable(context, search_function))
                throw PythonOps.TypeError("search_function must be callable");

            List<object> searchFunctions = context.LanguageContext.SearchFunctions;
            lock (searchFunctions) {
                int index = searchFunctions.FindIndex(candidate =>
                    ReferenceEquals(candidate, search_function));
                if (index < 0) {
                    throw PythonOps.ValueError("search function not registered");
                }
                searchFunctions.RemoveAt(index);
            }
        }

        internal static string GetPythonTypeName(object? obj) {
            // IronPython uses Int32 objects as "int" for performance reasons (GH #52)
            if (obj is int) return "int";

#pragma warning disable IPY04 // Direct call to PythonTypeOps.GetName
            return PythonTypeOps.GetName(obj);
#pragma warning restore IPY04
        }

        internal static string GetPythonTypeNameFromType(Type type) {
            // IronPython uses Int32 objects as "int" for performance reasons (GH #52)
            if (type == typeof(int)) return "int";

            return DynamicHelpers.GetPythonTypeFromType(type).Name;
        }

        public static string Ascii(CodeContext/*!*/ context, object? o) {
            return StringOps.AsciiEncode(Repr(context, o));
        }

        internal static object GetReprObject(CodeContext/*!*/ context, object? o) {
            if (o == null) return "None";

            // Fast tracks
            if (o is string s) return StringOps.__repr__(s);
            if (o is int i32) return Int32Ops.__repr__(i32);
            if (o is BigInteger bi) return BigIntegerOps.__repr__(bi);

            // could be a container object, we need to detect recursion, but only
            // for our own built-in types that we're aware of.  The user can setup
            // infinite recursion in their own class if they want.
            if (o is ICodeFormattable f) {
                if (o is PythonExceptions.BaseException) {
                    Debug.Assert(typeof(PythonExceptions.BaseException).IsDefined(typeof(DynamicBaseTypeAttribute), false));
                    // let it fall through to InvokeUnaryOperator, resolves the following:
                    // class MyException(Exception):
                    //     def __repr__(self): return "qwerty"
                    //
                    // assert repr(MyException) == "qwerty"
                } else if (o is PythonType && o.GetType() != typeof(PythonType)) {
                    // let is fall through since metaclass may be defining __repr__, resolves the following:
                    // class MyMetaClass(type):
                    //     def __repr__(self):
                    //         return "qwerty"
                    //
                    // class test(metaclass=MyMetaClass): pass
                    //
                    // assert repr(test) == "qwerty"
                } else {
                    return f.__repr__(context);
                }
            }

            PerfTrack.NoteEvent(PerfTrack.Categories.Temporary, "Repr " + o.GetType().FullName);

            object? repr = PythonContext.InvokeUnaryOperator(context, UnaryOperators.Repr, o);

            if (repr is string strRepr) return strRepr;
            if (repr is Extensible<string> esRepr) return esRepr;

            throw PythonOps.TypeError("__repr__ returned non-string (got '{0}' from type '{1}')", PythonOps.GetPythonTypeName(repr), PythonOps.GetPythonTypeName(o));
        }

        public static string Repr(CodeContext/*!*/ context, object? o)
            => GetReprObject(context, o).ToString() ?? "<unknown>";

        public static string Format(CodeContext/*!*/ context, object? argValue, string formatSpec) {
            object? res;
            // call __format__ with the format spec (__format__ is defined on object, so this always succeeds)
            PythonTypeOps.TryInvokeBinaryOperator(
                context,
                argValue,
                formatSpec,
                "__format__",
                out res);

            if (!(res is string strRes)) {
                throw PythonOps.TypeError("{0}.__format__ must return a str, not {1}", PythonOps.GetPythonTypeName(argValue), PythonOps.GetPythonTypeName(res));
            }

            return strRes;
        }

        public static List<object>? GetAndCheckInfinite(object o) {
            List<object> infinite = GetReprInfinite();
            foreach (object o2 in infinite) {
                if (o == o2) {
                    return null;
                }
            }
            return infinite;
        }

        public static string ToString(object? o) {
            return ToString(DefaultContext.Default, o);
        }

        public static string ToString(CodeContext/*!*/ context, object? o) {
            if (o is string x) return x;
            if (o is null) return "None";
            if (o is bool boolean) return BoolOps.__repr__(boolean);
            if (o is BigInteger integer) return BigIntegerOps.__repr__(integer);
            if (o is double) return DoubleOps.__str__(context, (double)o);
            if (o is PythonType dt) return dt.__repr__(DefaultContext.Default);
            if (o.GetType() == typeof(object).Assembly.GetType("System.__ComObject")) return ComOps.__repr__(o);

            object value = PythonContext.InvokeUnaryOperator(context, UnaryOperators.String, o);
            if (!(value is string ret)) {
                if (!(value is Extensible<string> es)) {
                    throw PythonOps.TypeError("expected str, got {0} from __str__", PythonOps.GetPythonTypeName(value));
                }

                ret = es.Value;
            }

            return ret;
        }

        public static string FormatString(CodeContext/*!*/ context, string str, object data) {
            return StringFormatter.Format(context, str, data);
        }

        internal static object FsPath(CodeContext context, object? path) {
            if (TryToFsPath(context, path, out var res))
                return res;

            throw PythonOps.TypeError("expected str, bytes or os.PathLike object, not {0}", PythonOps.GetPythonTypeName(path));
        }

        internal static bool TryToFsPath(CodeContext context, object? path, [NotNullWhen(true)] out object? res) {
            res = path;
            if (res is string || res is Extensible<string> || res is Bytes) return true;

            if (path is not null
                && TryGetBoundAttr(context, path, "__fspath__", out object? fsPath)
                && fsPath is not null
                && IsCallable(context, fsPath)) {
                res = PythonCalls.Call(context, fsPath);
                if (res is string || res is Extensible<string> || res is Bytes) return true;
                throw PythonOps.TypeError("expected {0}.__fspath__() to return str or bytes, not {1}", PythonOps.GetPythonTypeName(path), PythonOps.GetPythonTypeName(res));
            }

            return false;
        }

        internal static string FsPathDecoded(CodeContext context, object? path)
            => DecodeFsPath(context, FsPath(context, path));

        internal static bool TryToFsPathDecoded(CodeContext context, object? path, [NotNullWhen(true)] out string? res) {
            if (PythonOps.TryToFsPath(context, path, out object? obj)) {
                res = DecodeFsPath(context, obj);
                return true;
            }

            res = null;
            return false;
        }

        internal static string DecodeFsPath(CodeContext context, object obj) {
            return obj switch {
                string s => s,
                Extensible<string> es => es,
                Bytes b => b.decode(context, SysModule.getfilesystemencoding(context), SysModule.getfilesystemencodeerrors(context)),
                _ => throw new InvalidOperationException(),
            };
        }

        public static object Plus(object? o) {
            if (o is int) return o;
            else if (o is double) return o;
            else if (o is BigInteger) return o;
            else if (o is Complex) return o;
            else if (o is long) return o;
            else if (o is float) return o;
            else if (o is bool) return ScriptingRuntimeHelpers.Int32ToObject((bool)o ? 1 : 0);

            if (PythonTypeOps.TryInvokeUnaryOperator(DefaultContext.Default, o, "__pos__", out object ret) &&
                ret != NotImplementedType.Value) {
                return ret;
            }

            throw PythonOps.TypeError("bad operand type for unary +");
        }

        public static object Negate(object? o) {
            if (o is int) return Int32Ops.Negate((int)o);
            else if (o is double) return DoubleOps.Negate((double)o);
            else if (o is long) return Int64Ops.Negate((long)o);
            else if (o is BigInteger) return BigIntegerOps.Negate((BigInteger)o);
            else if (o is Complex) return -(Complex)o;
            else if (o is float) return DoubleOps.Negate((float)o);
            else if (o is bool) return ScriptingRuntimeHelpers.Int32ToObject((bool)o ? -1 : 0);

            if (PythonTypeOps.TryInvokeUnaryOperator(DefaultContext.Default, o, "__neg__", out object ret) &&
                ret != NotImplementedType.Value) {
                return ret;
            }

            throw PythonOps.TypeError("bad operand type for unary -");
        }

        internal static bool IsSubClass(PythonType/*!*/ c, PythonType/*!*/ typeinfo) {
            Assert.NotNull(c, typeinfo);

            return typeinfo.__subclasscheck__(c);
        }

        internal static bool IsSubClass(CodeContext/*!*/ context, PythonType c, [NotNull] object? typeinfo) {
            if (c == null) throw PythonOps.TypeError("issubclass: arg 1 must be a class");
            if (typeinfo == null) throw PythonOps.TypeError("issubclass: arg 2 must be a class");

            PythonContext pyContext = context.LanguageContext;
            if (typeinfo is PythonTuple pt) {
                // Recursively inspect nested tuple(s)
                foreach (object? o in pt) {
                    try {
                        FunctionPushFrame(pyContext);
                        if (IsSubClass(context, c, o)) {
                            return true;
                        }
                    } finally {
                        FunctionPopFrame();
                    }
                }
                return false;
            }

            if (typeinfo is Type t) {
                typeinfo = DynamicHelpers.GetPythonTypeFromType(t);
            }

            if (!(typeinfo is PythonType dt)) {
                if (PythonOps.TryGetBoundAttr(typeinfo, "__subclasscheck__", out object? subclassCheck)
                    && PythonOps.IsCallable(context, subclassCheck)) {
                    object? result = PythonCalls.Call(context, subclassCheck, c);
                    if (result is bool isSubclass) {
                        return isSubclass;
                    }
                    if (result != NotImplementedType.Value) {
                        throw PythonOps.TypeError(
                            "__subclasscheck__() must return a bool or NotImplemented");
                    }
                }

                if (!PythonOps.TryGetBoundAttr(typeinfo, "__bases__", out object? bases)) {
                    //!!! deal with classes w/ just __bases__ defined.
                    throw PythonOps.TypeErrorForBadInstance("issubclass(): {0} is not a class nor a tuple of classes", typeinfo);
                }

                IEnumerator ie = PythonOps.GetEnumerator(bases);
                while (ie.MoveNext()) {
                    if (ie.Current is not PythonType baseType) continue;
                    if (c.IsSubclassOf(baseType)) return true;
                }
                return false;
            }

            return IsSubClass(c, dt);
        }

        internal static bool IsInstance(object? o, PythonType typeinfo) {
            if (typeinfo == TypeCache.Function && o is AnnotationFunction) {
                return true;
            }
            if (o is PythonExceptions.BaseException wrappedException
                && typeinfo.UnderlyingSystemType.IsInstanceOfType(
                    wrappedException.GetClrException())) {
                return true;
            }
            var objType = DynamicHelpers.GetPythonType(o);
            if (objType == typeinfo) {
                return true;
            }

            // PEP 237: int/long unification
            // https://github.com/IronLanguages/ironpython3/issues/52
            if (typeinfo == TypeCache.BigInteger && o is int) {
                return true;
            }

            if (typeinfo.__instancecheck__(o)) {
                return true;
            }

            return IsInstanceDynamic(o, typeinfo, objType);
        }

        internal static bool IsInstance(CodeContext/*!*/ context, object? o, PythonTuple typeinfo) {
            PythonContext pyContext = context.LanguageContext;
            // loop on the underlying data object - https://github.com/IronLanguages/ironpython3/issues/1255
            foreach (object? type in typeinfo._data) {
                try {
                    PythonOps.FunctionPushFrame(pyContext);
                    if (type is PythonType) {
                        if (IsInstance(o, (PythonType)type)) {
                            return true;
                        }
                    } else if (type is PythonTuple) {
                        if (IsInstance(context, o, (PythonTuple)type)) {
                            return true;
                        }
                    } else if (IsInstance(context, o, type)) {
                        return true;
                    }
                } finally {
                    PythonOps.FunctionPopFrame();
                }
            }
            return false;
        }

        // used by Ironclad
        public static bool IsInstance(CodeContext/*!*/ context, object? o, [NotNull] object? typeinfo) {
            if (typeinfo == null) throw PythonOps.TypeError("isinstance: arg 2 must be a class, type, or tuple of classes and types");

            if (typeinfo is PythonTuple tt) {
                return IsInstance(context, o, tt);
            }

            if (typeinfo == TypeCache.Function && o is AnnotationFunction) {
                return true;
            }

            if (typeinfo is Type clrType
                && o is PythonExceptions.BaseException pythonException
                && clrType.IsInstanceOfType(
                    pythonException.GetClrException())) {
                return true;
            }

            if (typeinfo is PythonType expectedType
                && o is PythonExceptions.BaseException wrappedException
                && expectedType.UnderlyingSystemType.IsInstanceOfType(
                    wrappedException.GetClrException())) {
                return true;
            }

            if (typeinfo is not PythonType
                && PythonOps.TryGetBoundAttr(typeinfo, "__instancecheck__", out object? instanceCheck)
                && PythonOps.IsCallable(context, instanceCheck)) {
                object? result = PythonCalls.Call(context, instanceCheck, o);
                if (result is bool isInstance) {
                    return isInstance;
                }
                throw PythonOps.TypeError(
                    "__instancecheck__() must return a bool");
            }

            PythonType odt = DynamicHelpers.GetPythonType(o);
            if (IsSubClass(context, odt, typeinfo)) {
                return true;
            }

            return IsInstanceDynamic(o, typeinfo);
        }

        private static bool IsInstanceDynamic(object? o, object typeinfo) {
            return IsInstanceDynamic(o, typeinfo, DynamicHelpers.GetPythonType(o));
        }

        private static bool IsInstanceDynamic(object? o, object typeinfo, PythonType odt) {
            if (o is IPythonObject) {
                if (PythonOps.TryGetBoundAttr(o, "__class__", out object? cls) &&
                    (!object.ReferenceEquals(odt, cls))) {
                    return IsSubclassSlow(cls, typeinfo);
                }
            }
            return false;
        }

        private static bool IsSubclassSlow([NotNullWhen(true)] object? cls, object typeinfo) {
            if (cls == null) return false;

            // Same type
            if (cls.Equals(typeinfo)) {
                return true;
            }

            // Get bases
            if (!PythonOps.TryGetBoundAttr(cls, "__bases__", out object? bases)) {
                return false;   // no bases, cannot be subclass
            }

            if (!(bases is PythonTuple tbases)) {
                return false;   // not a tuple, cannot be subclass
            }

            foreach (object? baseclass in tbases) {
                if (IsSubclassSlow(baseclass, typeinfo)) return true;
            }

            return false;
        }

        public static object OnesComplement(object? o) {
            if (o is int) return ~(int)o;
            if (o is long) return ~(long)o;
            if (o is BigInteger) return ~((BigInteger)o);
            if (o is bool) return ScriptingRuntimeHelpers.Int32ToObject((bool)o ? -2 : -1);

            if (PythonTypeOps.TryInvokeUnaryOperator(DefaultContext.Default, o, "__invert__", out object ret) &&
                ret != NotImplementedType.Value)
                return ret;


            throw PythonOps.TypeError("bad operand type for unary ~");
        }

        public static bool Not(object? o) {
            return !IsTrue(o);
        }

        public static object Is(object? x, object? y) {
            return IsRetBool(x, y) ? ScriptingRuntimeHelpers.True : ScriptingRuntimeHelpers.False;
        }

        public static bool IsRetBool(object? x, object? y) {
            if (x == y)
                return true;

            // Special case "is True"/"is False" checks. They are somewhat common in
            // Python (particularly in tests), but non-Python code may not stick to the
            // convention of only using the two singleton instances at ScriptingRuntimeHelpers.
            // (https://github.com/IronLanguages/main/issues/1299)
            if (x is bool xb)
                return xb == (y as bool?);

            return false;
        }

        public static object IsNot(object? x, object? y) {
            return IsRetBool(x, y) ? ScriptingRuntimeHelpers.False : ScriptingRuntimeHelpers.True;
        }

        internal delegate T MultiplySequenceWorker<T>(T self, int count);

        /// <summary>
        /// Wraps up all the semantics of multiplying sequences so that all of our sequences
        /// don't duplicate the same logic.  When multiplying sequences we need to deal with
        /// only multiplying by valid sequence types (ints, not floats), support coercion
        /// to integers if the type supports it, not multiplying by None, and getting the
        /// right semantics for multiplying by negative numbers and 1 (w/ and w/o subclasses).
        ///
        /// This function assumes that it is only called for case where count is not implicitly
        /// coercible to int so that check is skipped.
        /// </summary>
        internal static object MultiplySequence<T>(MultiplySequenceWorker<T> multiplier, T sequence, Index count, bool isForward) where T : notnull {
            if (isForward) {
                if (PythonTypeOps.TryInvokeBinaryOperator(DefaultContext.Default, count.Value, sequence, "__rmul__", out object ret)) {
                    if (ret != NotImplementedType.Value) return ret;
                }
            }

            int icount = GetSequenceMultiplier(sequence, count.Value);

            if (icount < 0) icount = 0;
            return multiplier(sequence, icount);
        }

        internal static int GetSequenceMultiplier(object sequence, object count) {
            if (!Converter.TryConvertToIndex(count, out int icount)) {
                throw TypeError("can't multiply sequence by non-int of type '{0}'", PythonOps.GetPythonTypeName(count));
            }
            return icount;
        }

        public static object Equal(CodeContext/*!*/ context, object? x, object? y) {
            PythonContext pc = context.LanguageContext;
            return pc.EqualSite.Target(pc.EqualSite, x, y);
        }

        public static bool EqualRetBool(object? x, object? y) {
            //TODO just can't seem to shake these fast paths
            if (x is int && y is int) { return ((int)x) == ((int)y); }
            if (x is string && y is string) { return ((string)x).Equals((string)y); }

            return DynamicHelpers.GetPythonType(x).EqualRetBool(x, y);
        }

        public static bool EqualRetBool(CodeContext/*!*/ context, object? x, object? y) {
            // TODO: use context

            //TODO just can't seem to shake these fast paths
            if (x is int && y is int) { return ((int)x) == ((int)y); }
            if (x is string && y is string) { return ((string)x).Equals((string)y); }

            return DynamicHelpers.GetPythonType(x).EqualRetBool(x, y);
        }

        internal static bool IsOrEqualsRetBool(object? x, object? y) => ReferenceEquals(x, y) || EqualRetBool(x, y);

        internal static bool IsOrEqualsRetBool(CodeContext/*!*/ context, object? x, object? y) => ReferenceEquals(x, y) || EqualRetBool(context, x, y);

        internal static object? RichCompare(CodeContext/*!*/ context, object? x, object? y, PythonOperationKind op) {
            var res = InternalCompare(context, op, x, y);
            if (res is NotImplementedType) {
                res = InternalCompare(context, Symbols.OperatorToReverseOperator(op), y, x);
                if (res is NotImplementedType) {
                    throw TypeErrorForBinaryOp(PythonProtocol.GetOperatorDisplay(op), x, y);
                }
            }
            return res;

            static object InternalCompare(CodeContext/*!*/ context, PythonOperationKind op, object? self, object? other) {
                if (PythonTypeOps.TryInvokeBinaryOperator(context, self, other, Symbols.OperatorToSymbol(op), out object ret))
                    return ret;

                return NotImplementedType.Value;
            }
        }

        public static bool CompareTypesEqual(CodeContext/*!*/ context, object? x, object? y) {
            return ReferenceEquals(x, y);
        }

        public static bool CompareTypesNotEqual(CodeContext/*!*/ context, object? x, object? y) {
            return !CompareTypesEqual(context, x, y);
        }

        internal static bool ArraysEqual(CodeContext context, ReadOnlySpan<object?> data0, ReadOnlySpan<object?> data1) {
            if (data0.Length != data1.Length) {
                return false;
            }
            for (int i = 0; i < data0.Length; i++) {
                if (!IsOrEqualsRetBool(context, data0[i], data1[i])) {
                    return false;
                }
            }
            return true;
        }

        internal static bool ArraysEqual(CodeContext context, ReadOnlySpan<object?> data0, ReadOnlySpan<object?> data1, IEqualityComparer comparer) {
            if (data0.Length != data1.Length) {
                return false;
            }
            for (int i = 0; i < data0.Length; i++) {
                var d0 = data0[i];
                var d1 = data1[i];
                if (!ReferenceEquals(d0, d1) && !comparer.Equals(d0, d1)) {
                    return false;
                }
            }
            return true;
        }

        private static object CompareLength(int length1, int length2, PythonOperationKind op) {
            var res = op switch {
                PythonOperationKind.Equal => length1 == length2,
                PythonOperationKind.NotEqual => length1 != length2,
                PythonOperationKind.LessThan => length1 < length2,
                PythonOperationKind.LessThanOrEqual => length1 <= length2,
                PythonOperationKind.GreaterThan => length1 > length2,
                PythonOperationKind.GreaterThanOrEqual => length1 >= length2,
                _ => throw new InvalidOperationException(),
            };
            return res ? ScriptingRuntimeHelpers.True : ScriptingRuntimeHelpers.False;
        }

        internal static object? RichCompareSequences(CodeContext context, ReadOnlySpan<object?> data0, ReadOnlySpan<object?> data1, PythonOperationKind op) {
            int size = Math.Min(data0.Length, data1.Length);
            for (int i = 0; i < size; i++) {
                var x = data0[i];
                var y = data1[i];
                if (IsOrEqualsRetBool(context, x, y)) continue;
                if (op == PythonOperationKind.Equal) return ScriptingRuntimeHelpers.False;
                if (op == PythonOperationKind.NotEqual) return ScriptingRuntimeHelpers.True;
                return RichCompare(context, x, y, op);
            }

            return CompareLength(data0.Length, data1.Length, op);

        }

        internal static object? RichCompareSequences(CodeContext context, IList<object?> data0, IList<object?> data1, PythonOperationKind op) {
            int size = Math.Min(data0.Count, data1.Count);
            for (int i = 0; i < size; i++) {
                var x = data0[i];
                var y = data1[i];
                if (IsOrEqualsRetBool(context, x, y)) continue;
                if (op == PythonOperationKind.Equal) return ScriptingRuntimeHelpers.False;
                if (op == PythonOperationKind.NotEqual) return ScriptingRuntimeHelpers.True;
                return RichCompare(context, x, y, op);
            }

            return CompareLength(data0.Count, data1.Count, op);
        }

        internal static object? ArraysGreaterThan(CodeContext context, ReadOnlySpan<object?> data0, ReadOnlySpan<object?> data1)
            => RichCompareSequences(context, data0, data1, PythonOperationKind.GreaterThan);

        internal static object? ArraysGreaterThan(CodeContext context, IList<object?> data0, IList<object?> data1)
            => RichCompareSequences(context, data0, data1, PythonOperationKind.GreaterThan);

        internal static object? ArraysLessThan(CodeContext context, ReadOnlySpan<object?> data0, ReadOnlySpan<object?> data1)
            => RichCompareSequences(context, data0, data1, PythonOperationKind.LessThan);

        internal static object? ArraysLessThan(CodeContext context, IList<object?> data0, IList<object?> data1)
            => RichCompareSequences(context, data0, data1, PythonOperationKind.LessThan);

        internal static object? ArraysGreaterThanOrEqual(CodeContext context, ReadOnlySpan<object?> data0, ReadOnlySpan<object?> data1)
            => RichCompareSequences(context, data0, data1, PythonOperationKind.GreaterThanOrEqual);

        internal static object? ArraysGreaterThanOrEqual(CodeContext context, IList<object?> data0, IList<object?> data1)
            => RichCompareSequences(context, data0, data1, PythonOperationKind.GreaterThanOrEqual);

        internal static object? ArraysLessThanOrEqual(CodeContext context, ReadOnlySpan<object?> data0, ReadOnlySpan<object?> data1)
            => RichCompareSequences(context, data0, data1, PythonOperationKind.LessThanOrEqual);

        internal static object? ArraysLessThanOrEqual(CodeContext context, IList<object?> data0, IList<object?> data1)
            => RichCompareSequences(context, data0, data1, PythonOperationKind.LessThanOrEqual);

        public static object PowerMod(CodeContext/*!*/ context, object? x, object? y, object? z) {
            object? ret;
            if (z is null) {
                return context.LanguageContext.Operation(PythonOperationKind.Power, x, y);
            }
            if ((x is int || x is BigInteger)
                && (y is int || y is BigInteger)
                && (z is int || z is BigInteger)) {
                BigInteger exponent = y is int yi
                    ? yi
                    : (BigInteger)y;
                if (exponent < 0) {
                    BigInteger signedModulus =
                        z is int zi ? zi : (BigInteger)z;
                    BigInteger modulus = BigInteger.Abs(signedModulus);
                    if (modulus.IsOne) return 0;
                    BigInteger baseValue = x is int xi ? xi : (BigInteger)x;
                    baseValue = ((baseValue % modulus) + modulus) % modulus;
                    if (!TryModularInverse(baseValue, modulus, out BigInteger inverse)) {
                        throw PythonOps.ValueError(
                            "base is not invertible for the given modulus");
                    }
                    BigInteger result = BigInteger.ModPow(
                        inverse,
                        BigInteger.Negate(exponent),
                        modulus);
                    return signedModulus.Sign < 0 && !result.IsZero
                        ? result - modulus
                        : result;
                }
            }
            if (x is int ix && y is int iy && z is int iz) {
                ret = Int32Ops.Power(ix, iy, iz);
                if (ret != NotImplementedType.Value) return ret;
            } else if (x is BigInteger bx) {
                ret = BigIntegerOps.Power(bx, y, z);
                if (ret != NotImplementedType.Value) return ret;
            }

            if (x is Complex || y is Complex || z is Complex) {
                throw PythonOps.ValueError("complex modulo");
            }

            if ((x is int || x is BigInteger)
                && (y is not int && y is not BigInteger
                    || z is not int && z is not BigInteger)) {
                throw PythonOps.TypeError(
                    "unsupported operand type(s) for ** or pow(): '{0}', '{1}', '{2}'",
                    GetPythonTypeName(x),
                    GetPythonTypeName(y),
                    GetPythonTypeName(z));
            }

            if (PythonTypeOps.TryInvokeTernaryOperator(context, x, y, z, "__pow__", out ret)) {
                if (ret != NotImplementedType.Value) {
                    return ret;
                } else if (!IsNumericObject(y) || !IsNumericObject(z)) {
                    // special error message in this case...
                    throw TypeError("pow() 3rd argument not allowed unless all arguments are integers");
                }
            }

            throw PythonOps.TypeError("unsupported operand type(s) for ** or pow(): '{0}', '{1}', '{2}'", GetPythonTypeName(x), GetPythonTypeName(y), GetPythonTypeName(z));

            static bool TryModularInverse(
                BigInteger value,
                BigInteger modulus,
                out BigInteger inverse) {
                BigInteger oldR = value;
                BigInteger r = modulus;
                BigInteger oldS = BigInteger.One;
                BigInteger s = BigInteger.Zero;
                while (!r.IsZero) {
                    BigInteger quotient = oldR / r;
                    (oldR, r) = (r, oldR - quotient * r);
                    (oldS, s) = (s, oldS - quotient * s);
                }
                if (!oldR.IsOne) {
                    inverse = BigInteger.Zero;
                    return false;
                }
                inverse = ((oldS % modulus) + modulus) % modulus;
                return true;
            }
        }

        public static long Id(object? o) {
            return IdDispenser.GetId(o);
        }

        public static string HexId(object o) {
            return string.Format("0x{0:X16}", Id(o));
        }

        // For hash operators, it's essential that:
        //  Cmp(x,y)==0 implies hash(x) == hash(y)
        //
        // Equality is a language semantic determined by the Python's numerical Compare() ops
        // in IronPython.Runtime.Operations namespaces.
        // For example, the CLR compares float(1.0) and int32(1) as different, but Python
        // compares them as equal. So Hash(1.0f) and Hash(1) must be equal.
        //
        // Python allows an equality relationship between int, double, BigInteger, and complex.
        // So each of these hash functions must be aware of their possible equality relationships
        // and hash appropriately.
        //
        // Types which differ in hashing from .NET have __hash__ functions defined in their
        // ops classes which do the appropriate hashing.
        public static int Hash(CodeContext/*!*/ context, object o) {
            return PythonContext.Hash(o);
        }

        public static int HashResultToInt(CodeContext context, object result) {
            object index = Index(result)!;
            return BigIntegerOps.__hash__(Converter.ConvertToBigInteger(index));
        }

        public static object Index(object? o) {
            if (TryToIndex(o, out object? index)) return index;
            throw TypeErrorForUnIndexableObject(o);
        }

        internal static BigInteger ToIndex(object? o) {
            if (TryToIndex(o, out BigInteger index)) return index;
            throw TypeErrorForUnIndexableObject(o);
        }

        internal static bool TryToIndex(object? o, [NotNullWhen(true)] out object? index) {
            var context = DefaultContext.Default;

            switch (o) {
                case int i:
                    index = o;
                    return true;
                case BigInteger bi:
                    index = o;
                    return true;
                case Extensible<BigInteger> ebi:
                    index = ebi.Value;
                    return true;
                default:
                    break;
            }

            if (PythonTypeOps.TryInvokeUnaryOperator(context, o, "__index__", out index)) {
                if (index is bool b) {
                    Warn(context, PythonExceptions.DeprecationWarning, $"__index__ returned non-int (type {PythonOps.GetPythonTypeName(index)}).  The ability to return an instance of a strict subclass of int is deprecated, and may be removed in a future version of Python.");
                    index = ScriptingRuntimeHelpers.Int32ToObject(b ? 1 : 0);
                    return true;
                }
                if (index is int || index is BigInteger)
                    return true;
                if (index is Extensible<BigInteger> ebi) {
                    Warn(context, PythonExceptions.DeprecationWarning, $"__index__ returned non-int (type {PythonOps.GetPythonTypeName(index)}).  The ability to return an instance of a strict subclass of int is deprecated, and may be removed in a future version of Python.");
                    index = ebi.Value; // this is the behavior of 3.10
                    return true;
                }
                throw TypeError("__index__ returned non-int (type {0})", PythonOps.GetPythonTypeName(index));
            }

            index = default;
            return false;
        }

        internal static bool TryToIndex(object? o, out BigInteger index) {
            if (TryToIndex(o, out object? obj)) {
                if (obj is int i) {
                    index = i;
                } else {
                    index = (BigInteger)obj;
                }
                return true;
            }

            index = default;
            return false;
        }

        // This method is like `TryToIndex` but it additionally supports objects with `__int__`,
        // which is expected for Python 3.7- and is supported until Python 3.10.
        internal static bool TryToInt(object? o, out BigInteger res) {
            if (TryToIndex(o, out res)) {
                // supported since Python 3.8
                return true;
            }
            if (PythonTypeOps.TryInvokeUnaryOperator(DefaultContext.Default, o, "__int__", out object objres)) {
                // warning since Python 3.8, unsupported in 3.10
                res = objres switch {
                    int i => i,
                    BigInteger bi => bi,
                    Extensible<BigInteger> ebi => ebi.Value,
                    _ => throw TypeError("__int__ returned non-int (type {0})", PythonOps.GetPythonTypeName(objres))
                };
                return true;
            }
            return false;
        }

        private static bool IndexObjectToInt(object o, out int res, out BigInteger longRes) {
            switch (o) {
                case int i:
                    res = i;
                    break;
                case BigInteger bi:
                    if (!bi.AsInt32(out res)) {
                        longRes = bi;
                        return false;
                    }
                    break;
                default:
                    throw new InvalidOperationException();
            }

            longRes = default;
            return true;
        }

        internal static bool Length(object? o, out int res, out BigInteger bigRes) {
            if (o is string s) {
                res = s.Length;
                bigRes = default;
                return true;
            }

            if (o is object[] os) {
                res = os.Length;
                bigRes = default;
                return true;
            }

            if (!PythonContext.TryInvokeUnaryOperator(DefaultContext.Default, UnaryOperators.Length, o, out object len)) {
                throw TypeError("object of type '{0}' has no len()", GetPythonTypeName(o));
            }

            return LengthResultToInt(len, out res, out bigRes);
        }

        internal static bool TryLength(object? o, out int res) {
            if (!PythonContext.TryInvokeUnaryOperator(DefaultContext.Default, UnaryOperators.Length, o, out object len)) {
                res = 0;
                return false;
            }

            if (LengthResultToInt(len, out res, out _)) {
                return true;
            }
            throw OverflowError("cannot fit 'int' into an index-sized integer");
        }

        private static bool LengthResultToInt(object len, out int res, out BigInteger bigRes) {
            var indexObj = Index(len);

            if (IndexObjectToInt(indexObj, out res, out bigRes)) {
                if (res < 0) throw ValueError("__len__() should return >= 0");
                return true;
            } else {
                if (bigRes < 0) throw ValueError("__len__() should return >= 0");
                return false;
            }
        }

        public static int Length(object? o) {
            if (Length(o, out int res, out _)) {
                return res;
            }
            throw OverflowError("cannot fit 'int' into an index-sized integer");
        }

        internal static bool TryInvokeLengthHint(CodeContext context, object? sequence, out int hint) {
            if (PythonTypeOps.TryInvokeUnaryOperator(context, sequence, "__len__", out object len_obj)) {
                if (!(len_obj is NotImplementedType)) {
                    hint = ConvertLengthHint(
                        len_obj,
                        "__len__() should return >= 0");
                    return true;
                }
            } else if (PythonTypeOps.TryInvokeUnaryOperator(context, sequence, "__length_hint__", out len_obj)) {
                if (!(len_obj is NotImplementedType)) {
                    hint = ConvertLengthHint(
                        len_obj,
                        "__length_hint__() should return >= 0");
                    return true;
                }
            }
            hint = 0;
            return false;
        }

        private static int ConvertLengthHint(object value, string negativeMessage) {
            object index = Index(value);
            if (!IndexObjectToInt(index, out int hint, out BigInteger bigHint)) {
                if (bigHint < 0) {
                    throw ValueError(negativeMessage);
                }

                // IronPython collections are indexed by Int32.  Large hints are
                // advisory and must not turn a successful append loop into an
                // allocation failure.
                return 0;
            }

            if (hint < 0) {
                throw ValueError(negativeMessage);
            }
            return hint;
        }

        [Obsolete("Use PythonCalls.Call")]
        public static object? CallWithContext(CodeContext/*!*/ context, object? func, params object?[] args) {
            return PythonCalls.Call(context, func, args);
        }

        /// <summary>
        /// Supports calling of functions that require an explicit 'this'
        /// Currently, we check if the function object implements the interface
        /// that supports calling with 'this'. If not, the 'this' object is dropped
        /// and a normal call is made.
        /// </summary>
        [Obsolete("Use PythonCalls.Call")]
        public static object? CallWithContextAndThis(CodeContext/*!*/ context, object? func, object? instance, params object?[] args) {
            // drop the 'this' and make the call
            return PythonCalls.Call(context, func, args);
        }

        [Obsolete("Use ObjectOperations instead")]
        public static object? CallWithArgsTupleAndKeywordDictAndContext(CodeContext/*!*/ context, object func, object[] args, string[] names, object argsTuple, object kwDict) {
            IDictionary? kws = kwDict as IDictionary;
            if (kws == null && kwDict != null) throw PythonOps.TypeError("argument after ** must be a dictionary");

            if ((kws == null || kws.Count == 0) && names.Length == 0) {
                List<object?> largs = new List<object?>(args);
                if (argsTuple != null) {
                    foreach (object? arg in PythonOps.GetCollection(argsTuple))
                        largs.Add(arg);
                }
                return PythonCalls.Call(context, func, largs.ToArray());
            } else {
                List<object?> largs;

                if (argsTuple != null && args.Length == names.Length) {
                    if (!(argsTuple is PythonTuple tuple)) tuple = new PythonTuple(DefaultContext.Default, argsTuple);

                    largs = new List<object?>(tuple);
                    largs.AddRange(args);
                } else {
                    largs = new List<object?>(args);
                    if (argsTuple != null) {
                        largs.InsertRange(args.Length - names.Length, PythonTuple.Make(argsTuple));
                    }
                }

                List<string> lnames = new List<string>(names);

                if (kws != null) {
                    IDictionaryEnumerator ide = kws.GetEnumerator();
                    while (ide.MoveNext()) {
                        lnames.Add((string)ide.Key);
                        largs.Add(ide.Value);
                    }
                }

                return PythonCalls.CallWithKeywordArgs(context, func, largs.ToArray(), lnames.ToArray());
            }
        }

        public static void SetAnnotation(
            CodeContext context,
            bool isGlobal,
            string name,
            string source,
            Func<object> evaluator,
            bool stringOnly) {
            PythonDictionary target = isGlobal ? context.GlobalDict : context.Dict;
            if (!target.TryGetValue("__annotate__", out object? annotate)
                || annotate is not AnnotationFunction annotationFunction) {
                annotationFunction = new AnnotationFunction(
                    context,
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    stringOnly);
                target["__annotate__"] = annotationFunction;
            }
            annotationFunction.Add(name, source, evaluator);
            if (stringOnly) {
                target["__annotations__"] = annotationFunction.Evaluate();
            }
        }

        public static void EnsureAnnotationFunction(
            CodeContext context,
            bool stringOnly) {
            PythonDictionary target = context.Dict;
            if (!target.ContainsKey("__annotate__")) {
                target["__annotate__"] = new AnnotationFunction(
                    context,
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    stringOnly);
            }
        }

        public static void FinalizeModuleAnnotations(CodeContext context) {
            PythonDictionary target = context.GlobalDict;
            if (target.TryGetValue("__annotate__", out object? annotate)
                && annotate is AnnotationFunction annotationFunction) {
                target["__annotations__"] = annotationFunction.Evaluate();
            }
        }

        [Obsolete("Use PythonCalls.Call")]
        public static object? CallWithArgsTuple(object func, object?[] args, object argsTuple) {
            if (argsTuple is PythonTuple tp) {
                object?[] nargs = new object[args.Length + tp.__len__()];
                for (int i = 0; i < args.Length; i++) nargs[i] = args[i];
                for (int i = 0; i < tp.__len__(); i++) nargs[i + args.Length] = tp[i];
                return PythonCalls.Call(func, nargs);
            }

            PythonList allArgs = new PythonList(args.Length + 10);
            allArgs.AddRange(args);
            IEnumerator e = PythonOps.GetEnumerator(DefaultContext.Default, argsTuple);
            while (e.MoveNext()) allArgs.AddNoLock(e.Current);

            return PythonCalls.Call(func, allArgs.GetObjectArray());
        }

        public static object GetIndex(CodeContext/*!*/ context, object? o, object? index) {
            if (o == Uninitialized.Instance) {
                throw new UnboundLocalException(
                    "local variable referenced before assignment");
            }
            PythonContext pc = context.LanguageContext;
            return pc.GetIndexSite.Target(pc.GetIndexSite, o, index);
        }

        public static bool TryGetBoundAttr(object? o, string name, out object? ret) {
            return TryGetBoundAttr(DefaultContext.Default, o, name, out ret);
        }

        public static void SetAttr(CodeContext/*!*/ context, object? o, string name, object? value) {
            context.LanguageContext.SetAttr(context, o, name, value);
        }

        public static bool TryGetBoundAttr(CodeContext/*!*/ context, object? o, string name, out object? ret) {
            return DynamicHelpers.GetPythonType(o).TryGetBoundAttr(context, o, name, out ret);
        }

        public static void DeleteAttr(CodeContext/*!*/ context, object? o, string name) {
            if (o is SentinelObject sentinel) {
                sentinel.__delattr__(context, name);
                return;
            }
            context.LanguageContext.DeleteAttr(context, o, name);
        }

        public static object GetContextManagerEnter(
            CodeContext context,
            object manager) {
            return GetContextManagerMethod(context, manager, "__enter__");
        }

        public static object GetContextManagerExit(
            CodeContext context,
            object manager) {
            return GetContextManagerMethod(context, manager, "__exit__");
        }

        private static object GetContextManagerMethod(
            CodeContext context,
            object manager,
            string methodName) {
            if (TryGetBoundAttr(context, manager, methodName, out object? method)) {
                return method!;
            }

            throw TypeError(
                "'{0}' object does not support the context manager protocol (missed {1} method)",
                GetPythonTypeName(manager),
                methodName);
        }

        public static bool HasAttr(CodeContext/*!*/ context, object? o, string name) {
            return TryGetBoundAttr(context, o, name, out _);
        }

        public static object GetBoundAttr(CodeContext/*!*/ context, object? o, string name) {
            if (!DynamicHelpers.GetPythonType(o).TryGetBoundAttr(context, o, name, out object ret)) {
                throw new AttributeErrorException(
                    string.Format(
                        "'{0}' object has no attribute '{1}'",
                        PythonOps.GetPythonTypeName(o),
                        name),
                    name,
                    o);
            }

            return ret;
        }

        public static void ObjectSetAttribute(CodeContext/*!*/ context, object o, string name, object value) {
            if (!DynamicHelpers.GetPythonType(o).TrySetNonCustomMember(context, o, name, value))
                throw AttributeErrorForObjectSetMissingAttribute(o, name);
        }

        public static void ObjectDeleteAttribute(CodeContext/*!*/ context, object o, string name) {
            if (!DynamicHelpers.GetPythonType(o).TryDeleteNonCustomMember(context, o, name)) {
                throw AttributeErrorForMissingOrReadonly(context, DynamicHelpers.GetPythonType(o), name);
            }
        }

        public static object ObjectGetAttribute(CodeContext/*!*/ context, object o, string name) {
            if (DynamicHelpers.GetPythonType(o).TryGetNonCustomMember(context, o, name, out object value)) {
                return value;
            }

            throw PythonOps.AttributeErrorForObjectMissingAttribute(o, name);
        }

        internal static IList<string> GetStringMemberList(IPythonMembersList pyMemList) {
            List<string> res = new List<string>();
            foreach (object? o in pyMemList.GetMemberNames(DefaultContext.Default)) {
                if (o is string) {
                    res.Add((string)o);
                }
            }
            return res;
        }

        public static IList<object?> GetAttrNames(CodeContext/*!*/ context, object? o) {
            if (o is IPythonMembersList pyMemList) {
                return pyMemList.GetMemberNames(context);
            }

            if (o is IMembersList memList) {
                return new PythonList(context, memList.GetMemberNames());
            }

            if (o is IPythonObject po) {
                return po.PythonType.GetMemberNames(context, o);
            }

            PythonList res = DynamicHelpers.GetPythonType(o).GetMemberNames(context, o);

#if FEATURE_COM
            if (o != null && Microsoft.Scripting.ComInterop.ComBinder.IsComObject(o)) {
                foreach (string name in Microsoft.Scripting.ComInterop.ComBinder.GetDynamicMemberNames(o)) {
                    if (!res.Contains(name)) {
                        res.AddNoLock(name);
                    }
                }
            }
#endif
            return res;
        }

        /// <summary>
        /// Called from generated code emitted by NewTypeMaker.
        /// </summary>
        public static void CheckInitializedAttribute(object o, object self, string name) {
            if (o == Uninitialized.Instance) {
                throw new AttributeErrorException(
                    string.Format(
                        "'{0}' object has no attribute '{1}'",
                        PythonOps.GetPythonTypeName(self),
                        name),
                    name,
                    self);
            }
        }

        public static object GetUserSlotValue(CodeContext/*!*/ context, PythonTypeUserDescriptorSlot slot, object instance, PythonType type) {
            return slot.GetValue(context, instance, type);
        }

        /// <summary>
        /// Handles the descriptor protocol for user-defined objects that may implement __get__
        /// </summary>
        public static object GetUserDescriptor(object o, object instance, object context) {
            if (o is IPythonObject) {
                // slow, but only encountred for user defined descriptors.
                PerfTrack.NoteEvent(PerfTrack.Categories.DictInvoke, "__get__");
                if (PythonContext.TryInvokeTernaryOperator(DefaultContext.Default,
                    TernaryOperators.GetDescriptor,
                    o,
                    instance,
                    context,
                    out object ret)) {
                    return ret;
                }
            }

            return o;
        }

        /// <summary>
        /// Handles the descriptor protocol for user-defined objects that may implement __set__
        /// </summary>
        public static bool TrySetUserDescriptor(object o, object instance, object value) {
            // slow, but only encountred for user defined descriptors.
            PerfTrack.NoteEvent(PerfTrack.Categories.DictInvoke, "__set__");

            return PythonContext.TryInvokeTernaryOperator(DefaultContext.Default,
                TernaryOperators.SetDescriptor,
                o,
                instance,
                value,
                out _);
        }

        /// <summary>
        /// Handles the descriptor protocol for user-defined objects that may implement __delete__
        /// </summary>
        public static bool TryDeleteUserDescriptor(object o, object instance) {
            // slow, but only encountred for user defined descriptors.
            PerfTrack.NoteEvent(PerfTrack.Categories.DictInvoke, "__delete__");

            return PythonTypeOps.TryInvokeBinaryOperator(DefaultContext.Default,
                o,
                instance,
                "__delete__",
                out _);
        }

        public static object? Invoke(CodeContext/*!*/ context, object? target, string name) {
            return PythonCalls.Call(context, PythonOps.GetBoundAttr(context, target, name));
        }

        public static object? Invoke(CodeContext/*!*/ context, object? target, string name, object? arg0) {
            return PythonCalls.Call(context, PythonOps.GetBoundAttr(context, target, name), arg0);
        }

        public static object? Invoke(CodeContext/*!*/ context, object? target, string name, object? arg0, object? arg1) {
            return PythonCalls.Call(context, PythonOps.GetBoundAttr(context, target, name), arg0, arg1);
        }

        public static object? Invoke(CodeContext/*!*/ context, object? target, string name, params object?[] args) {
            return PythonCalls.Call(context, PythonOps.GetBoundAttr(context, target, name), args);
        }

#if FEATURE_LCG
        public static Delegate CreateDynamicDelegate(DynamicMethod meth, Type delegateType, object target) {
            // Always close delegate around its own instance of the frame
            return meth.CreateDelegate(delegateType, target);
        }
#endif

        public static double CheckMath(double v) {
            if (double.IsInfinity(v)) {
                throw PythonOps.OverflowError("math range error");
            } else if (double.IsNaN(v)) {
                throw PythonOps.ValueError("math domain error");
            } else {
                return v;
            }
        }

        public static double CheckMath(double input, double output) {
            if (double.IsInfinity(input) && double.IsInfinity(output) ||
                double.IsNaN(input) && double.IsNaN(output)) {
                return output;
            } else {
                return CheckMath(output);
            }
        }

        public static double CheckMath(double in0, double in1, double output) {
            if ((double.IsInfinity(in0) || double.IsInfinity(in1)) && double.IsInfinity(output) ||
                (double.IsNaN(in0) || double.IsNaN(in1)) && double.IsNaN(output)) {
                return output;
            } else {
                return CheckMath(output);
            }
        }

        public static bool IsMappingType(CodeContext/*!*/ context, object? o) {
            if (o is IDictionary
                || o is PythonDictionary
                || o is IDictionary<object, object>
                || o is MappingProxy) {
                return true;
            }

            if ((o is IPythonObject) && PythonOps.TryGetBoundAttr(context, o, "__getitem__", out _)) {
                if (!PythonOps.IsClsVisible(context)) {
                    // in standard Python methods aren't mapping types, therefore
                    // if the user hasn't broken out of that box yet don't treat
                    // them as mapping types.
                    if (o is BuiltinFunction) return false;
                }
                return true;
            }
            return false;
        }

        //  Indexing is 0-based. Need to deal with negative indices
        //  (which mean count backwards from end of sequence)
        //  +---+---+---+---+---+
        //  | a | b | c | d | e |
        //  +---+---+---+---+---+
        //    0   1   2   3   4
        //   -5  -4  -3  -2  -1
        public static int FixSliceIndex(int v, int len) {
            Debug.Assert(len >= 0);
            if (v < 0) v = len + v;
            if (v < 0) return 0;
            if (v > len) return len;
            return v;
        }

        public static long FixSliceIndex(long v, long len) {
            Debug.Assert(len >= 0);
            if (v < 0) v = len + v;
            if (v < 0) return 0;
            if (v > len) return len;
            return v;
        }

        internal static int GetSliceCount(int start, int stop, int step) {
            stop = step > 0 ? Math.Max(stop, start) : Math.Min(stop, start);
            // calculations on int could cause overflow, so using long instead
            return (int)((step > 0 ? ((long)stop - start + step - 1) : ((long)stop - start + step + 1)) / step);
        }

        private static long GetSliceCount(long start, long stop, long step) {
            // ostep can be close long.MaxValue or long.MinValue so unconditional (ostop - ostart + ostep) could overflow
            return step > 0 ? (stop <= start ? 0 : step >= (stop - start) ? 1 : checked(stop - start + step - 1) / step)
                             : (stop >= start ? 0 : step <= (stop - start) ? 1 : checked(stop - start + step + 1) / step);
        }

        internal static void FixSlice(Slice slice, int length, out int ostart, out int ostop, out int ostep) {
            Debug.Assert(length >= 0);

            if (slice.step == null) {
                ostep = 1;
            } else {
                ostep = Converter.ConvertToIndex(slice.step);
                if (ostep == 0) {
                    throw PythonOps.ValueError("step cannot be zero");
                }
            }

            if (slice.start == null) {
                ostart = ostep > 0 ? 0 : length - 1;
            } else {
                ostart = Converter.ConvertToIndex(slice.start);
                if (ostart < 0) {
                    ostart += length;
                    if (ostart < 0) {
                        ostart = ostep > 0 ? 0 : -1;
                    }
                } else if (ostart >= length) {
                    ostart = ostep > 0 ? length : length - 1;
                }
            }

            if (slice.stop == null) {
                ostop = ostep > 0 ? length : -1;
            } else {
                ostop = Converter.ConvertToIndex(slice.stop);
                if (ostop < 0) {
                    ostop += length;
                    if (ostop < 0) {
                        ostop = ostep > 0 ? 0 : -1;
                    }
                } else if (ostop >= length) {
                    ostop = ostep > 0 ? length : length - 1;
                }
            }
        }

        internal static void FixSlice(
            long length, long? start, long? stop, long? step,
            out long ostart, out long ostop, out long ostep, out long ocount
        ) {
            Debug.Assert(length >= 0);

            if (step == null) {
                ostep = 1;
            } else if (step == 0) {
                throw PythonOps.ValueError("step cannot be zero");
            } else {
                ostep = step.Value;
            }

            if (start == null) {
                ostart = ostep > 0 ? 0 : length - 1;
            } else {
                ostart = start.Value;
                if (ostart < 0) {
                    ostart += length;
                    if (ostart < 0) {
                        ostart = ostep > 0 ? 0 : -1;
                    }
                } else if (ostart >= length) {
                    ostart = ostep > 0 ? length : length - 1;
                }
            }

            if (stop == null) {
                ostop = ostep > 0 ? length : -1;
            } else {
                ostop = stop.Value;
                if (ostop < 0) {
                    ostop += length;
                    if (ostop < 0) {
                        ostop = ostep > 0 ? 0 : -1;
                    }
                } else if (ostop >= length) {
                    ostop = ostep > 0 ? length : length - 1;
                }
            }

            ocount = GetSliceCount(ostart, ostop, ostep);
        }

        internal static void FixSlice(Slice slice, BigInteger length, out BigInteger ostart, out BigInteger ostop, out BigInteger ostep) {
            Debug.Assert(length >= 0);

            if (slice.step == null) {
                ostep = 1;
            } else if (TryToIndex(slice.step, out ostep)) {
                if (ostep == 0) {
                    throw PythonOps.ValueError("step cannot be zero");
                }
            } else {
                throw PythonOps.TypeError("slice indices must be integers or None or have an __index__ method");
            }

            if (slice.start == null) {
                ostart = ostep > 0 ? 0 : length - 1;
            } else if (TryToIndex(slice.start, out ostart)) {
                if (ostart < 0) {
                    ostart += length;
                    if (ostart < 0) {
                        ostart = ostep > 0 ? 0 : -1;
                    }
                } else if (ostart >= length) {
                    ostart = ostep > 0 ? length : length - 1;
                }
            } else {
                throw PythonOps.TypeError("slice indices must be integers or None or have an __index__ method");
            }

            if (slice.stop == null) {
                ostop = ostep > 0 ? length : -1;
            } else if (TryToIndex(slice.stop, out ostop)) {
                if (ostop < 0) {
                    ostop += length;
                    if (ostop < 0) {
                        ostop = ostep > 0 ? 0 : -1;
                    }
                } else if (ostop >= length) {
                    ostop = ostep > 0 ? length : length - 1;
                }
            } else {
                throw PythonOps.TypeError("slice indices must be integers or None or have an __index__ method");
            }
        }

        /// <summary>
        /// Maps negative indices to their positive counterparts.
        /// If true is returned, then both start and end are mapped to 0 and len range
        /// (inclusive) and end is not less than start.
        /// </summary>
        internal static bool TryFixSubsequenceIndices(int len, ref int start, ref int end) {
            if (start > len) return false;
            int fixedStart = FixSliceIndex(start, len);
            int fixedEnd = FixSliceIndex(end, len);
            if (fixedEnd < fixedStart) return false;
            start = fixedStart;
            end = fixedEnd;
            return true;
        }

        public static int FixIndex(int v, int len) {
            if (!TryFixIndex(v, len, out int fixedIndex)) {
                throw PythonOps.IndexError("index out of range: {0}", v);
            }
            return fixedIndex;
        }

        internal static bool TryFixIndex(int v, int len, out int res) {
            res = 0;
            if (v < 0) {
                v += len;
                if (v < 0) {
                    return false;
                }
            } else if (v >= len) {
                return false;
            }
            res = v;
            return true;
        }

        public static void InitializeForFinalization(CodeContext/*!*/ context, object newObject) {
            IWeakReferenceable iwr = context.LanguageContext.ConvertToWeakReferenceable(newObject);
            InstanceFinalizer nif = new InstanceFinalizer(context, newObject);
            iwr.SetFinalizer(new WeakRefTracker(iwr, nif, nif));
        }

        public static object? MakeClass(FunctionCode funcCode, Func<CodeContext, PythonTuple, CodeContext> body, CodeContext/*!*/ parentContext, string name, PythonTuple bases, PythonDictionary? keywords, string selfNames, PythonTuple? typeParameters) {
            if (!parentContext.TryLookupBuiltin(
                    "__build_class__",
                    out object? buildClass)
                || buildClass is null) {
                throw new UnboundNameException(
                    "__build_class__ not found",
                    "__build_class__");
            }
            Func<CodeContext, PythonTuple, CodeContext> func = GetClassCode(parentContext, funcCode, body);
            PythonTuple originalBases = bases;

            // Check and normalize bases
            foreach (object? dt in bases) {
                if (dt is TypeGroup) {
                    object?[] newBases = new object[bases.Count];
                    for (int i = 0; i < bases.Count; i++) {
                        if (bases[i] is TypeGroup tc) {
                            if (!tc.TryGetNonGenericType(out Type nonGenericType)) {
                                throw PythonOps.TypeError(
                                    "cannot derive from open generic types {0}",
                                    TypeGroupOps.__repr__(tc));
                            }
                            newBases[i] = DynamicHelpers.GetPythonTypeFromType(nonGenericType);
                        } else {
                            newBases[i] = bases[i];
                        }
                    }
                    bases = PythonTuple.MakeTuple(newBases);
                    break;
                } else if (dt is not null
                    && TryGetBoundAttr(parentContext, dt, "__origin__", out object? origin)
                    && TryGetBoundAttr(parentContext, origin, "_name", out object? originName)
                    && originName is string specialName
                    && specialName is "Final" or "Required" or "NotRequired"
                        or "TypeForm" or "TypeIs" or "ClassVar") {
                    throw PythonOps.TypeError(
                        "Cannot subclass {0}",
                        Repr(parentContext, dt));
                }
                else if (dt is PythonType pt) {
                    if (pt.Equals(PythonType.GetPythonType(typeof(Enum))) || pt.Equals(PythonType.GetPythonType(typeof(Array)))
                    || pt.Equals(PythonType.GetPythonType(typeof(Delegate))) || pt.Equals(PythonType.GetPythonType(typeof(ValueType)))) {
                        // .NET does not allow inheriting from these types
                        throw PythonOps.TypeError("cannot derive from special class '{0}'", pt.FinalSystemType.FullName);
                    }
                }
            }

            // PEP 560 requires __mro_entries__ before metaclass discovery;
            // otherwise function objects with __mro_entries__ contribute the
            // metaclass of the function object instead of their replacement type.
            bases = PythonType.ResolveMroEntries(parentContext, bases);

            // Discover metaclass
            object? metaclass = null;
            if (keywords is not null && keywords.TryGetValueNoMissing("metaclass", out metaclass)) {
                keywords.RemoveDirect("metaclass"); // keyword argument consumed
                if (metaclass is null) {
                    throw TypeError("metaclass cannot be 'None'"); // CPython: 'NoneType' object is not callable
                }
            }

            if (metaclass is not null
                && metaclass is not PythonType
                && TryGetBoundAttr(parentContext, metaclass, "__origin__", out object? metaclassOrigin)
                && metaclassOrigin is PythonType) {
                // Generic aliases are callable through their origin. Class
                // creation must use that origin for metaclass discovery while
                // retaining the alias expression in the declared bases.
                metaclass = metaclassOrigin;
            }

            if (metaclass is null or PythonType) {
                metaclass = PythonType.FindMetaClass((PythonType?)metaclass ?? TypeCache.PythonType, bases);
                if (metaclass == TypeCache.PythonType) {
                    metaclass = null; // enables fasttracks below
                }
            } // else metaclass is expected to be a callable and overrides any inherited metaclass through any bases

            if (keywords is not null
                && keywords.Count != 0
                && (metaclass is null
                    || metaclass is PythonType metaclassValue
                        && !metaclassValue
                            .GetMemberDictionary(parentContext, false)
                            .ContainsKey("__new__"))
                && !HasCustomInitSubclass(parentContext, bases)) {
                throw PythonOps.TypeError(
                    "type.__new__() takes exactly 3 arguments (4 given) while creating '{0}'",
                    name);
            }

            // Prepare classdict
            object? classdict = CallPrepare(parentContext, metaclass, name, bases, keywords);

            // Prepare class context
            // The class context is like the parent context but with its own attribute dict.
            // Or another way: the class context is like the local context of the class lambda but without the __class__ variable.
            PythonDictionary attrdict = CreateAttributeDictionary(parentContext, classdict);
            var classContext = new CodeContext(attrdict, parentContext.ModuleContext);

            // Call class body lambda
            CodeContext localContext = func(classContext, typeParameters ?? PythonTuple.EMPTY);
            PythonDictionary vars = localContext.Dict;
            if (vars.TryGetValue("__shadowed_type_params__", out object? shadowedStorage)
                && shadowedStorage is PythonDictionary shadowedTypeParameters) {
                foreach (var pair in shadowedTypeParameters) {
                    vars[pair.Key] = pair.Value;
                    if (classdict is PythonDictionary classDictionary) {
                        classDictionary[pair.Key] = pair.Value;
                    }
                }
                vars.Remove("__shadowed_type_params__");
                if (classdict is PythonDictionary preparedClassDictionary) {
                    preparedClassDictionary.Remove("__shadowed_type_params__");
                }
            }
            if (!PythonOps.EqualRetBool(originalBases, bases)) {
                vars["__orig_bases__"] = originalBases;
            }
            PythonTuple declaredBases = vars.TryGetValue("__orig_bases__", out object? declared)
                && declared is PythonTuple declaredTuple
                    ? declaredTuple
                    : originalBases;
            if (vars.TryGetValue("__type_params__", out object? typeParameterObject)
                && typeParameterObject is PythonTuple declaredTypeParameters
                && declaredTypeParameters.Count != 0) {
                declaredBases = PythonTuple.MakeTuple(declaredBases
                    .Select(item => GenericAlias.RemapTypeParameters(
                        item,
                        declaredTypeParameters))
                    .ToArray());
                vars["__orig_bases__"] = declaredBases;
            }
            PythonTuple inferredParameters = InferTypeParameters(declaredBases);
            if (vars.TryGetValue("__type_params__", out typeParameterObject)
                && typeParameterObject is PythonTuple actualTypeParameters
                && actualTypeParameters.Count != 0) {
                foreach (object? parameter in inferredParameters) {
                    if (!actualTypeParameters.Any(declared =>
                            TypeParametersMatch(declared, parameter))) {
                        throw PythonOps.TypeError(
                            "Cannot use traditional type variables together with type parameters");
                    }
                }
            }

            // Fasttrack for metaclass == `type`
            if (metaclass is null) {
                // this makes sure that object is a base
                if (bases.Count == 0) {
                    bases = PythonTuple.MakeTuple(TypeCache.Object);
                }

                object? createdType = PythonType.__new__(
                    parentContext,
                    TypeCache.PythonType,
                    name,
                    bases,
                    vars,
                    selfNames,
                    keywords)!;
                BindClassOwners(parentContext, createdType, vars, typeParameters);
                return createdType;
            }

            // Dispatch to the metaclass to do class creation and initialization
            // metaclass could be simply a callable, eg:
            // >>> def foo(*args): print(args)
            // >>> class bar(metaclass=foo): pass
            // calls our function...
            PythonContext pc = parentContext.LanguageContext;

            if (metaclass is PythonType metaclassType) {
                PythonDictionary namespaceDict = classdict as PythonDictionary ?? attrdict;
                if (!metaclassType.TryResolveSlot(parentContext, "__new__", out PythonTypeSlot newSlot)
                    || !newSlot.TryGetValue(parentContext, null, metaclassType, out object newCallable)) {
                    throw PythonOps.TypeError("metaclass {0} has no __new__", metaclassType.Name);
                }
                if (newCallable is staticmethod staticNew) {
                    newCallable = staticNew._func;
                }
                object? created = CallWithNamedArguments(
                    parentContext,
                    newCallable,
                    new object[] { metaclassType, name, bases, namespaceDict },
                    keywords ?? MakeEmptyDict());
                if (created is null) {
                    return null;
                }

                if (PythonOps.IsInstance(parentContext, created, metaclassType)
                    && metaclassType.TryResolveSlot(parentContext, "__init__", out PythonTypeSlot initSlot)
                    && initSlot.TryGetValue(parentContext, null, metaclassType, out object initCallable)) {
                    CallWithNamedArguments(
                        parentContext,
                        initCallable,
                        new object[] { created, name, bases, namespaceDict },
                        keywords ?? MakeEmptyDict());
                }

                VerifyClassCell(parentContext, created, name, vars);
                if (created is PythonType createdType && createdType.BaseTypes.Count == 0) {
                    createdType.BaseTypes.Add(TypeCache.Object);
                }
                BindClassOwners(parentContext, created, vars, typeParameters);
                return created;
            }

            object? obj = pc.MetaClassCallSite.Target(
                pc.MetaClassCallSite,
                parentContext,
                metaclass,
                name,
                bases,
                classdict ?? attrdict,
                keywords ?? MakeEmptyDict());

            // If __class__ is used, verify that it has been set
            VerifyClassCell(parentContext, obj, name, vars);

            // Ensure the class derives from `object`
            if (obj is PythonType newType && newType.BaseTypes.Count == 0) {
                newType.BaseTypes.Add(TypeCache.Object);
            }

            BindClassOwners(parentContext, obj, vars, typeParameters);
            return obj;
            // ------------------------------------------------------------------------

            static object? CallWithNamedArguments(
                CodeContext context,
                object callable,
                object?[] positional,
                PythonDictionary keywords) {
                if (keywords.Count == 0) {
                    return PythonCalls.Call(context, callable, positional);
                }

                var arguments = new Argument[positional.Length + keywords.Count];
                for (int i = 0; i < positional.Length; i++) {
                    arguments[i] = Argument.Simple;
                }
                int index = positional.Length;
                var keywordValues = new object?[keywords.Count];
                int valueIndex = 0;
                foreach (KeyValuePair<object, object> keyword in keywords) {
                    arguments[index++] = new Argument(
                        keyword.Key as string
                        ?? throw PythonOps.TypeError("keywords must be strings"));
                    keywordValues[valueIndex++] = keyword.Value;
                }

                PythonInvokeBinder binder = context.LanguageContext.Invoke(
                    new CallSignature(arguments));
                var operands = new List<Expression> {
                    Expression.Constant(context, typeof(CodeContext)),
                    Expression.Constant(callable, typeof(object))
                };
                foreach (object? value in positional) {
                    operands.Add(Expression.Constant(value, typeof(object)));
                }
                foreach (object? value in keywordValues) {
                    operands.Add(Expression.Constant(value, typeof(object)));
                }

                return Expression.Lambda<Func<object?>>(
                    Expression.Convert(
                        Expression.Dynamic(binder, typeof(object), operands),
                        typeof(object)))
                    .Compile()();
            }

            static bool HasCustomInitSubclass(CodeContext context, PythonTuple bases) {
                TypeCache.Object.TryResolveSlot(
                    context,
                    "__init_subclass__",
                    out PythonTypeSlot objectSlot);
                foreach (object baseObject in bases) {
                    if (baseObject is not PythonType baseType) continue;
                    foreach (PythonType candidateType in baseType.ResolutionOrder) {
                        if (candidateType.TryResolveSlot(
                                context,
                                "__init_subclass__",
                                out PythonTypeSlot candidate)
                            && !ReferenceEquals(candidate, objectSlot)) {
                            return true;
                        }
                    }
                }
                return false;
            }

            static Func<CodeContext, PythonTuple, CodeContext> GetClassCode(CodeContext/*!*/ context, FunctionCode funcCode, Func<CodeContext, PythonTuple, CodeContext> body) {
                if (body == null) {
                    // Target is read only once, since switching tracing on or off on another thread may reset it to null at any time
                    // (see FunctionCode.UpdateDelegate). If it is null, compile and use the delegate that compilation returns.
                    Delegate? target = funcCode.Target;
                    if (target is null) {
                        target = funcCode.UpdateDelegate(context.LanguageContext, true);
                    }
                    return target switch {
                        Func<CodeContext, PythonTuple, CodeContext> classBody => classBody,
                        Func<CodeContext, CodeContext> classBody =>
                            (classContext, _) => classBody(classContext),
                        _ => throw PythonOps.TypeError(
                            "invalid class body delegate type '{0}'",
                            target.GetType().FullName)
                    };
                } else {
                    if (funcCode.Target == null) {
                        funcCode._normalDelegate = body;
                        funcCode.PublishTarget(context.LanguageContext, tracing: false, body);
                    }
                    return body;
                }
            }

            static object? CallPrepare(CodeContext/*!*/ context, object? meta, string name, PythonTuple bases, PythonDictionary? keywords) {
                if (meta is null) return null; // fasttrack for meta == `type`

                // if available, call the __prepare__ method to get the classdict (PEP 3115)
                object? prepareFunc = null;
                if (meta is PythonType metatype) {
                    if (metatype.TryResolveSlot(context, "__prepare__", out PythonTypeSlot pts)) {
                        bool ok = pts.TryGetValue(context, null, metatype, out prepareFunc);
                        Debug.Assert(ok);
                    }
                } else if (!TryGetBoundAttr(context, meta, "__prepare__", out prepareFunc)) {
                    prepareFunc = null;
                }

                object? classdict = null;
                if (prepareFunc is not null) {
                    if (keywords is null || keywords.Count == 0) {
                        classdict = PythonCalls.Call(context, prepareFunc, name, bases);
                    } else {
                        var args = new object[] { name, bases };
                        classdict = PythonCalls.CallWithKeywordArgs(context, prepareFunc, args, keywords);
                    }
                    if (!PythonOps.IsMappingType(context, classdict)) {
                        string metaName = meta is PythonType metaType
                            ? metaType.Name
                            : "<metaclass>";
                        throw PythonOps.TypeErrorForBadInstance(
                            metaName + ".__prepare__() must return a mapping, not {0}",
                            classdict);
                    }
                }

                return classdict;
            }

            static PythonDictionary CreateAttributeDictionary(CodeContext parentContext, object? classdict) {
                PythonDictionary attrdict;
                if (parentContext.Dict._storage is RuntimeVariablesDictionaryStorage parentStorage) {
                    // If the parent context dict is backed by RuntimeVariablesDictionaryStorage,
                    // the class context dict also has to be backed by RuntimeVariablesDictionaryStorage so that the closure is preserved.
                    DictionaryStorage attrStorage = classdict switch {
                        null =>
                            new CommonDictionaryStorage(),
                        PythonDictionary pydict when pydict.GetType() == typeof(PythonDictionary) =>
                            pydict._storage.AsMutable(ref pydict._storage),
                        var backing =>
                            new ObjectAttributesAdapter(parentContext, backing)
                    };
                    attrdict = new PythonDictionary(new RuntimeVariablesDictionaryStorage(parentStorage, attrStorage));
#if DEBUG
                    Debug.Assert(attrStorage.IsMutable);
#endif
                } else {
                    // Otherwise a standard dict suffices.
                    if (classdict is null) {
                        attrdict = new PythonDictionary(new CommonDictionaryStorage());
                    } else if (classdict is PythonDictionary pydict && pydict.GetType() == typeof(PythonDictionary)) {
                        pydict._storage.AsMutable(ref pydict._storage);
                        attrdict = pydict;
                    } else {
                        attrdict = PythonDictionary.MakeDictFromIAC(parentContext, classdict);
                    }
#if DEBUG
                    Debug.Assert(attrdict._storage.IsMutable);
#endif
                }
                return attrdict;
            }

            static void VerifyClassCell(CodeContext parentContext, object? obj, string name, PythonDictionary vars) {
                if (vars._storage is RuntimeVariablesDictionaryStorage storage) {
                    int pos = Array.IndexOf(storage.Names, "__class__", storage.NumFreeVars, storage.Names.Length - storage.NumFreeVars);
                    if (pos >= 0) {
                        ClosureCell classCell = storage.GetCell(pos);
                        if (!ReferenceEquals(classCell.Value, obj)) {
                            if (classCell.Value == Uninitialized.Instance) {
                                if (obj is not null) {
                                    // Python 3.8: RuntimeError
                                    Warn(parentContext, PythonExceptions.DeprecationWarning,
                                        "__class__ not set defining '{0}' as {1}. Was __classcell__ propagated to type.__new__?", name, Repr(parentContext, obj));
                                }
                                classCell.Value = obj; // Fill in the cell, since type.__new__ didn't do it
                            } else {
                                throw TypeError("__class__ set to {2} defining '{0}' as {1}", name, Repr(parentContext, obj), Repr(parentContext, classCell.Value));
                            }
                        }
                    }
                }
            }

            static void BindClassOwners(
                CodeContext context,
                object? created,
                PythonDictionary vars,
                PythonTuple? typeParameters) {
                if (created is null) return;
                string[] typeParameterNames = typeParameters is null
                    ? []
                    : GetTypeParameterNames(context, typeParameters);
                foreach (object? value in vars.Values) {
                    if (value is TypeAliasObject alias) {
                        alias.SetClassOwner(created);
                    } else if (value is AnnotationFunction classAnnotate) {
                        classAnnotate.SetCapturedLocals(vars);
                        classAnnotate.MarkClassAnnotation();
                        if (typeParameters is not null) {
                            classAnnotate.SetClassTypeParameters(
                                typeParameterNames,
                                typeParameters);
                        }
                    } else if (value is PythonFunction function) {
                        if (function.__annotate__ is AnnotationFunction annotationFunction) {
                            annotationFunction.SetClassOwner(created);
                            if (typeParameters is not null) {
                                annotationFunction.SetEnclosingTypeParameters(
                                    typeParameters);
                            }
                        }
                        SetTypeParameterOwner(
                            context,
                            function.__type_params__,
                            created);
                    }
                }
                SetTypeParameterOwner(context, typeParameters, created);
            }

            static string[] GetTypeParameterNames(
                CodeContext context,
                PythonTuple typeParameters) {
                var names = new string[typeParameters.Count];
                for (int i = 0; i < typeParameters.Count; i++) {
                    names[i] = TryGetBoundAttr(
                            context,
                            typeParameters[i],
                            "__name__",
                            out object? name)
                        && name is string parameterName
                            ? parameterName
                            : string.Empty;
                }
                return names;
            }

            static void SetTypeParameterOwner(
                CodeContext context,
                PythonTuple? typeParameters,
                object owner) {
                if (typeParameters is null) return;
                foreach (object? parameter in typeParameters) {
                    foreach (string thunkName in new[] {
                        "_bound_thunk",
                        "_constraints_thunk",
                        "_default_thunk"
                    }) {
                        if (TryGetBoundAttr(
                                context,
                                parameter,
                                thunkName,
                                out object? thunk)
                            && thunk is TypeParameterExpression expression) {
                            expression.SetClassOwner(owner);
                        }
                    }
                }
            }
        }

        public static void RaiseAssertionError(CodeContext context) {
            PythonDictionary builtins = context.GetBuiltinsDict() ?? context.LanguageContext.BuiltinModuleDict;

            if (builtins._storage.TryGetValue("AssertionError", out object? obj)) {
                if (obj is PythonType type) {
                    throw PythonOps.CreateThrowable(type);
                }
                throw PythonOps.CreateThrowable(DynamicHelpers.GetPythonType(obj));
            }

            throw PythonOps.AssertionError("");
        }


        /// <summary>
        /// Python runtime helper for raising assertions. Used by AssertStatement.
        /// </summary>
        /// <param name="msg">Object representing the assertion message</param>
        public static void RaiseAssertionError(CodeContext context, object msg) {
            PythonDictionary builtins = context.GetBuiltinsDict() ?? context.LanguageContext.BuiltinModuleDict;

            if (builtins._storage.TryGetValue("AssertionError", out object? obj)) {
                if (obj is PythonType type) {
                    throw PythonOps.CreateThrowable(type, msg);
                }
                throw PythonOps.CreateThrowable(DynamicHelpers.GetPythonType(obj), msg);
            }

            throw PythonOps.AssertionError("{0}", msg);
        }

        /// <summary>
        /// Python runtime helper to create a populated instance of Python List object.
        /// </summary>
        internal static PythonList MakeList(params object[] items) {
            return new PythonList(items);
        }

        /// <summary>
        /// Python runtime helper to create a populated instance of Python List object w/o
        /// copying the array contents.
        /// </summary>
        [NoSideEffects]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static PythonList MakeListNoCopy(params object[] items) {
            return PythonList.FromArrayNoCopy(items);
        }

        /// <summary>
        /// Python runtime helper to create an instance of Python List object.
        ///
        /// List has the initial provided capacity.
        /// </summary>
        [NoSideEffects]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static PythonList MakeEmptyList() {
            return new PythonList();
        }

        /// <summary>
        /// Python runtime helper to create an instance of Tuple
        /// </summary>
        /// <param name="items"></param>
        /// <returns></returns>
        [NoSideEffects]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static PythonTuple MakeTuple(params object[] items) {
            return PythonTuple.MakeTuple(items);
        }

        /// <summary>
        /// Python runtime helper to create an instance of Tuple
        /// </summary>
        /// <param name="items"></param>
        [NoSideEffects]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static PythonTuple MakeTupleFromSequence(object items) {
            return PythonTuple.Make(items);
        }

        /// <summary>
        /// Python runtime helper to create an instance of an empty Tuple
        /// </summary>
        [NoSideEffects]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static PythonTuple MakeEmptyTuple() {
            return PythonTuple.MakeTuple();
        }

        /// <summary>
        /// DICT_MERGE
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static void DictMerge(CodeContext context, PythonDictionary dict, object? item) {
            DictMergeWorker(context, dict, item, null);
        }

        public static void DictMergeNamed(CodeContext context, PythonDictionary dict, object? item, object function) {
            DictMergeWorker(context, dict, item, function);
        }

        private static void DictMergeWorker(CodeContext context, PythonDictionary dict, object? item, object? function) {
            if (item is PythonDictionary pyDict && !pyDict.TreatAsMapping) {
                foreach (KeyValuePair<object?, object?> kvp in pyDict._storage.GetItems()) {
                    DictMergeOneWorker(context, dict, kvp.Key, kvp.Value, function);
                }
                return;
            }

            // call dict.keys()
            if (!PythonTypeOps.TryInvokeUnaryOperator(context, item, "keys", out object keys)) {
                throw TypeError($"'{PythonOps.GetPythonTypeName(item)}' object is not a mapping");
            }

            // enumerate the keys getting their values
            IEnumerator enumerator = GetEnumerator(keys);
            while (enumerator.MoveNext()) {
                object? key = enumerator.Current;
                object? value = PythonOps.GetIndex(context, item, key);
                DictMergeOneWorker(context, dict, key, value, function);
            }
        }

        /// <summary>
        /// Like DictMerge but for a single key/value element
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static void DictMergeOne(CodeContext context, PythonDictionary dict, object? key, object? value) {
            DictMergeOneWorker(context, dict, key, value, null);
        }

        public static void DictMergeOneNamed(CodeContext context, PythonDictionary dict, object? key, object? value, object function) {
            DictMergeOneWorker(context, dict, key, value, function);
        }

        private static void DictMergeOneWorker(CodeContext context, PythonDictionary dict, object? key, object? value, object? function) {
            if (dict.ContainsKey(key) && (key is string || key is Extensible<string>)) {
                string? functionName = (function as PythonFunction)?.ErrorName;
                throw TypeError(
                    functionName is null
                        ? $"function got multiple values for keyword argument '{key}'"
                        : $"{functionName}() got multiple values for keyword argument '{key}'");
            }
            dict[key] = value;
        }

        /// <summary>
        /// DICT_UPDATE
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static void DictUpdate(CodeContext context, PythonDictionary dict, object? item) {
            if (item is PythonDictionary pyDict && !pyDict.TreatAsMapping) {
                pyDict._storage.CopyTo(ref dict._storage);
                return;
            }

            // call dict.keys()
            if (!PythonTypeOps.TryInvokeUnaryOperator(context, item, "keys", out object keys)) {
                throw TypeError($"'{PythonOps.GetPythonTypeName(item)}' object is not a mapping");
            }

            // enumerate the keys getting their values
            IEnumerator enumerator = GetEnumerator(keys);
            while (enumerator.MoveNext()) {
                object? o = enumerator.Current;
                dict[o] = PythonOps.GetIndex(context, item, o);
            }
        }

        /// <summary>
        /// LIST_APPEND
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static void ListAppend(PythonList list, object? o) => list.AddNoLock(o);

        /// <summary>
        /// LIST_EXTEND
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static void ListExtend(PythonList list, object? o) => list.extend(DefaultContext.Default, o);

        /// <summary>
        /// LIST_TO_TUPLE
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static PythonTuple ListToTuple(PythonList list) => new PythonTuple(DefaultContext.Default, list);

        /// <summary>
        /// SET_ADD
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static void SetAdd(SetCollection set, object? o) => set.add(o);

        /// <summary>
        /// SET_UPDATE
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static void SetUpdate(SetCollection set, object? o) => set.update(o);

        /// <summary>
        /// Python Runtime Helper for enumerator unpacking (tuple assignments, ...)
        /// Creates enumerator from the input parameter e, and then extracts
        /// expected number of values, returning them as array
        ///
        /// If the input is a Python tuple returns the tuples underlying data array.  Callers
        /// should not mutate the resulting tuple.
        /// </summary>
        /// <param name="context">The code context of the AST getting enumerator values.</param>
        /// <param name="e">object to enumerate</param>
        /// <param name="expected">expected number of objects to extract from the enumerator</param>
        /// <returns>
        /// array of objects (.Lengh == expected) if exactly expected objects are in the enumerator.
        /// Otherwise throws exception
        /// </returns>
        [LightThrowing]
        public static object GetEnumeratorValues(CodeContext/*!*/ context, object? e, int expected, int argcntafter) {
            if (e != null && e.GetType() == typeof(PythonTuple)) {
                // fast path for tuples, avoid enumerating & copying the tuple.
                return GetEnumeratorValuesFromTuple((PythonTuple)e, expected, argcntafter);
            }

            IEnumerator ie = PythonOps.GetEnumerator(context, e);

            if (argcntafter == -1) {
                int count = 0;
                object?[] values = new object?[expected];

                while (count < expected) {
                    if (!ie.MoveNext()) {
                        return LightExceptions.Throw(PythonOps.ValueErrorForUnpackMismatch(expected, argcntafter, count));
                    }
                    values[count] = ie.Current;
                    count++;
                }

                if (ie.MoveNext()) {
                    return LightExceptions.Throw(PythonOps.ValueErrorForUnpackMismatch(expected, argcntafter, count + 1));
                }

                return values;
            }

            return OneTimeIEnumerableFromEnumerator(ie).ToArray();

            static IEnumerable<object?> OneTimeIEnumerableFromEnumerator(IEnumerator ie) {
                while (ie.MoveNext()) {
                    yield return ie.Current;
                }
            }
        }

        [LightThrowing]
        public static object GetEnumeratorValuesNoComplexSets(CodeContext/*!*/ context, object? e, int expected, int argcntafter) {
            if (e != null && e.GetType() == typeof(PythonList)) {
                // fast path for lists, avoid enumerating & copying the list.
                return GetEnumeratorValuesFromList((PythonList)e, expected, argcntafter);
            }

            return GetEnumeratorValues(context, e, expected, argcntafter);
        }

        [LightThrowing]
        private static object GetEnumeratorValuesFromTuple(PythonTuple pythonTuple, int expected, int argcntafter) {
            if (argcntafter == -1) {
                if (pythonTuple.Count == expected) {
                    return pythonTuple._data;
                }
            } else {
                if (pythonTuple.Count >= expected + argcntafter) {
                    return pythonTuple._data;
                }
            }

            return LightExceptions.Throw(PythonOps.ValueErrorForUnpackMismatch(expected, argcntafter, pythonTuple.Count));
        }

        [LightThrowing]
        private static object GetEnumeratorValuesFromList(PythonList list, int expected, int argcntafter) {
            if (argcntafter == -1) {
                if (list._size == expected) {
                    return list._data;
                }
            } else {
                if (list._size >= expected + argcntafter) {
                    return list._data;
                }
            }

            return LightExceptions.Throw(PythonOps.ValueErrorForUnpackMismatch(expected, argcntafter, list._size));
        }

        [LightThrowing]
        public static object UnpackIterable(CodeContext/*!*/ context, object e, int expected, int argcntafter) {
            object enumeratorValues;
            // Don't use GetEnumeratorValuesNoComplexSets since it returns the underlying object[]
            // which may be larger than the actual list.
            if (e is PythonList l && l.GetType() == typeof(PythonList) && l._size == l._data.Length) {
                // fast path for lists, avoid enumerating & copying the list.
                enumeratorValues = GetEnumeratorValuesFromList(l, expected, argcntafter);
            } else {
                enumeratorValues = GetEnumeratorValues(context, e, expected, argcntafter);
            }

            if (argcntafter == -1 || LightExceptions.IsLightException(enumeratorValues)) return enumeratorValues;

            Debug.Assert(enumeratorValues is object[]);

            var list = new PythonList((object[])enumeratorValues);

            if (list._size < expected + argcntafter) return LightExceptions.Throw(PythonOps.ValueErrorForUnpackMismatch(expected, argcntafter, list._size));

            var newValues = new object?[expected + argcntafter + 1];

            for (var i = 0; i < expected; i++) {
                newValues[i] = list.pop(0);
            }

            newValues[expected] = list;

            for (var i = argcntafter; i > 0; i--) {
                newValues[expected + i] = list.pop();
            }

            return newValues;
        }

        /// <summary>
        /// Python runtime helper to create instance of Slice object
        /// </summary>
        /// <param name="start">Start of the slice.</param>
        /// <param name="stop">End of the slice.</param>
        /// <param name="step">Step of the slice.</param>
        /// <returns>Slice</returns>
        public static Slice MakeSlice(object start, object stop, object step) {
            return new Slice(start, stop, step);
        }

        #region Standard I/O support

        internal static void Write(CodeContext/*!*/ context, object f, string text) {
            PythonContext pc = context.LanguageContext;

            if (f == null) {
                f = pc.SystemStandardOut;
            }
            if (f == null || f == Uninitialized.Instance) {
                throw PythonOps.RuntimeError("lost sys.stdout");
            }

            if (f is PythonIOModule._IOBase pf) {
                // avoid spinning up a site in the normal case
                pf.write(context, text);
                return;
            }

            pc.WriteCallSite.Target(
                pc.WriteCallSite,
                context,
                GetBoundAttr(context, f, "write"),
                text
            );
        }

        private static object? ReadLine(CodeContext/*!*/ context, object f) {
            if (f == null || f == Uninitialized.Instance) throw PythonOps.RuntimeError("lost sys.std_in");
            return PythonOps.Invoke(context, f, "readline");
        }

        // used by Ironclad
        public static void PrintWithDest(CodeContext/*!*/ context, object dest, object o)
            => PrintWithDestHelper(context, dest, o, noNewLine: false, flush: false);

        internal static void PrintWithDestNoNewline(CodeContext/*!*/ context, object dest, object o, bool flush = false)
            => PrintWithDestHelper(context, dest, o, noNewLine: true, flush: flush);

        private static void PrintWithDestHelper(CodeContext/*!*/ context, object dest, object o, bool noNewLine, bool flush) {
            Write(context, dest, ToString(context, o));
            if (!noNewLine) Write(context, dest, "\n");

            if (flush) {
                if (dest is PythonIOModule._IOBase pf) {
                    pf.flush(context);
                } else if (TryGetBoundAttr(context, dest, "flush", out object? flushAttr)) {
                    PythonCalls.Call(context, flushAttr);
                }
            }
        }

        internal static object? ReadLineFromSrc(CodeContext/*!*/ context, object src) {
            return ReadLine(context, src);
        }

        /// <summary>
        /// Prints newline into default standard output
        /// </summary>
        internal static void PrintNewline(CodeContext/*!*/ context) {
            PrintNewlineWithDest(context, context.LanguageContext.SystemStandardOut);
        }

        /// <summary>
        /// Prints newline into specified destination
        /// </summary>
        internal static void PrintNewlineWithDest(CodeContext/*!*/ context, object dest) {
            PythonOps.Write(context, dest, "\n");
        }

        /// <summary>
        /// Called from generated code when we are supposed to print an expression value
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static void PrintExpressionValue(CodeContext/*!*/ context, object? value) {
            if (value is null) return;
            PythonContext pc = context.LanguageContext;
            object dispHook = pc.GetSystemStateValue("displayhook");
            pc.CallWithContext(context, dispHook, value);
        }

        internal static void PrintException(CodeContext/*!*/ context, Exception/*!*/ exception, object? console = null) {
            PythonContext pc = context.LanguageContext;
            PythonTuple exInfo = GetExceptionInfoLocal(context, exception);
            pc.SetSystemStateValue("last_type", exInfo[0]);
            pc.SetSystemStateValue("last_value", exInfo[1]);
            pc.SetSystemStateValue("last_traceback", exInfo[2]);

            object exceptHook = pc.GetSystemStateValue("excepthook");
            if (exceptHook is BuiltinFunction bf && bf.DeclaringType == typeof(SysModule) && bf.Name == "excepthook") {
                // builtin except hook
                if (console is IConsole con) {
                    // display it to the console which may do nice coloring
                    con.WriteLine(pc.FormatException(exception), Style.Error);
                } else {
                    PrintWithDest(context, pc.SystemStandardError, pc.FormatException(exception));
                }
            } else {
                // user defined except hook
                try {
                    PythonCalls.Call(context, exceptHook, exInfo[0], exInfo[1], exInfo[2]);
                } catch (Exception e) {
                    PrintWithDest(context, pc.SystemStandardError, "Error in sys.excepthook:");
                    PrintWithDest(context, pc.SystemStandardError, pc.FormatException(e));
                    PrintNewlineWithDest(context, pc.SystemStandardError);

                    PrintWithDest(context, pc.SystemStandardError, "Original exception was:");
                    PrintWithDest(context, pc.SystemStandardError, pc.FormatException(exception));
                }
            }
        }

        #endregion

        #region Import support

        /// <summary>
        /// Called from generated code for:
        ///
        /// import spam.eggs
        /// </summary>
        [ProfilerTreatsAsExternal, LightThrowing]
        public static object ImportTop(CodeContext/*!*/ context, string fullName, int level) {
            return Importer.ImportLightThrow(context, fullName, null, level);
        }

        public static object LazyImportTop(CodeContext context, string fullName, int level) {
            if (!SysModule.ShouldUseExplicitLazyImport(
                    context,
                    fullName,
                    null!)) {
                return ImportTop(context, fullName, level);
            }
            SysModule.TrackLazyModule(context, fullName);
            return new LazyImport(fullName, null, level, context.GlobalDict);
        }

        public static object ImportTopOrLazy(
            CodeContext context,
            string fullName,
            int level) {
            return SysModule.ShouldImportLazily(
                    context,
                    fullName,
                    null!,
                    moduleLevel: true)
                ? LazyImportTop(context, fullName, level)
                : ImportTop(context, fullName, level);
        }

        public static object LazyImportBottom(CodeContext context, string fullName, int level) {
            if (!SysModule.ShouldUseExplicitLazyImport(
                    context,
                    fullName,
                    null!)) {
                return ImportBottom(context, fullName, level);
            }
            SysModule.TrackLazyModule(context, fullName);
            return new LazyImport(
                fullName,
                null,
                level,
                context.GlobalDict,
                bottom: true);
        }

        public static object ImportBottomOrLazy(
            CodeContext context,
            string fullName,
            int level) {
            return SysModule.ShouldImportLazily(
                    context,
                    fullName,
                    null!,
                    moduleLevel: true)
                ? LazyImportBottom(context, fullName, level)
                : ImportBottom(context, fullName, level);
        }

        public static object LazyImportFrom(
            CodeContext context,
            string moduleName,
            string memberName,
            int level) {
            if (!SysModule.ShouldUseExplicitLazyImport(
                    context,
                    moduleName,
                    PythonTuple.MakeTuple(memberName))) {
                return ImportFrom(
                    context,
                    ImportWithNames(
                        context,
                        moduleName,
                        new[] { memberName },
                        level),
                    memberName);
            }

            if (LazyImportFromIsLoadedAttribute(
                    context,
                    moduleName,
                    memberName,
                    level)) {
                return ImportFrom(
                    context,
                    ImportWithNames(
                        context,
                        moduleName,
                        new[] { memberName },
                        level),
                    memberName);
            }
            SysModule.TrackLazyModule(context, moduleName + "." + memberName);
            return new LazyImportMember(
                moduleName,
                memberName,
                level,
                context.GlobalDict);
        }

        private static bool LazyImportFromIsLoadedAttribute(
            CodeContext context,
            string moduleName,
            string memberName,
            int level) {
            string parentName = ResolveImportParentName(context, moduleName, level);
            if (parentName.Length == 0) return false;

            if (context.LanguageContext.SystemStateModules.TryGetValue(
                    parentName,
                    out object? loaded)
                && loaded is PythonModule parentModule
                && parentModule.__dict__.TryGetValue(
                    memberName,
                    out object? member)) {
                return member is not PythonModule
                    && member is not NamespaceTracker
                    && member is not LazyImport;
            }
            return false;
        }

        private static string ResolveImportParentName(
            CodeContext context,
            string moduleName,
            int level) {
            if (level == 0) {
                return moduleName;
            }

            string package =
                context.GlobalDict.TryGetValue("__package__", out object value)
                    && value is string packageName
                    ? packageName
                    : context.GlobalDict.TryGetValue("__name__", out value)
                        && value is string moduleCurrent
                        ? moduleCurrent
                        : string.Empty;
            string[] packageParts = package.Split(
                new[] { '.' },
                StringSplitOptions.RemoveEmptyEntries);
            int keep = Math.Max(0, packageParts.Length - Math.Max(0, level - 1));
            string parent = string.Join(".", packageParts, 0, keep);
            string relative = moduleName.Trim('.');
            return relative.Length == 0
                ? parent
                : parent.Length == 0
                    ? relative
                    : parent + "." + relative;
        }

        public static object ImportFromOrLazy(
            CodeContext context,
            string moduleName,
            string memberName,
            int level) {
            return SysModule.ShouldImportLazily(
                    context,
                    moduleName,
                    PythonTuple.MakeTuple(memberName),
                    moduleLevel: true)
                ? LazyImportFrom(context, moduleName, memberName, level)
                : ImportFrom(
                    context,
                    ImportWithNames(context, moduleName, new[] { memberName }, level),
                    memberName);
        }

        public static object? ResolveLazyImport(CodeContext context, object? value)
            => value is LazyImport lazyImport
                ? lazyImport.resolve(context)
                : value;

        /// <summary>
        /// Python helper method called from generated code for:
        ///
        /// import spam.eggs as ham
        /// </summary>
        [ProfilerTreatsAsExternal, LightThrowing]
        public static object ImportBottom(CodeContext/*!*/ context, string fullName, int level) {
            object module = Importer.ImportLightThrow(context, fullName, null, level);

            if (!LightExceptions.IsLightException(module) && fullName.Contains('.')) {
                // Extract bottom from the imported module chain
                string[] parts = fullName.Split('.');

                for (int i = 1; i < parts.Length; i++) {
                    module = PythonOps.GetBoundAttr(context, module, parts[i]);
                }
            }
            return module;
        }

        /// <summary>
        /// Called from generated code for:
        ///
        /// from spam import eggs1, eggs2
        /// </summary>
        [ProfilerTreatsAsExternal, LightThrowing]
        public static object ImportWithNames(CodeContext/*!*/ context, string fullName, string[] names, int level) {
            return Importer.ImportLightThrow(context, fullName, PythonTuple.MakeTuple(names), level);
        }


        /// <summary>
        /// Imports one element from the module in the context of:
        ///
        /// from module import a, b, c, d
        ///
        /// Called repeatedly for all elements being imported (a, b, c, d above)
        /// </summary>
        public static object ImportFrom(CodeContext/*!*/ context, object module, string name) {
            return Importer.ImportFrom(context, module, name);
        }

        /// <summary>
        /// Called from generated code for:
        ///
        /// from spam import *
        /// </summary>
        [ProfilerTreatsAsExternal]
        public static void ImportStar(CodeContext/*!*/ context, string fullName, int level) {
            object newmod = Importer.Import(context, fullName, PythonTuple.MakeTuple("*"), level);

            PythonType? pt = newmod as PythonType;

            if (pt != null &&
                !pt.UnderlyingSystemType.IsEnum &&
                (!pt.UnderlyingSystemType.IsAbstract || !pt.UnderlyingSystemType.IsSealed)) {
                // from type import * only allowed on static classes (and enums)
                throw PythonOps.ImportError("no module named {0}", pt.Name);
            }

            IEnumerator exports;
            bool filterPrivates = false;

            // look for __all__, if it's defined then use that to get the attribute names,
            // otherwise get all the names and filter out members starting w/ _'s.
            if (PythonOps.TryGetBoundAttr(context, newmod, "__all__", out object? all)) {
                exports = PythonOps.GetEnumerator(all);
            } else {
                exports = PythonOps.GetAttrNames(context, newmod).GetEnumerator();
                filterPrivates = true;
            }

            // iterate through the names and populate the scope with the values.
            while (exports.MoveNext()) {
                if (!(exports.Current is string name)) {
                    throw PythonOps.TypeErrorForNonStringAttribute();
                } else if (filterPrivates && name.Length > 0 && name[0] == '_') {
                    continue;
                }

                // we special case several types to avoid one-off code gen of dynamic sites
                if (newmod is PythonModule scope) {
                    context.SetVariable(name, Importer.ImportFrom(context, scope, name));
                } else if (newmod is NamespaceTracker nt) {
                    object? value = NamespaceTrackerOps.GetCustomMember(context, nt, name);
                    if (value != OperationFailed.Value) {
                        context.SetVariable(name, value);
                    }
                } else if (pt != null) {
                    if (pt.TryResolveSlot(context, name, out PythonTypeSlot pts) &&
                        pts.TryGetValue(context, null, pt, out object value)) {
                        context.SetVariable(name, value);
                    }
                } else {
                    // not a known type, we'll do use a site to do the get...
                    context.SetVariable(name, PythonOps.GetBoundAttr(context, newmod, name));
                }
            }
        }

        #endregion

        public static ICollection GetCollection(object o) {
            if (o is ICollection ret) return ret;

            List<object?> al = new List<object?>();
            IEnumerator e = GetEnumerator(o);
            while (e.MoveNext()) al.Add(e.Current);
            return al;
        }

        public static IEnumerator GetEnumerator(object? o) {
            return GetEnumerator(DefaultContext.Default, o);
        }

        public static IEnumerator GetEnumerator(CodeContext/*!*/ context, object? o) {
            if (TryGetEnumerator(context, o, out IEnumerator? ie)) {
                return ie;
            }
            throw TypeErrorForNotIterable(o);
        }

        internal static Exception TypeErrorForNotAnIterator(object? enumerable) {
            return PythonOps.TypeError("'{0}' object is not an iterator", PythonOps.GetPythonTypeName(enumerable));
        }

        // Lack of type restrictions allows this method to return the direct result of __iter__ without
        // wrapping it. This is the proper behavior for Builtin.iter().
        public static object GetEnumeratorObject(CodeContext/*!*/ context, object? o) {
            if (TryGetEnumeratorObject(context, o, out object? enumerator)) {
                return enumerator;
            }
            throw TypeErrorForNotIterable(o);
        }

        private static bool TryGetEnumeratorObject(CodeContext/*!*/ context, object? o, [NotNullWhen(true)] out object? enumerator) {
            if (o is Types.UnionType union) {
                union.__iter__();
            }
            if (o is PythonType classObject) {
                if (TryGetMetaClassIterator(context, classObject, out enumerator)) {
                    return true;
                }
                enumerator = default;
                return false;
            }

            // IronPython defines __getitem__ on PythonType (to support generics and .NET enums)
            // which would make it "iterable" even though it is not.
            object? iterFunc = null;
            bool hasIterator = PythonTypeOps.TryGetOperator(
                context,
                o,
                "__iter__",
                out iterFunc);
            if (!hasIterator
                && o is not null
                && PythonOps.TryGetBoundAttr(context, o, "__iter__", out object? declaredIter)
                && declaredIter is null) {
                enumerator = default;
                return false;
            }
            if (hasIterator && iterFunc is null) {
                enumerator = default;
                return false;
            }
            if (hasIterator && iterFunc != null) {
                object iter = PythonCalls.Call(context, iterFunc)
                    ?? throw TypeError("iter() returned None");
                if (!PythonTypeOps.TryGetOperator(context, iter, "__next__", out _)) {
                    throw TypeError("iter() returned non-iterator of type '{0}'", PythonOps.GetPythonTypeName(iter));
                }
                enumerator = iter!;
                return true;
            }

            if (TryGetEnumerator(context, o, out IEnumerator? ie)) {
                enumerator = ie;
                return true;
            }

            enumerator = default;
            return false;
        }

        public static Exception TypeErrorForNotIterable(object? enumerable) {
            return PythonOps.TypeError("'{0}' object is not iterable", PythonOps.GetPythonTypeName(enumerable));
        }

        public static KeyValuePair<IEnumerator, IDisposable> ThrowTypeErrorForBadIteration(CodeContext/*!*/ context, object enumerable) {
            throw PythonOps.TypeError("iteration over non-sequence of type {0}", PythonOps.GetPythonTypeName(enumerable));
        }

        internal static bool TryGetEnumerator(CodeContext/*!*/ context, [NotNullWhen(true)] object? enumerable, [NotNullWhen(true)] out IEnumerator? enumerator) {
            enumerator = null;

            if (enumerable is Types.UnionType) {
                throw TypeErrorForNotIterable(enumerable);
            }

            if (enumerable is PythonType classObject) {
                if (!TryGetMetaClassIterator(context, classObject, out object? iterator)) {
                    return false;
                }
                enumerator = Converter.ConvertToIEnumerator(iterator);
                return true;
            }

            if (enumerable is not null
                && PythonOps.TryGetBoundAttr(context, enumerable, "__iter__", out object? declaredIter)
                && declaredIter is null) {
                return false;
            }
            if (enumerable is not null
                && PythonTypeOps.TryGetOperator(
                    context,
                    enumerable,
                    "__iter__",
                    out object? iterOperator)
                && iterOperator is null) {
                return false;
            }
            if (enumerable is not null) {
                PythonType enumerableType = DynamicHelpers.GetPythonType(enumerable);
                if (enumerableType.TryResolveSlot(
                        context,
                        "__iter__",
                        out PythonTypeSlot iteratorSlot)
                    && (
                        iteratorSlot is PythonTypeUserDescriptorSlot {
                            Value: null
                        }
                        ||
                        iteratorSlot.TryGetValue(
                            context,
                            enumerable,
                            enumerableType,
                            out object iteratorValue)
                        && iteratorValue is null
                    )
                ) {
                    return false;
                }
            }

            // IronPython defines __getitem__ on PythonType (to support generics and .NET enums)
            // which would make it "iterable" even though it is not.
            if (context.LanguageContext.TryConvertToIEnumerable(enumerable, out IEnumerable enumer)) {
                enumerator = enumer.GetEnumerator();
                return true;
            }

            return false;
        }

        private static bool TryGetMetaClassIterator(
            CodeContext context,
            PythonType pythonType,
            [NotNullWhen(true)] out object? iterator) {
            PythonType metaType = DynamicHelpers.GetPythonType(pythonType);
            if (!metaType.TryLookupSlot(context, "__iter__", out PythonTypeSlot slot)
                || !slot.TryGetValue(context, pythonType, pythonType, out object? iterFunc)
                || iterFunc is null) {
                iterator = null;
                return false;
            }

            iterator = iterFunc is Method
                ? PythonCalls.Call(context, iterFunc)
                : PythonCalls.Call(context, iterFunc, pythonType);
            if (iterator is null) {
                return false;
            }
            return true;
        }

        public static void ForLoopDispose(KeyValuePair<IEnumerator, IDisposable> iteratorInfo) => iteratorInfo.Value?.Dispose();

        public static KeyValuePair<IEnumerator, IDisposable?> StringEnumerator(string str) {
            return new KeyValuePair<IEnumerator, IDisposable?>(StringOps.StringEnumerator(str), null);
        }

        public static KeyValuePair<IEnumerator, IDisposable?> BytesEnumerator(IList<byte> bytes) {
            return new KeyValuePair<IEnumerator, IDisposable?>(IListOfByteOps.BytesEnumerator(bytes), null);
        }

        public static KeyValuePair<IEnumerator, IDisposable?> GetEnumeratorFromEnumerable(IEnumerable enumerable) {
            IEnumerator enumerator = enumerable.GetEnumerator();
            return new KeyValuePair<IEnumerator, IDisposable?>(enumerator, enumerator as IDisposable);
        }

        public static KeyValuePair<IEnumerator, IDisposable?> GetEnumeratorFromObject(
            CodeContext context,
            object value) {
            object iterator = GetEnumeratorObject(context, value);
            IEnumerator enumerator = Converter.ConvertToIEnumerator(iterator);
            return new KeyValuePair<IEnumerator, IDisposable?>(
                enumerator,
                enumerator as IDisposable);
        }

        public static IEnumerable StringEnumerable(string str) {
            return StringOps.StringEnumerable(str);
        }

        public static IEnumerable BytesEnumerable(IList<byte> bytes) {
            return IListOfByteOps.BytesEnumerable(bytes);
        }

        #region Exception handling

        // The semantics here are:
        // 1. Each thread has a "current exception", which is returned as a tuple by sys.exc_info().
        // 2. The current exception is set on encountering an except block, even if the except block doesn't
        //    match the exception.
        // 3. Each function on exit (either via exception, return, or yield) will restore the "current exception"
        //    to the value it had on function-entry.
        //
        // So common codegen would be:
        //
        // function() {
        //   $save = SaveCurrentExceptionState();
        //   try {
        //      def foo():
        //              try:
        //              except:
        //                  SetCurrentException($exception)
        //                  <except body>
        //
        //   finally {
        //      RestoreCurrentExceptionState($save)
        //   }

        // Called at the start of the except handlers to set the current exception.
        public static object SetCurrentException(CodeContext/*!*/ context, Exception/*!*/ clrException) {
            Assert.NotNull(clrException);

            // we need to extract before we check because ThreadAbort.ExceptionState is cleared after
            // we reset the abort.
            object res = PythonExceptions.ToPython(clrException);
            if (res is PythonExceptions.BaseException pythonException) {
                pythonException.MarkContextSet();
            }

#if FEATURE_EXCEPTION_STATE
            // Check for thread abort exceptions.
            // This is necessary to be able to catch python's KeyboardInterrupt exceptions.
            // CLR restrictions require that this must be called from within a catch block.  This gets
            // called even if we aren't going to handle the exception - we'll just reset the abort
            if (clrException is ThreadAbortException tae && tae.ExceptionState is KeyboardInterruptException) {
#pragma warning disable SYSLIB0006 // Thread.Abort is not supported and throws PlatformNotSupportedException on .NET Core.
                Thread.ResetAbort();
#pragma warning restore SYSLIB0006
            }
#endif

            SetCurrentExceptionState(new HandledException(clrException));
            return res;
        }

        private static HandledException? GetCurrentHandledException() {
            var ex = CurrentExceptionState;
            while (ex != null && ex.Exception == null) {
                ex = ex.PrevException;
            }
            return ex?.Exception;
        }

        private static Exception? GetCurrentException() => GetCurrentHandledException()?.Exception;

        internal static TraceBack? GetCurrentExceptionTraceBack(
            Exception exception) {
            HandledException? handled = GetCurrentHandledException();
            if (handled is null) return null;
            if (ReferenceEquals(handled.Exception, exception)
                || ReferenceEquals(
                    PythonExceptions.ToPython(handled.Exception),
                    PythonExceptions.ToPython(exception))) {
                return handled.GetTraceBack();
            }
            return null;
        }

        // Clear the current exception. Most callers should restore the exception.
        public static void ClearCurrentException() {
            SetCurrentExceptionState(null);
        }

        // Called by code-gen to save it. Codegen just needs to pass this back to RestoreCurrentExceptionState.
        public static object? SaveCurrentExceptionState() {
            return CurrentExceptionState?.Exception;
        }

        // Called at function exit (like popping). Pass value from SaveCurrentExceptionState.
        public static void RestoreCurrentExceptionState(object? state) {
            SetCurrentExceptionState((HandledException?)state);
        }

        private static void SetCurrentExceptionState(HandledException? state) {
            if (CurrentExceptionState == null) {
                CurrentExceptionState = new ExceptionState();
            }
            CurrentExceptionState.Exception = state;
        }

        public static object? CheckException(CodeContext/*!*/ context, object exception, object? test) {
            if (test is PythonType pt) {
                if (PythonOps.IsSubClass(pt, TypeCache.BaseException)) {
                    // catching a Python exception type explicitly.
                    if (PythonOps.IsInstance(context, exception, pt)) return exception;
                } else if (PythonOps.IsSubClass(pt, DynamicHelpers.GetPythonTypeFromType(typeof(Exception)))) {
                    // catching a CLR exception type explicitly.
                    var clrEx = PythonExceptions.ToClr(exception);
                    if (clrEx is not null && PythonOps.IsInstance(context, clrEx, pt)) return clrEx;
                } else {
                    throw PythonOps.TypeError("catching classes that do not inherit from BaseException or System.Exception is not allowed");
                }
            } else if (test is PythonTuple tt) {
                // we handle multiple exceptions, we'll check them one at a time.
                for (int i = 0; i < tt.__len__(); i++) {
                    object? res = CheckException(context, exception, tt[i]);
                    if (res != null) return res;
                }
            } else {
                throw PythonOps.TypeError("catching classes that do not inherit from BaseException or System.Exception is not allowed");
            }

            return null;
        }

        internal static TraceBack? CreateTraceBack(Exception e) {
            // user provided trace back
            var tb = e.GetTraceBack();
            if (tb != null) {
                return tb;
            }

            var frames = ((IList<DynamicStackFrame>)e.GetFrameList()) ?? Array.Empty<DynamicStackFrame>();
            var stacks = GetFunctionStackNoCreate();
            return CreateTraceBack(e, frames, stacks, frames.Count);
        }

        internal static TraceBack? CreateTraceBack(Exception e, IList<DynamicStackFrame> frames, IList<FunctionStack>? stacks, int frameCount) {
            var tb = CreateTraceBack(frames, stacks, frameCount);
            e.SetTraceBack(tb);
            return tb;
        }

        internal static TraceBack? CreateTraceBack(IList<DynamicStackFrame> frames, IList<FunctionStack>? stacks, int frameCount) {
            TraceBackFrame? lastTraceBackFrame = null;
            if (stacks != null) {
                for (int stackIndex = 0;
                    stackIndex < stacks.Count;
                    stackIndex++) {
                    FunctionStack stack = stacks[stackIndex];
                    if (stack.Context is null || stack.Code is null) {
                        continue;
                    }
                    TraceBackFrame? tbf = stack.Frame;

                    if (tbf == null) {
                        tbf = new TraceBackFrame(
                            stack.Context,
                            stack.Context.GlobalDict,
                            stack.Context.Dict,
                            stack.Code,
                            lastTraceBackFrame
                        );
                        SetFunctionStackEntry(
                            stacks,
                            stackIndex,
                            new FunctionStack(
                                stack.Context,
                                stack.Code,
                                tbf,
                                GetFunctionStackLine(stackIndex)));
                    }
                    int line = GetFunctionStackLine(stackIndex);
                    if (line > 0) {
                        tbf._lineNo = line;
                    }

                    lastTraceBackFrame = tbf;
                }
            }

            // extend the stack
            var first = true;
            foreach (var frame in frames.Take(frameCount).Reverse()) {
                if (frame is PythonDynamicStackFrame pyFrame && pyFrame.CodeContext != null) {
                    if (first && lastTraceBackFrame?.f_code == pyFrame.Code) continue;
                    first = false;

                    CodeContext context = pyFrame.CodeContext;
                    TraceBackFrame tbf = new TraceBackFrame(
                        context,
                        context.GlobalDict,
                        context.Dict,
                        pyFrame.Code,
                        lastTraceBackFrame);
                    tbf._lineNo = frame.GetFileLineNumber();
                    AttachFrameToStack(tbf);

                    lastTraceBackFrame = tbf;
                }
            }

            TraceBack? tb = null;
            foreach (var frame in frames.Take(frameCount)) {
                if (frame is PythonDynamicStackFrame pyFrame && pyFrame.CodeContext != null) {
                    tb = new TraceBack(tb, lastTraceBackFrame);
                    tb.SetLine(frame.GetFileLineNumber());

                    lastTraceBackFrame = lastTraceBackFrame?.f_back;
                }
            }

            return tb;
        }

        private static void AttachFrameToStack(TraceBackFrame frame) {
            List<FunctionStack>? stack = GetFunctionStackNoCreate();
            if (stack is null) {
                return;
            }
            for (int i = stack.Count - 1; i >= 0; i--) {
                FunctionStack current = stack[i];
                if (current.Code == frame.f_code
                    && current.Context is not null
                    && frame.Context is not null
                    && ReferenceEquals(
                        current.Context.Dict,
                        frame.Context.Dict)) {
                    SetFunctionStackEntry(
                        stack,
                        i,
                        new FunctionStack(
                            current.Context,
                            current.Code,
                            frame,
                            GetFunctionStackLine(i)));
                    return;
                }
            }
        }

        /// <summary>
        /// Get an exception tuple for the "current" exception. This is used for sys.exc_info()
        /// </summary>
        public static PythonTuple GetExceptionInfo(CodeContext/*!*/ context) {
            var handled = GetCurrentHandledException();
            if (handled is null) {
                return PythonTuple.MakeTuple(null, null, null);
            }

            var pyExcep = PythonExceptions.ToPython(handled.Exception);
            return PythonTuple.MakeTuple(((IPythonObject)pyExcep).PythonType, pyExcep, handled.GetTraceBack());
        }

        /// <summary>
        /// Get an exception tuple for a given exception. This is like the inverse of MakeException.
        /// </summary>
        /// <param name="context">the code context</param>
        /// <param name="ex">the exception to create a tuple for.</param>
        /// <returns>a tuple of (type, value, traceback)</returns>
        /// <remarks>This is called directly by the With statement so that it can get an exception tuple
        /// in its own private except handler without disturbing the thread-wide sys.exc_info(). </remarks>
        public static PythonTuple/*!*/ GetExceptionInfoLocal(CodeContext/*!*/ context, Exception? ex) {
            if (ex == null) {
                return PythonTuple.MakeTuple(null, null, null);
            }

            var pyExcep = PythonExceptions.ToPython(ex);
            TraceBack? tb = CreateTraceBack(ex);
            return PythonTuple.MakeTuple(((IPythonObject)pyExcep).PythonType, pyExcep, tb);
        }

        /// <summary>
        /// Helper for a bare raise: re-raises the exception being handled.
        /// </summary>
        public static Exception MakeRethrownException(CodeContext/*!*/ context) {
            var handled = GetCurrentHandledException();
            if (handled is null) throw RuntimeError("No active exception to reraise");
            handled.RestoreFrames();
            Exception e = MakeExceptionWorker(context, PythonExceptions.ToPython(handled.Exception), null, null, withCause: false);
            return ExceptionHelpers.UpdateForRethrow(e);
        }

        public static Exception MakeException(CodeContext/*!*/ context, object exception)
            => MakeExceptionWorker(context, exception, null, null, withCause: false);

        public static Exception MakeExceptionWithCause(CodeContext/*!*/ context, object exception, object cause)
            => MakeExceptionWorker(context, exception, null, cause, withCause: true);

        [PythonHidden]
        public static void SetFinallyExceptionContext(
            Exception exception,
            Exception? pendingException) {
            if (pendingException is null) return;

            PythonExceptions.BaseException pythonException =
                PythonExceptions.ToPython(exception);
            PythonExceptions.BaseException pending =
                PythonExceptions.ToPython(pendingException);
            if (ReferenceEquals(pythonException, pending)) return;

            PythonExceptions.BaseException? context = pythonException.Context;
            if (context is null
                || DynamicHelpers.GetPythonType(context).Name == "CancelledError") {
                pythonException.Context = pending;
            }
        }

        internal static PythonExceptions.BaseException? GetRawContextException() => GetCurrentException()?.GetPythonException();

        internal static Exception MakeExceptionForGenerator(CodeContext/*!*/ context, object? type, object? value, object? traceback) {
            // throw() does not chain the exception to the one being handled
            Exception e = MakeExceptionWorker(context, type, value, null, withCause: false, keepContext: true);
            if (traceback is TraceBack tb) {
                e.SetTraceBack(tb);
            }
            e.RemoveFrameList();
            return e;
        }

        /// <summary>
        /// Validates the arguments of generator/coroutine throw(). Returns the TypeError to raise, or null if valid.
        /// </summary>
        internal static Exception? ValidateThrowArguments(object? type, object? value, object? traceback) {
            if (type is Exception || type is PythonExceptions.BaseException) {
                if (value is not null) return TypeError("instance exception may not have a separate value");
            } else if (type is PythonType pt && (typeof(PythonExceptions.BaseException).IsAssignableFrom(pt.UnderlyingSystemType) || typeof(Exception).IsAssignableFrom(pt.UnderlyingSystemType))) {
                // ok
            } else {
                return TypeError("exceptions must be classes or instances deriving from BaseException, not {0}", GetPythonTypeName(type));
            }
            if (traceback is not null && traceback is not TraceBack) {
                return TypeError("throw() third argument must be a traceback object");
            }
            return null;
        }

        private static Exception MakeExceptionWorker(CodeContext/*!*/ context, object? type, object? value, object? cause, bool withCause, bool keepContext = false) {
            Exception throwable;

            if (type is Exception ex) {
                // TODO: maybe add cause?
                throwable = ex;
            } else if (type is PythonType pt && typeof(Exception).IsAssignableFrom(pt.UnderlyingSystemType)) {
                throwable = PythonExceptions.CreateClrExceptionForRaise(context, pt, value);
            } else {
                var baseException = GetBaseException(context, type, value);

                PythonExceptions.BaseException? causeException;
                bool suppressContext;
                if (withCause) {
                    causeException = GetCause(context, cause);
                    suppressContext = true;
                } else {
                    // only raise ... from ... changes the cause
                    causeException = baseException.Cause;
                    suppressContext = baseException.SuppressContext;
                }

                var contextException = GetRawContextException();
                if (keepContext || contextException is null || contextException == baseException) {
                    // throw() does not change the context, raising outside an except block keeps the previous context,
                    // and raising the exception being handled (including a bare raise) does not make it its own context
                    contextException = baseException.RawContext;
                } else {
                    // avoid creating cycles through the context chain
                    for (var o = contextException; o is not null; o = o.RawContext) {
                        if (o.RawContext == baseException) {
                            o.Context = null;
                            break;
                        }
                    }
                }
                throwable = baseException.CreateClrExceptionWithCause(causeException, contextException, suppressContext);
            }

            throwable.RemoveTraceBack();

            PerfTrack.NoteEvent(PerfTrack.Categories.Exceptions, throwable);

            return throwable;

            static PythonExceptions.BaseException? GetCause(CodeContext context, object? cause) {
                if (cause is null) return null;

                // TODO: allow CLR exceptions as a cause

                if (cause is PythonType ptCause && typeof(PythonExceptions.BaseException).IsAssignableFrom(ptCause.UnderlyingSystemType)) {
                    object? called = PythonCalls.Call(context, ptCause);
                    if (called is PythonExceptions.BaseException calledException) {
                        return calledException;
                    }

                    throw TypeError(
                        "calling {0} should have returned an instance of BaseException, not {1}",
                        PythonOps.ToString(ptCause),
                        PythonOps.GetPythonTypeName(called));
                }

                if (cause is PythonExceptions.BaseException be) return be;

                throw TypeError("exception causes must derive from BaseException");
            }

            static PythonExceptions.BaseException GetBaseException(CodeContext context, object? type, object? value) {
                if (type is PythonExceptions.BaseException be) return be;

                if (type is PythonType pt && typeof(PythonExceptions.BaseException).IsAssignableFrom(pt.UnderlyingSystemType))
                    return PythonExceptions.CreateBaseExceptionForRaise(context, pt, value);

                throw TypeError("exceptions must derive from BaseException");
            }
        }

        public static Exception CreateThrowable(PythonType type, params object[] args) {
            return PythonExceptions.CreateThrowable(type, args);
        }

        #endregion

        public static string[] GetFunctionSignature(PythonFunction function) {
            return new string[] { function.GetSignatureString() };
        }

        public static PythonDictionary CopyAndVerifyDictionary(PythonFunction function, IDictionary dict) {
            foreach (object? o in dict.Keys) {
                if (!(o is string) && !(o is Extensible<string> es)) {
                    throw TypeError("{0}() keywords must be strings", function.ErrorName);
                }
            }
            return new PythonDictionary(dict);
        }

        public static PythonDictionary/*!*/ CopyAndVerifyUserMapping(PythonFunction/*!*/ function, object dict) {
            return UserMappingToPythonDictionary(function.Context, dict, function.ErrorName);
        }

        public static PythonDictionary UserMappingToPythonDictionary(CodeContext/*!*/ context, object dict, string funcName) {
            if (dict is PythonDictionary pyDict && !pyDict.TreatAsMapping) {
                if (pyDict._storage.HasNonStringAttributes()) {
                    throw TypeError("{0}() keywords must be strings", funcName);
                }
                return new PythonDictionary(pyDict);
            }

            // call dict.keys()
            if (!PythonTypeOps.TryInvokeUnaryOperator(context, dict, "keys", out object keys)) {
                throw TypeError("{0}() argument after ** must be a mapping, not {1}",
                    funcName,
                    PythonOps.GetPythonTypeName(dict));
            }

            PythonDictionary res = new PythonDictionary();

            // enumerate the keys getting their values
            IEnumerator enumerator = GetEnumerator(keys);
            while (enumerator.MoveNext()) {
                object? o = enumerator.Current;
                if (!(o is string) && !(o is Extensible<string>)) {
                    throw TypeError("{0}() keywords must be strings, not {1}",
                        funcName,
                        PythonOps.GetPythonTypeName(o));
                }
                res[o] = PythonOps.GetIndex(context, dict, o);
            }
            return res;
        }

        public static PythonDictionary CopyAndVerifyPythonDictionary(PythonFunction function, PythonDictionary dict)
            => UserMappingToPythonDictionary(function.Context, dict, function.ErrorName);

        public static object ExtractDictionaryArgument(PythonFunction function, string name, int position, int argCnt, PythonDictionary dict) {
            if (dict.TryGetValue(name, out object val)) {
                dict.Remove(name);
                return val;
            }

            ThrowMissingPositionalArguments(function, position, dict);
            throw new InvalidOperationException();
        }

        public static void AddDictionaryArgument(PythonFunction function, string name, object value, PythonDictionary dict) {
            VerifyUnduplicatedByName(function, name, dict, true);
            dict[name] = value;
        }

        public static void VerifyUnduplicatedByPosition(PythonFunction function, string name, int position, int listlen) {
            if (listlen > 0 && listlen > position) {
                throw MultipleKeywordArgumentError(function, name);
            }
        }

        public static void VerifyUnduplicatedByName(PythonFunction function, string name, PythonDictionary dict, bool keywordArg) {
            if (dict.ContainsKey(name)) {
                if (keywordArg) {
                    throw MultipleKeywordArgumentError(function, name);
                } else {
                    throw MultipleArgumentError(function, name);
                }
            }
        }


        [EditorBrowsable(EditorBrowsableState.Never)]
        public static Queue<object?> CopyAndVerifyParamsList(CodeContext context, PythonFunction function, object list) {
            if (list is not IEnumerable<object?> e) {
                if (!TryGetEnumerator(context, list, out IEnumerator? enumerator)) {
                    // TODO: CPython 3.5 uses "an iterable" in the error message instead of "a sequence"
                    throw TypeError($"{function.ErrorName}() argument after * must be a sequence, not {PythonOps.GetPythonTypeName(list)}");
                }
                e = IEnumerableFromEnumerator(enumerator);
            }
            return new Queue<object?>(e);

            static IEnumerable<object?> IEnumerableFromEnumerator(IEnumerator ie) {
                while (ie.MoveNext()) {
                    yield return ie.Current;
                }
            }
        }

        [EditorBrowsable(EditorBrowsableState.Never)]
        public static PythonTuple UserMappingToPythonTuple(CodeContext/*!*/ context, object? list, string funcName) {
            if (!TryGetEnumeratorObject(context, list, out object? enumerator)) {
                // TODO: CPython 3.5 uses "an iterable" in the error message instead of "a sequence"
                throw TypeError($"{funcName}() argument after * must be a sequence, not {PythonOps.GetPythonTypeName(list)}");
            }

            return PythonTuple.Make(enumerator);
        }

        [EditorBrowsable(EditorBrowsableState.Never)]
        public static PythonTuple GetOrCopyParamsTuple(CodeContext/*!*/ context, PythonFunction function, object? input) {
            if (input is PythonTuple t && t.GetType() == typeof(PythonTuple)) {
                return t;
            }
            return UserMappingToPythonTuple(context, input, function.ErrorName);
        }

        [EditorBrowsable(EditorBrowsableState.Never)]
        public static object? ExtractParamsArgument(PythonFunction function, int position, int argCnt, Queue<object?> list) {
            if (list.Count != 0) {
                return list.Dequeue();
            }

            ThrowMissingPositionalArguments(function, position, null);
            throw new InvalidOperationException();
        }

        [EditorBrowsable(EditorBrowsableState.Never)]
        public static void AddParamsArguments(Queue<object> list, params object[] args) {
            var len = list.Count;
            foreach (var arg in args) {
                list.Enqueue(arg);
            }
            // put existing arguments at the end
            for (int i = 0; i < len; i++) {
                list.Enqueue(list.Dequeue());
            }
        }

        /// <summary>
        /// Extracts an argument from either the dictionary or params
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static object? ExtractAnyArgument(PythonFunction function, string name, int position, int argCnt, Queue<object?> list, IDictionary dict) {
            object? val;
            if (dict.Contains(name)) {
                if (list.Count != 0) {
                    throw MultipleKeywordArgumentError(function, name);
                }
                val = dict[name];
                dict.Remove(name);
                return val;
            }

            if (list.Count != 0) {
                return list.Dequeue();
            }

            if (function.ExpandDictPosition == -1 && dict.Count > 0) {
                // python raises an error for extra splatted kw keys before missing arguments.
                // therefore we check for this in the error case here.
                foreach (string? x in dict.Keys) {
                    bool found = false;
                    foreach (string y in function.ArgNames) {
                        if (x == y) {
                            found = true;
                            break;
                        }
                    }

                    if (!found) {
                        throw UnexpectedKeywordArgumentError(function, x);
                    }
                }
            }

            ThrowMissingPositionalArguments(function, position, dict);
            throw new InvalidOperationException();
        }

        private static void ThrowMissingPositionalArguments(
            PythonFunction function,
            int position,
            IDictionary? suppliedKeywords) {
            int requiredPositional = function.NormalArgumentCount - function.Defaults.Length;
            var missing = new List<string>();

            for (int i = Math.Max(position, 0); i < requiredPositional; i++) {
                string name = function.ArgNames[i];
                if (suppliedKeywords is null || !suppliedKeywords.Contains(name)) {
                    missing.Add(name);
                }
            }

            if (missing.Count == 0) {
                throw function.BadArgumentError(function.NormalArgumentCount);
            }

            throw MissingArgumentsError(function, positional: true, missing.ToArray());
        }

        public static ArgumentTypeException SimpleTypeError(string message) {
            return new TypeErrorException(message);
        }

        public static object? GetParamsValueOrDefault(PythonFunction function, int index, PythonList extraArgs) {
            if (extraArgs.__len__() > 0) {
                return extraArgs.pop(0);
            }

            return function.Defaults[index];
        }

        [EditorBrowsable(EditorBrowsableState.Never)]
        public static object? GetFunctionParameterValue(PythonFunction function, int index, string name, Queue<object?>? extraArgs, PythonDictionary? dict) {
            if (extraArgs != null && extraArgs.Count > 0) {
                return extraArgs.Dequeue();
            }

            if (dict != null && dict.TryRemoveValue(name, out object val)) {
                return val;
            }

            return function.Defaults[index];
        }

        public static object? GetFunctionKeywordOnlyParameterValue(PythonFunction function, string name, PythonDictionary? dict) {
            if (dict != null && dict.TryRemoveValue(name, out object val)) {
                return val;
            }

            return function.__kwdefaults__?[name];
        }

        [EditorBrowsable(EditorBrowsableState.Never)]
        public static void CheckParamsZero(PythonFunction function, Queue<object?> extraArgs) {
            if (extraArgs.Count != 0) {
                throw function.BadArgumentError(extraArgs.Count + function.NormalArgumentCount);
            }
        }

        public static void CheckUserParamsZero(PythonFunction function, object sequence) {
            int len = PythonOps.Length(sequence);
            if (len != 0) {
                throw function.BadArgumentError(len + function.NormalArgumentCount);
            }
        }

        public static void CheckDictionaryZero(PythonFunction function, IDictionary dict) {
            if (dict.Count != 0) {
                IDictionaryEnumerator ie = dict.GetEnumerator();
                ie.MoveNext();

                throw UnexpectedKeywordArgumentError(function, (string)ie.Key);
            }
        }

        public static bool CheckDictionaryMembers(PythonDictionary dict, string[] names) {
            if (dict.Count != names.Length) {
                return false;
            }

            foreach (string name in names) {
                if (!dict.ContainsKey(name)) {
                    return false;
                }
            }

            return true;
        }

        public static object PythonFunctionGetMember(PythonFunction function, string name) {
            if (function._dict != null && function._dict.TryGetValue(name, out object res)) {
                return res;
            }

            return OperationFailed.Value;
        }

        public static object? PythonFunctionSetMember(PythonFunction function, string name, object? value) {
            return function.__dict__[name] = value;
        }

        public static PythonFunction SetFunctionTypeParameters(
            PythonFunction function,
            PythonTuple typeParameters) {
            function.__dict__["__type_params__"] = typeParameters;
            return function;
        }

        public static PythonFunction SetFunctionQualName(
            PythonFunction function,
            string qualName) {
            function.__qualname__ = qualName;
            return function;
        }

        public static PythonFunction SetFunctionAnnotationTypeParameters(
            PythonFunction function,
            string[] names) {
            if (function.__annotate__ is AnnotationFunction annotate) {
                annotate.SetTypeParameters(names, function.__type_params__);
            }
            return function;
        }

        public static PythonTuple ConfigureTypeParameterExpressions(
            CodeContext context,
            PythonTuple typeParameters) {
            foreach (object parameter in typeParameters) {
                if (TryGetBoundAttr(
                        context,
                        parameter,
                        "_set_type_parameters",
                        out object? setter)) {
                    PythonCalls.Call(context, setter, typeParameters);
                }
            }
            return typeParameters;
        }

        public static PythonFunction ConfigureFunctionTypeParameters(
            PythonFunction function) {
            ConfigureTypeParameterExpressions(function.Context, function.__type_params__);
            return function;
        }

        public static PythonFunction SetFunctionAnnotationEnclosingTypeParameters(
            PythonFunction function,
            PythonTuple typeParameters) {
            if (function.__annotate__ is AnnotationFunction annotate) {
                annotate.SetEnclosingTypeParameters(typeParameters);
            }
            return function;
        }

        public static PythonFunction SetFunctionAnnotationQualName(
            PythonFunction function,
            string qualName) {
            if (function.__annotate__ is AnnotationFunction annotate) {
                annotate.__qualname__ = qualName;
            }
            return function;
        }

        public static PythonTuple ExpandTypeParameters(PythonTuple typeParameters) {
            var parameters = new List<object?>();
            foreach (object parameter in typeParameters) {
                if (DynamicHelpers.GetPythonType(parameter).Name == "TypeVarTuple") {
                    var enumerator = PythonOps.GetEnumerator(parameter);
                    while (enumerator.MoveNext()) {
                        parameters.Add(enumerator.Current);
                    }
                } else {
                    parameters.Add(parameter);
                }
            }
            return PythonTuple.MakeTuple(parameters.ToArray());
        }

        public static object? EvalAnnotationSource(
            CodeContext context,
            string source,
            PythonTuple typeParameters,
            PythonTuple? enclosingTypeParameters = null,
            bool includeClassScope = true,
            object? classOwner = null) {
            var locals = new PythonDictionary();
            string? classOwnerName = (classOwner as PythonType)?.Name;
            void AddTypeParameter(object parameter) {
                if (!TryGetBoundAttr(
                        context,
                        parameter,
                        "__name__",
                        out object? name)
                    || name is not string parameterName) {
                    return;
                }
                locals[parameterName] = parameter;
                if (classOwnerName is not null
                    && parameterName.Length > 2
                    && parameterName[0] == '_'
                    && parameterName[1] == '_'
                    && !parameterName.EndsWith("__", System.StringComparison.Ordinal)) {
                    string trimmedClass = classOwnerName.TrimStart('_');
                    if (trimmedClass.Length != 0) {
                        locals["_" + trimmedClass + parameterName] = parameter;
                    }
                }
            }
            ClassAnnotationScope? annotationScope =
                (context.Dict._storage as RuntimeVariablesDictionaryStorage)?.AnnotationScope;
            if (!includeClassScope) {
                foreach (object key in context.GlobalDict.Keys) {
                    if (context.GlobalDict.TryGetValueNoMissing(key, out object? value)) {
                        locals[key] = value;
                    }
                }
            }
            if (includeClassScope) {
                if (annotationScope is not null) {
                    foreach (object key in annotationScope.OuterLocals.Keys) {
                        if (annotationScope.OuterLocals.TryGetValueNoMissing(
                                key,
                                out object? value)) {
                            if (value is ClosureCell cell) {
                                if (cell.Value == Uninitialized.Instance) continue;
                                value = cell.Value;
                            }
                            locals[key] = value;
                        }
                    }
                }
                PythonDictionary classLocals = context.Dict;
                if (classOwner is not null
                    && TryGetBoundAttr(
                        context,
                        classOwner,
                        "__dict__",
                        out object? classDict)
                    && classDict is PythonDictionary boundClassDict) {
                    classLocals = boundClassDict;
                }
                foreach (object key in classLocals.Keys) {
                    if (classLocals.TryGetValueNoMissing(key, out object? value)) {
                        locals[key] = value;
                    }
                }
            if (includeClassScope
                && annotationScope is not null
                && classOwner is not null) {
                    foreach (string classBoundName in annotationScope.ClassBoundNames) {
                        if (TryGetBoundAttr(
                                context,
                                classOwner,
                                classBoundName,
                                out object? classValue)) {
                            locals[classBoundName] = classValue;
                        } else {
                            locals.Remove(classBoundName);
                        }
                    }
                }
            }
            if (enclosingTypeParameters is not null) {
                foreach (object parameter in enclosingTypeParameters) {
                    AddTypeParameter(parameter);
                }
            }
            if (includeClassScope
                && annotationScope is not null
                && classOwner is not null) {
                foreach (string classBoundName in annotationScope.ClassBoundNames) {
                    if (TryGetBoundAttr(
                            context,
                            classOwner,
                            classBoundName,
                            out object? classValue)) {
                        locals[classBoundName] = classValue;
                    } else {
                        locals.Remove(classBoundName);
                    }
                }
            }
            foreach (object parameter in typeParameters) {
                AddTypeParameter(parameter);
            }
            return includeClassScope
                ? Builtin.eval(context, source, context.GlobalDict, locals)
                : Builtin.eval(
                    context.ModuleContext.GlobalContext,
                    source,
                    locals,
                    locals);
        }

        [PythonHidden]
        public static object MakeClassAnnotationScope(
            CodeContext context,
            string[] shadowedNames,
            string[] classBoundNames) {
            var outerLocals = new PythonDictionary();
            ClassAnnotationScope? enclosing =
                (context.Dict._storage as RuntimeVariablesDictionaryStorage)?.AnnotationScope;
            if (enclosing is not null) {
                foreach (object key in enclosing.OuterLocals.Keys) {
                    if (enclosing.OuterLocals.TryGetValueNoMissing(
                            key,
                            out object? value)) {
                        outerLocals[key] = value;
                    }
                }
            }
            foreach (object key in context.Dict.Keys) {
                if (context.Dict.TryGetValueNoMissing(key, out object? value)) {
                    if (key is string name
                        && context.Dict._storage is RuntimeVariablesDictionaryStorage storage
                        && storage.TryGetCell(name, out ClosureCell closureCell)) {
                        value = closureCell;
                    }
                    outerLocals[key] = value;
                }
            }
            foreach (string name in shadowedNames) {
                outerLocals.Remove(name);
            }
            return new ClassAnnotationScope(
                outerLocals,
                shadowedNames,
                classBoundNames);
        }

        [PythonHidden]
        public static object SetClassAnnotationScope(
            CodeContext context,
            object scope) {
            if (context.Dict._storage is RuntimeVariablesDictionaryStorage storage) {
                storage.AnnotationScope = (ClassAnnotationScope)scope;
            }
            return scope;
        }

        public static object MakeClassGetItem(CodeContext context) {
            object types = Importer.ImportModule(context, null, "types", false, 0);
            object genericAlias = PythonOps.GetBoundAttr(context, types, "GenericAlias");
            object typing = Importer.ImportModule(context, null, "typing", false, 0);
            if (TryGetBoundAttr(
                    context,
                    typing,
                    "_pep695_class_getitem",
                    out object? pep695ClassGetItem)
                && pep695ClassGetItem is not null) {
                genericAlias = pep695ClassGetItem;
            }
            object classMethod = context.TryLookupBuiltin("classmethod", out object? value)
                ? value!
                : throw PythonOps.NameError("classmethod");
            return PythonCalls.Call(context, classMethod, genericAlias)!;
        }

        public static PythonTuple InferTypeParameters(PythonTuple bases) {
            var parameters = new List<object?>();
            foreach (object? baseObject in bases) {
                if (baseObject is PythonType) {
                    // PEP 695 type parameters belong to the class that
                    // declared them and are not inherited by subclasses.
                    continue;
                }
                if (baseObject is not null
                    && TryGetBoundAttr(DefaultContext.Default, baseObject, "__parameters__", out object? nested)
                    && nested is PythonTuple typeParameters) {
                    foreach (object? parameter in typeParameters) {
                        if (!parameters.Any(existing =>
                                EqualRetBool(existing, parameter))) {
                            parameters.Add(parameter);
                        }
                    }
                }
            }
            return PythonTuple.MakeTuple(parameters.ToArray());
        }

        private static bool TypeParametersMatch(object? left, object? right) {
            if (EqualRetBool(left, right)) return true;
            if (right is not null
                && DynamicHelpers.GetPythonType(right).Name == "_UnpackGenericAlias"
                && TryGetBoundAttr(
                    DefaultContext.Default,
                    right,
                    "__args__",
                    out object? unpackedArgs)
                && unpackedArgs is PythonTuple args
                && args.Count == 1) {
                right = args[0];
            }
            if (left is null || right is null) return false;
            return TryGetBoundAttr(
                    DefaultContext.Default,
                    left,
                    "__name__",
                    out object? leftName)
                && TryGetBoundAttr(
                    DefaultContext.Default,
                    right,
                    "__name__",
                    out object? rightName)
                && leftName is string leftString
                && rightName is string rightString
                && string.Equals(leftString, rightString, StringComparison.Ordinal);
        }

        public static void PythonFunctionDeleteDict() {
            throw PythonOps.TypeError("cannot delete __dict__");
        }

        public static void PythonFunctionDeleteDoc(PythonFunction function) {
            function.__doc__ = null;
        }

        public static void PythonFunctionDeleteDefaults(PythonFunction function) {
            function.__defaults__ = null;
        }

        public static bool PythonFunctionDeleteMember(PythonFunction function, string name) {
            if (function._dict == null) return false;

            return function._dict.Remove(name);
        }

        /// <summary>
        /// Creates a new array the values set to Uninitialized.Instance.  The array
        /// is large enough to hold for all of the slots allocated for the type and
        /// its sub types.
        /// </summary>
        public static object[]? InitializeUserTypeSlots(PythonType/*!*/ type) {
            if (type.SlotCount == 0) {
                // if we later set the weak reference obj we'll create the array
                return null;
            }

            // weak reference is stored at end of slots
            object[] res = new object[type.SlotCount + 1];
            for (int i = 0; i < res.Length - 1; i++) {
                res[i] = Uninitialized.Instance;
            }
            return res;
        }

        public static bool IsClsVisible(CodeContext/*!*/ context) {
            return context.ModuleContext.ShowCls;
        }

        public static object GetInitMember(CodeContext/*!*/ context, PythonType type, object instance) {
            bool res = type.TryGetNonCustomBoundMember(context, instance, "__init__", out object value);
            Debug.Assert(res);

            return value;
        }

        public static object GetInitSlotMember(CodeContext/*!*/ context, PythonType type, PythonTypeSlot slot, object instance) {
            if (!slot.TryGetValue(context, instance, type, out object value)) {
                throw PythonOps.TypeError("bad __init__");
            }

            return value;
        }

        #region Slicing support

        /// <summary>
        /// Helper to determine if the value is a simple numeric type (int or big int or bool) - used for OldInstance
        /// deprecated form of slicing.
        /// </summary>
        public static bool IsNumericObject([NotNullWhen(true)] object? value) {
            return value is int || value is BigInteger || value is Extensible<BigInteger> || value is bool;
        }

        /// <summary>
        /// Helper to determine if the type is a simple numeric type (int or big int or bool) - used for OldInstance
        /// deprecated form of slicing.
        /// </summary>
        internal static bool IsNumericType(Type t) {
            return IsNonExtensibleNumericType(t) ||
                t.IsSubclassOf(typeof(Extensible<BigInteger>));
        }

        /// <summary>
        /// Helper to determine if the type is a simple numeric type (int or big int or bool) but not a subclass
        /// </summary>
        internal static bool IsNonExtensibleNumericType(Type t) {
            return t == typeof(int) ||
                t == typeof(bool) ||
                t == typeof(BigInteger);
        }

        #endregion

        public static ReflectedEvent.BoundEvent MakeBoundEvent(ReflectedEvent eventObj, object instance, Type type) {
            return new ReflectedEvent.BoundEvent(eventObj, instance, DynamicHelpers.GetPythonTypeFromType(type));
        }

        /// <summary>
        /// Helper method for DynamicSite rules that check the version of their dynamic object
        /// TODO - Remove this method for more direct field accesses
        /// </summary>
        /// <param name="o"></param>
        /// <param name="version"></param>
        /// <returns></returns>
        public static bool CheckTypeVersion(object o, int version) {
            if (!(o is IPythonObject po)) return false;

            return po.PythonType.Version == version;
        }

        public static bool CheckSpecificTypeVersion(PythonType type, int version) {
            return type.Version == version;
        }

        #region Conversion helpers

        internal static MethodInfo GetConversionHelper(string name, ConversionResultKind resultKind) {
            MethodInfo res;
            switch (resultKind) {
                case ConversionResultKind.ExplicitCast:
                case ConversionResultKind.ImplicitCast:
                    res = typeof(PythonOps).GetMethod("Throwing" + name)!;
                    break;
                case ConversionResultKind.ImplicitTry:
                case ConversionResultKind.ExplicitTry:
                    res = typeof(PythonOps).GetMethod("NonThrowing" + name)!;
                    break;
                default: throw new InvalidOperationException();
            }
            return res;
        }

        public static object ConvertToPythonPrimitive(object value) {
            return value switch {
                float f => (double)f,
                sbyte sb => (int)sb,
                byte b => (int)b,
                char c => (int)c,
                short s => (int)s,
                ushort us => (int)us,
                uint ui => (BigInteger)ui,
                long l => (BigInteger)l,
                ulong ul => (BigInteger)ul,
                // no conversion needed for: double, int, BigInteger, bool
                _ => value,
            };
        }

        public static object? ConvertFloatToComplex(object value) {
            return value switch {
                null => null,
                double d => new Complex(d, 0.0),
                Extensible<double> ed => new Complex(ed.Value, 0.0),
                _ => throw new InvalidOperationException(),
            };
        }

        public static object? ConvertIntToBigInt(object? value) {
            return value switch {
                null => null,
                int i => new BigInteger(i),
                BigInteger => value,
                Extensible<BigInteger> ebi => ebi.Value,
                _ => throw new InvalidOperationException(),
            };
        }

        public static object? ConvertIntToInt32(object? value) {
            return value switch {
                null => null,
                int => value,
                BigInteger bi => (int)bi,
                Extensible<BigInteger> ebi => (int)ebi.Value,
                _ => throw new InvalidOperationException(),
            };
        }

        internal static bool CheckingConvertToInt(object value) {
            return value is int || value is BigInteger || value is Extensible<BigInteger>;
        }

        internal static bool CheckingConvertToFloat(object value) {
            return value is double || value is Extensible<double>;
        }

        internal static bool CheckingConvertToComplex(object value) {
            return value is Complex || value is Extensible<Complex>;
        }

        internal static bool CheckingConvertToString(object value) {
            return value is string || value is Extensible<string>;
        }

        public static bool CheckingConvertToBool(object value) {
            return value is bool;
        }

        public static object? NonThrowingConvertToInt(object value) {
            if (!CheckingConvertToInt(value)) return null;
            return value;
        }

        public static object? NonThrowingConvertToFloat(object value) {
            if (!CheckingConvertToFloat(value)) return null;
            return value;
        }

        public static object? NonThrowingConvertToComplex(object value) {
            if (!CheckingConvertToComplex(value)) return null;
            return value;
        }

        public static object? NonThrowingConvertToString(object value) {
            if (!CheckingConvertToString(value)) return null;
            return value;
        }

        public static object? NonThrowingConvertToBool(object value) {
            if (!CheckingConvertToBool(value)) return null;
            return value;
        }

        public static object ThrowingConvertToInt(object value) {
            if (!CheckingConvertToInt(value)) throw TypeError(" __int__ returned non-int (type {0})", PythonOps.GetPythonTypeName(value));
            return value;
        }

        public static object ThrowingConvertToFloat(object value) {
            if (!CheckingConvertToFloat(value)) throw TypeError(" __float__ returned non-float (type {0})", PythonOps.GetPythonTypeName(value));
            return value;
        }

        public static object ThrowingConvertToComplex(object value) {
            if (!CheckingConvertToComplex(value)) throw TypeError(" __complex__ returned non-complex (type {0})", PythonOps.GetPythonTypeName(value));
            return value;
        }

        public static object ThrowingConvertToString(object value) {
            if (!CheckingConvertToString(value)) throw TypeError(" __str__ returned non-str (type {0})", PythonOps.GetPythonTypeName(value));
            return value;
        }

        public static bool ThrowingConvertToBool(object value) {
            if (!CheckingConvertToBool(value)) throw TypeError("__bool__ should return bool, returned {0}", PythonOps.GetPythonTypeName(value));
            return (bool)value;
        }

        #endregion

        public static bool SlotTryGetBoundValue(CodeContext/*!*/ context, PythonTypeSlot/*!*/ slot, object instance, PythonType owner, out object? value) {
            return slot.TryGetValue(context, instance, owner, out value);
        }

        public static bool SlotTryGetValue(CodeContext/*!*/ context, PythonTypeSlot/*!*/ slot, object instance, PythonType owner, out object? value) {
            return slot.TryGetValue(context, instance, owner, out value);
        }

        public static object? SlotGetValue(CodeContext/*!*/ context, PythonTypeSlot/*!*/ slot, object instance, PythonType owner) {
            if (!slot.TryGetValue(context, instance, owner, out object? value)) {
                throw new InvalidOperationException();
            }

            return value;
        }

        public static bool SlotTrySetValue(CodeContext/*!*/ context, PythonTypeSlot/*!*/ slot, object instance, PythonType owner, object value) {
            return slot.TrySetValue(context, instance, owner, value);
        }

        public static object SlotSetValue(CodeContext/*!*/ context, PythonTypeSlot/*!*/ slot, object instance, PythonType owner, object value) {
            if (!slot.TrySetValue(context, instance, owner, value)) {
                throw new InvalidOperationException();
            }

            return value;
        }

        public static bool SlotTryDeleteValue(CodeContext/*!*/ context, PythonTypeSlot/*!*/ slot, object instance, PythonType owner) {
            return slot.TryDeleteValue(context, instance, owner);
        }

        public static BuiltinFunction/*!*/ MakeBoundBuiltinFunction(BuiltinFunction/*!*/ function, object/*!*/ target) {
            return function.BindToInstance(target);
        }

        public static object GetBuiltinFunctionSelf(BuiltinFunction function) {
            return function.BindingSelf;
        }

        /// <summary>
        /// Called from generated code.  Gets a builtin function and the BuiltinFunctionData associated
        /// with the object.  Tests to see if the function is bound and has the same data for the generated
        /// rule.
        /// </summary>
        public static bool TestBoundBuiltinFunction(BuiltinFunction/*!*/ function, object data) {
            if (function.IsUnbound) {
                // not bound
                return false;
            }

            return function.TestData(data);
        }

        public static BuiltinFunction/*!*/ GetBuiltinMethodDescriptorTemplate(BuiltinMethodDescriptor/*!*/ descriptor) {
            return descriptor.Template;
        }

        public static int GetTypeVersion(PythonType type) {
            return type.Version;
        }

        public static bool TryResolveTypeSlot(CodeContext/*!*/ context, PythonType type, string name, out PythonTypeSlot slot) {
            return type.TryResolveSlot(context, name, out slot);
        }

        public static T[] ConvertTupleToArray<T>(PythonTuple tuple) {
            T[] res = new T[tuple.__len__()];
            for (int i = 0; i < tuple.__len__(); i++) {
                try {
                    res[i] = (T)tuple[i]!;
                } catch (InvalidCastException) {
                    res[i] = Converter.Convert<T>(tuple[i]);
                }
            }
            return res;
        }

        #region Function helpers

        public static PythonGenerator MakeGenerator(PythonFunction function, MutableTuple data, object generatorCode) {
            if (!(generatorCode is Func<MutableTuple, object> next)) {
                next = ((LazyCode<Func<MutableTuple, object>>)generatorCode).EnsureDelegate();
            }

            return new PythonGenerator(function, next, data);
        }


        public static PythonCoroutine MakeCoroutine(PythonFunction function, MutableTuple data, object generatorCode) {
#if FEATURE_NET_ASYNC
            throw new System.InvalidOperationException("MakeCoroutine is unused under FEATURE_NET_ASYNC");
#else
            return new PythonCoroutine(MakeGenerator(function, data, generatorCode));
#endif
        }


        public static object MakeCoroutineWrapper(PythonGenerator generator) {
#if FEATURE_NET_ASYNC
            throw new System.InvalidOperationException("MakeCoroutineWrapper is unused under FEATURE_NET_ASYNC");
#else
            return new PythonCoroutine(generator);
#endif
        }


#if FEATURE_NET_ASYNC
        /// <summary>
        /// Converts an arbitrary value yielded into an <c>await</c> expression to a <see cref="Task{T}"/> of object
        /// that the DLR async runner can drive.
        /// </summary>
        public static Task<object?> AsTaskForAwait(object? value) {
            if (TryAsTaskForAwait(value, out Task<object?>? task)) {
                return task;
            }

            throw TypeError(
                "'{0}' object can't be awaited",
                PythonOps.GetPythonTypeName(value));
        }

        private static bool TryAsTaskForAwait(
            object? value,
            [NotNullWhen(true)] out Task<object?>? task) {
            task = value switch {
                null                    => Task.FromResult<object?>(null),
                PythonCoroutine coro    => coro.AsTask(),
                Task<object?> to        => to,
                Task t                  => BoxTaskResult(t),
#if NETCOREAPP
                // ValueTask / ValueTask<T>: convert to a regular Task via AsTask() and box Result if needed
                ValueTask<object?> vto  => vto.AsTask(),
                ValueTask vt            => BoxTaskResult(vt.AsTask()),
#endif
                _                       => null,
            };
            if (task is not null) return true;

            if (value is PythonGenerator generator &&
                (generator.gi_code.co_flags & (int)CompileFlags.CO_ITERABLE_COROUTINE) != 0) {
                Task<object?> iteratorTask = DriveAwaitIterator(
                    generator,
                    coordinator: null);
                task = iteratorTask;
                return true;
            }

            if (TryGetBoundAttr(value, "add_done_callback", out object? addDoneCallback) &&
                TryGetBoundAttr(value, "result", out object? resultMethod)) {
                task = ObservePythonFuture(value!, addDoneCallback!, resultMethod!);
                return true;
            }

#if NETCOREAPP
            // ValueTask<T> of arbitrary T
            Type valueType = value!.GetType();
            if (valueType.IsGenericType && valueType.GetGenericTypeDefinition() == typeof(ValueTask<>)) {
                var asTask = (Task)valueType.GetMethod("AsTask")!.Invoke(value, null)!;
                task = BoxTaskResult(asTask);
                return true;
            }
#endif

            // PEP 492 awaitable protocol fallback: any object exposing __await__ that returns an iterator
            // (user-defined awaitables, and the AsyncEnumeratorAwaitable produced by `async for` over IAsyncEnumerable<T>).
            // The native Task/coroutine/ValueTask fast paths above mean a plain `await Task` never reaches here.
            if (TryGetBoundAttr(value, "__await__", out object? awaitMethod)) {
                object? iterator = PythonCalls.Call(DefaultContext.Default, awaitMethod);
                if (!TryGetBoundAttr(DefaultContext.Default, iterator, "__next__", out _)) {
                    throw TypeError("__await__() returned non-iterator");
                }
                task = DriveAwaitIterator(
                    iterator,
                    coordinator: Microsoft.Scripting.Runtime.AsyncHelpers.CurrentCoordinator);
                return true;
            }

            return false;
        }

        private sealed class ObservedFutureState {
            public readonly TaskCompletionSource<object?> Completion = new();
            private readonly object _bridgesLock = new();
            private List<object>? _bridges;
            public object? Future;
            public readonly object ResultMethod;

            public ObservedFutureState(object future, object resultMethod) {
                Future = future;
                ResultMethod = resultMethod;
            }

            public void AddBridge(object bridge) {
                lock (_bridgesLock) {
                    (_bridges ??= []).Add(bridge);
                }
            }

            public List<object>? TakeBridges() {
                lock (_bridgesLock) {
                    List<object>? bridges = _bridges;
                    _bridges = null;
                    return bridges;
                }
            }
        }

        private static readonly ConditionalWeakTable<Task, ObservedFutureState>
            ObservedFutureTasks = new();

        private static readonly BuiltinFunction ObserveFutureCompletion = BuiltinFunction.MakeFunction(
            nameof(CompleteObservedFuture),
            new[] { typeof(PythonOps).GetMethod(nameof(CompleteObservedFuture), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)! },
            typeof(PythonOps));

        private static Task<object?> ObservePythonFuture(object future, object addDoneCallback, object resultMethod) {
            var state = new ObservedFutureState(future, resultMethod);
            ObservedFutureTasks.AddOrUpdate(state.Completion.Task, state);
            PythonOps.SetAttr(DefaultContext.Default, future, "__ironpython_future_state__", state);
            PythonCalls.Call(DefaultContext.Default, addDoneCallback, ObserveFutureCompletion);
            return state.Completion.Task;
        }

        internal static bool TryAddObservedFutureBridge(Task task, object bridge) {
            if (!ObservedFutureTasks.TryGetValue(task, out ObservedFutureState? state)
                || state.Future is null) {
                return false;
            }

            state.AddBridge(bridge);
            return true;
        }

        internal static bool TryCancelObservedFuture(
            Task task,
            Exception cancellation) {
            if (!ObservedFutureTasks.TryGetValue(task, out ObservedFutureState? state)
                || state.Future is not object future
                || !TryGetBoundAttr(
                    DefaultContext.Default,
                    future,
                    "cancel",
                    out object? cancel)) {
                return false;
            }

            try {
                object pythonCancellation = PythonExceptions.ToPython(cancellation);
                object? message = null;
                if (TryGetBoundAttr(
                        DefaultContext.Default,
                        pythonCancellation,
                        "args",
                        out object? args)
                    && args is PythonTuple tuple
                    && tuple.Count != 0) {
                    message = tuple[0];
                }
                object? cancelled = message is null
                    ? PythonCalls.Call(DefaultContext.Default, cancel)
                    : PythonCalls.Call(DefaultContext.Default, cancel, message);
                if (IsTrue(cancelled)) {
                    return true;
                }

                // The underlying Future may already hold a result whose
                // wakeup is still queued. Cancelling the Task at that point
                // must still cancel the await; complete its observation as
                // cancelled so the DLR body receives CancelledError first.
                state.Completion.TrySetCanceled();
                state.Future = null;
                ObservedFutureTasks.Remove(state.Completion.Task);
                return false;
            } catch {
                return false;
            }
        }

        [PythonHidden]
        private static void CompleteObservedFuture(object future) {
            CodeContext context = DefaultContext.Default;
            if (!TryGetBoundAttr(context, future, "__ironpython_future_state__", out object? value) ||
                value is not ObservedFutureState state) {
                return;
            }
            try {
                state.Completion.TrySetResult(PythonCalls.Call(context, state.ResultMethod));
            } catch (Exception exception) {
                state.Completion.TrySetException(exception);
            } finally {
                if (state.TakeBridges() is { } bridges) {
                    foreach (object bridge in bridges) {
                        CompletePendingFuture(bridge);
                    }
                }
                state.Future = null;
                ObservedFutureTasks.Remove(state.Completion.Task);
            }
        }

        private static void CompletePendingFuture(object future) {
            CodeContext context = DefaultContext.Default;
            if (TryGetBoundAttr(context, future, "done", out object? done)
                && !IsTrue(PythonCalls.Call(context, done))
                && TryGetBoundAttr(context, future, "set_result", out object? setResult)) {
                PythonCalls.Call(context, setResult, (object?)null);
            }
        }


        /// <summary>
        ///   Drives a Python awaitable's <c>__await__()</c> iterator to completion,
        ///   returning a Task{object?} that yields the awaitable's result.
        /// </summary>
        /// <remarks>
        ///   The iterator follows the generator/yield-from protocol: each step yields an awaitable (typically a Task) and the chain
        ///   terminates with <c>StopIteration</c> whose value is the <c>await</c> result. Mirrors the generator-pump <c>AsTask</c>,
        ///   but is async and at the Python-iterator level.
        /// </remarks>
        private static async Task<object?> DriveAwaitIterator(
            object? iterator,
            StrongBox<bool>? sawBareYield = null,
            AsyncSuspensionCoordinator? coordinator = null) {
            CodeContext context = DefaultContext.Default;
            // Generators feed the awaited result back via send();
            // plain iterators (e.g. iter([])) only support __next__() and ignore sent values.
            bool hasSend = TryGetBoundAttr(context, iterator, "send", out object? sendMethod);
            object? sendValue = null;
            while (true) {
                object? yielded;
                try {
                    if (sendValue is PythonCoroutine.IteratorThrow signal) {
                        if (signal.Error is GeneratorExitException) {
                            if (TryGetBoundAttr(context, iterator, "close", out object? close)) {
                                PythonCalls.Call(context, close);
                            }
                            throw signal.Error;
                        }
                        if (!TryGetBoundAttr(context, iterator, "throw", out object? inject)) throw signal.Error;
                        yielded = PythonCalls.Call(context, inject, PythonExceptions.ToPython(signal.Error));
                    } else {
                        yielded = hasSend
                            ? PythonCalls.Call(context, sendMethod, sendValue)
                            : Invoke(context, iterator, "__next__");
                    }
                } catch (StopIterationException e) {
                    return StopIterationValue(e);
                }
                // A [LightThrowing] __next__/send may return a light-exception sentinel rather than throwing — handle both forms.
                if (LightExceptions.IsLightException(yielded)) {
                    var clrExc = LightExceptions.GetLightException(yielded!);
                    if (clrExc is StopIterationException si) return StopIterationValue(si);
                    throw clrExc;
                }
                if (yielded is null) {
                    // A bare yield from a generator-based coroutine relinquishes control
                    // to the event loop for one iteration even though there is no awaited value.
                    sendValue = null;
                    if (sawBareYield is not null) sawBareYield.Value = true;
                    if (coordinator is not null) {
                        sendValue = await coordinator.WaitForYield(null);
                    } else {
                        await YieldToEventLoop();
                    }
                } else {
                    // The yielded value is itself awaitable — drive it and feed the result back in.
                    if (TryAsTaskForAwait(yielded, out Task<object?>? awaited)) {
                        sendValue = await awaited;
                    } else if (coordinator is not null) {
                        // Preserve a yielded generator-based coroutine value until send(value).
                        if (sawBareYield is not null) sawBareYield.Value = true;
                        sendValue = await coordinator.WaitForYield(yielded);
                    } else {
                        throw TypeError(
                            "'{0}' object can't be awaited",
                            PythonOps.GetPythonTypeName(yielded));
                    }
                }
            }

            static object? StopIterationValue(StopIterationException e)
                => ((IPythonAwareException)e).PythonException is PythonExceptions._StopIteration si ? si.value : null;
        }

        private static Task YieldToEventLoop() {
            var completion = new TaskCompletionSource<object?>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            ThreadPool.QueueUserWorkItem(
                static state => ((TaskCompletionSource<object?>)state!).TrySetResult(null),
                completion);
            return completion.Task;
        }


        /// <summary>
        ///   Converts any Task/Task{T} to a Task{object?}, boxing the Result if needed, and propagating cancellation and exceptions.
        /// </summary>
        private static Task<object?> BoxTaskResult(Task task) {
            Debug.Assert(task is not Task<object?>, "BoxTaskResult is suboptimal for Task<object?>");
            Type tp = task.GetType();
            var tcs = new TaskCompletionSource<object?>();
            task.ContinueWith(t => {
                if (t.IsCanceled) tcs.SetCanceled();
                else if (t.IsFaulted) tcs.SetException(t.Exception!.InnerException ?? t.Exception);
                else tcs.SetResult(!tp.IsGenericType ? null : (object?)tp.GetProperty("Result")!.GetValue(t));
            }, TaskContinuationOptions.ExecuteSynchronously);
            return tcs.Task;
        }

        /// <summary>
        ///   Wraps an sync function's deferred <see cref="Task"/> thunk in a <see cref="PythonCoroutine"/>
        ///   for the caller of <c>async def</c>.
        /// </summary>
        /// <remarks>
        ///   The thunk is invoked lazily on first drive (send/AsTask), so calling an <c>async def</c> is side-effect-free until the coroutine
        ///   is awaited (PEP 492).
        ///   The supplied <see cref="AsyncInterruptSource"/> is the one the body's driver,
        ///   <see cref="Microsoft.Scripting.Runtime.AsyncHelpers.DriveAsync"/>, uses — the coroutine uses it to implement <c>coro.throw(exc)</c>.
        /// </remarks>
        public static PythonCoroutine MakeAsyncCoroutine(
            PythonFunction function,
            Func<Task<object?>> taskFactory,
            AsyncInterruptSource interrupts,
            AsyncSuspensionCoordinator coordinator) {
            return new PythonCoroutine(taskFactory, function.__name__, function.__code__, interrupts, function.Context, coordinator);
        }

        /// <summary>
        /// Wraps module code compiled with <c>PyCF_ALLOW_TOP_LEVEL_AWAIT</c>.
        /// </summary>
        public static PythonCoroutine MakeTopLevelAsyncCoroutine(
            string name,
            Func<Task<object?>> taskFactory,
            FunctionCode code,
            CodeContext context,
            AsyncInterruptSource interrupts,
            AsyncSuspensionCoordinator coordinator) {
            return new PythonCoroutine(
                taskFactory,
                name,
                code,
                interrupts,
                context,
                coordinator);
        }

        /// <summary>
        /// Executes module code wrapped in a function object, as used by
        /// <c>types.FunctionType(code, globals)</c>.
        /// </summary>
        public static object CallModuleFunction(PythonFunction function) {
            if (function.__code__.co_freevars.Count != 0) {
                return function.__code__.Call(
                    function.Context,
                    allowFreeVariables: true);
            }
            CodeContext evalContext = Builtin.GetExecEvalScope(
                function.Context,
                function.Context.GlobalDict,
                null,
                copyModule: false,
                setBuiltinsToModule: false);
            return function.__code__.Call(
                evalContext,
                allowFreeVariables: true);
        }


        /// <summary>
        ///   Wraps an async-generator's <see cref="IAsyncEnumerable{T}"/> (from
        ///   AsyncEnumerableExpression / DriveAsyncEnumerable) in a <see cref="PythonAsyncGenerator"/> for the
        ///   caller of an <c>async def</c> with <c>yield</c>.
        /// </summary>
        /// <param name="sendSlot">
        ///   carries the value of yield to deliver: <c>x = yield z</c> (asend).
        /// </param>
        /// <param name="throwSlot">
        ///   carries an exception to rethrow at the yield resume (athrow/aclose).
        /// </param>
        public static PythonAsyncGenerator MakeAsyncGenerator(PythonFunction function, IAsyncEnumerable<object?> source, StrongBox<object?> sendSlot, StrongBox<System.Exception?> throwSlot, CancellationTokenSource cts) {
            return new PythonAsyncGenerator(source, sendSlot, throwSlot, cts, function.__name__);
        }
#endif

        public static object MakeGeneratorExpression(
            CodeContext context,
            object function,
            object input) {
            PythonFunction func = (PythonFunction)function;
            return PythonCalls.Call(context, func, input)!;
        }

        public static object MakeInterpolation(
            object? value,
            string expression,
            string? conversion,
            object? formatSpec) {
            return new InterpolationObject(
                value,
                expression,
                conversion,
                formatSpec is null ? string.Empty : ToString(formatSpec));
        }

        public static object MakeTemplate(
            string[] strings,
            object[] interpolations) {
            if (strings.Length != interpolations.Length + 1) {
                throw new InvalidOperationException(
                    "Template requires one more string than interpolation.");
            }
            var parts = new List<object>(strings.Length + interpolations.Length);
            for (int i = 0; i < interpolations.Length; i++) {
                parts.Add(strings[i]);
                parts.Add(interpolations[i]);
            }
            parts.Add(strings[strings.Length - 1]);
            return new TemplateObject(parts.ToArray());
        }

        public static void InitializeTemplateTypes() {
            DynamicHelpers.GetPythonTypeFromType(typeof(TemplateObject))
                .SetModuleName("string.templatelib");
            DynamicHelpers.GetPythonTypeFromType(typeof(InterpolationObject))
                .SetModuleName("string.templatelib");
        }

        public static FunctionCode MakeFunctionCode(CodeContext/*!*/ context, string name, string documentation, string[] parameterNames, int argCount, int positionalOnlyArgCount, FunctionAttributes flags, int startIndex, int endIndex, string path, Delegate code, string[] freeVars, string[] names, string[] cellVars, string[] varNames, int localCount) {
            Compiler.Ast.SerializedScopeStatement scope = new Compiler.Ast.SerializedScopeStatement(name, parameterNames, argCount, positionalOnlyArgCount, flags, startIndex, endIndex, path, freeVars, names, cellVars, varNames);

            return new FunctionCode(context.LanguageContext, code, scope, documentation, localCount);
        }

        public static AnnotationFunction MakeAnnotationFunction(
            string[] names,
            string[] sources,
            Func<object>[] evaluators,
            bool stringOnly) {
            return new AnnotationFunction(names, sources, evaluators, stringOnly);
        }

        public static AnnotationFunction MakeLazyAnnotationFunction(
            CodeContext context,
            string[] names,
            string[] sources,
            bool stringOnly) {
            return new AnnotationFunction(context, names, sources, stringOnly);
        }

        public static AnnotationFunction MakeLazyAnnotationFunction(
            CodeContext context,
            PythonDictionary locals,
            string[] names,
            string[] sources,
            Func<object>[] evaluators,
            bool stringOnly) {
            return new AnnotationFunction(
                context,
                locals,
                names,
                sources,
                evaluators,
                stringOnly);
        }

        public static PythonDictionary GetLocalSnapshot(CodeContext context) {
            return Builtin.locals(context) as PythonDictionary ?? context.Dict;
        }

        public static object? GetModuleSpec(CodeContext context)
            => context.TryGetVariable("__spec__", out object? spec) ? spec : null;

        public static PythonDictionary MakeAnnotationLocals(
            CodeContext context,
            string[] names,
            ClosureCell[] cells) {
            var locals = new PythonDictionary(GetLocalSnapshot(context));
            for (int i = 0; i < names.Length; i++) {
                locals[names[i]] = cells[i];
            }
            return locals;
        }

        public static void SetShadowedTypeParameter(
            CodeContext context,
            string name,
            object? value) {
            if (context.TryGetVariable("__shadowed_type_params__", out object? storage)
                && storage is PythonDictionary dictionary) {
                dictionary[name] = value;
            }
        }

        [NoSideEffects]
        public static object MakeFunction(
            CodeContext/*!*/ context,
            FunctionCode funcInfo,
            object modName,
            object[] defaults,
            PythonDictionary kwdefaults,
            PythonDictionary annotations,
            object? annotate = null) {
            var function = new PythonFunction(
                context,
                funcInfo,
                modName,
                defaults,
                kwdefaults,
                annotations,
                null,
                annotate);
            if (annotate is AnnotationFunction annotationFunction) {
                annotationFunction.SetOwner(function);
            }
            return function;
        }

        [NoSideEffects]
        public static object MakeFunctionDebug(
            CodeContext/*!*/ context,
            FunctionCode funcInfo,
            object modName,
            object[] defaults,
            PythonDictionary kwdefaults,
            PythonDictionary annotations,
            Delegate target,
            object? annotate = null) {
            funcInfo.SetDebugTarget(context.LanguageContext, target);

            var function = new PythonFunction(
                context,
                funcInfo,
                modName,
                defaults,
                kwdefaults,
                annotations,
                null,
                annotate);
            if (annotate is AnnotationFunction annotationFunction) {
                annotationFunction.SetOwner(function);
            }
            return function;
        }

        public static CodeContext FunctionGetContext(PythonFunction func) {
            return func.Context;
        }

        public static object FunctionGetDefaultValue(PythonFunction func, int index) {
            return func.Defaults[index];
        }

        public static object? FunctionGetKeywordOnlyDefaultValue(PythonFunction func, int index) {
            if (func.__kwdefaults__ is null) return null;
            var argName = func.ArgNames[index];
            func.__kwdefaults__.TryGetValue(argName, out object res);
            return res;
        }

        public static int FunctionGetCompatibility(PythonFunction func) {
            return func.FunctionCompatibility;
        }

        public static int FunctionGetID(PythonFunction func) {
            return func.FunctionID;
        }

        public static Delegate FunctionGetTarget(PythonFunction func) {
            return func.__code__.Target;
        }

        public static Delegate FunctionGetLightThrowTarget(PythonFunction func) {
            return func.__code__.LightThrowTarget;
        }

        public static void FunctionPushFrame(PythonContext context) {
            int depth = PythonFunction.AddRecursionDepth(1);
            // Large CLR frames can exhaust a thread's stack before the configured Python limit.
            if (depth > context.RecursionLimit || (depth >= 32 && !RuntimeHelpers.TryEnsureSufficientExecutionStack())) {
                throw PythonOps.RecursionError("maximum recursion depth exceeded");
            }
        }

        public static void FunctionPushFrameCodeContext(CodeContext context) {
            FunctionPushFrame(context.LanguageContext);
        }

        public static void FunctionPopFrame() {
            PythonFunction.AddRecursionDepth(-1);
        }

        #endregion

        /// <summary>
        /// Convert object to a given type. This code is equivalent to NewTypeMaker.EmitConvertFromObject
        /// except that it happens at runtime instead of compile time.
        /// </summary>
        public static T ConvertFromObject<T>(object obj) {
            Type toType = typeof(T);
            object? result;
            MethodInfo fastConvertMethod = PythonBinder.GetFastConvertMethod(toType);
            if (fastConvertMethod != null) {
                result = fastConvertMethod.Invoke(null, new object[] { obj });
            } else if (typeof(Delegate).IsAssignableFrom(toType)) {
                result = Converter.ConvertToDelegate(obj, toType);
            } else {
                result = obj;
            }
            return (T)result!;
        }

        public static DynamicMetaObjectBinder MakeComplexCallAction(int count, bool list, string[] keywords) {
            Argument[] infos = CompilerHelpers.MakeRepeatedArray(Argument.Simple, count + keywords.Length);
            if (list) {
                infos[checked(count - 1)] = new Argument(ArgumentType.List);
            }
            for (int i = 0; i < keywords.Length; i++) {
                infos[count + i] = new Argument(keywords[i]);
            }

            return DefaultContext.DefaultPythonContext.Invoke(
                new CallSignature(infos)
            );
        }

        public static DynamicMetaObjectBinder MakeSimpleCallAction(int count) {
            return DefaultContext.DefaultPythonContext.Invoke(
                new CallSignature(CompilerHelpers.MakeRepeatedArray(Argument.Simple, count))
            );
        }

        [LightThrowing]
        public static object? GeneratorCheckThrowableAndReturnSendValue(object self) {
            return ((PythonGenerator)self).CheckThrowableAndReturnSendValue();
        }

        public static ItemEnumerable CreateItemEnumerable(CodeContext context, object source, object callable, CallSite<Func<CallSite, CodeContext, object, int, object>> site) {
            return new ItemEnumerable(context, source, callable, site);
        }

        public static DictionaryKeyEnumerator MakeDictionaryKeyEnumerator(PythonDictionary dict) {
            return new DictionaryKeyEnumerator(dict._storage);
        }

        public static IEnumerable CreatePythonEnumerable(CodeContext context, object baseObject) {
            return PythonEnumerable.Create(context, baseObject);
        }

        public static IEnumerator CreateItemEnumerator(CodeContext context, object source, object callable, CallSite<Func<CallSite, CodeContext, object, int, object>> site) {
            return new ItemEnumerator(context, source, callable, site);
        }

        public static IEnumerator CreatePythonEnumerator(CodeContext context, object baseObject) {
            return PythonEnumerator.Create(context, baseObject);
        }

        public static bool ContainsFromEnumerable(CodeContext/*!*/ context, object enumerable, object value) {
            if (!(enumerable is IEnumerator ie)) {
                if (enumerable is IEnumerable ienum) {
                    ie = ienum.GetEnumerator();
                } else {
                    ie = Converter.ConvertToIEnumerator(enumerable);
                }
            }

            while (ie.MoveNext()) {
                if (IsOrEqualsRetBool(context, ie.Current, value)) {
                    return true;
                }
            }
            return false;
        }

        public static object PythonTypeGetMember(CodeContext/*!*/ context, PythonType type, object instance, string name) {
            return type.GetMember(context, instance, name);
        }

        [NoSideEffects]
        public static object CheckUninitializedFree(object value, string name) {
            if (value == Uninitialized.Instance) {
                throw new UnboundNameException(
                    $"cannot access free variable '{name}' where it is not associated with a value in enclosing scope");
            }
            return value;
        }

        [NoSideEffects]
        public static object CheckUninitializedLocal(object value, string name) {
            if (value == Uninitialized.Instance) {
                throw new UnboundLocalException($"local variable '{name}' referenced before assignment");
            }
            return value;
        }

        public static object PythonTypeSetCustomMember(CodeContext/*!*/ context, PythonType self, string name, object value) {
            self.SetCustomMember(context, name, value);
            return value;
        }

        public static object? PythonTypeDeleteCustomMember(CodeContext/*!*/ context, PythonType self, string name) {
            self.DeleteCustomMember(context, name);
            return null;
        }

        public static object CallAstConstructorWithKeywordArgs(
            CodeContext/*!*/ context,
            PythonType pythonType,
            object[] args,
            PythonDictionary keywordArguments) {
            return IronPython.Modules._ast.AST.CreateInstance(
                context,
                pythonType,
                keywordArguments,
                args);
        }

        public static object CallAstReplaceWithKeywordArgs(
            CodeContext/*!*/ context,
            object instance,
            PythonDictionary keywordArguments) {
            return ((IronPython.Modules._ast.AST)instance).__replace__(
                context,
                keywordArguments);
        }

        public static bool IsPythonType(PythonType type) {
            return type.IsPythonType;
        }

        public static object? PublishModule(CodeContext/*!*/ context, string name) {
            context.LanguageContext.SystemStateModules.TryGetValue(name, out object? original);
            var module = ((PythonScopeExtension)context.GlobalScope.GetExtension(context.LanguageContext.ContextId)!).Module;
            context.LanguageContext.SystemStateModules[name] = module;
            return original;
        }

        public static void RemoveModule(CodeContext/*!*/ context, string name, object? oldValue) {
            if (oldValue != null) {
                context.LanguageContext.SystemStateModules[name] = oldValue;
            } else {
                context.LanguageContext.SystemStateModules.Remove(name);
            }
        }

        public static Ellipsis Ellipsis => Ellipsis.Value;

        [EditorBrowsable(EditorBrowsableState.Never)]
        public static NotImplementedType NotImplemented => NotImplementedType.Value;

        public static void ListAddForComprehension(PythonList l, object? o) {
            l.AddNoLock(o);
        }

        public static void SetUpdateForComprehension(SetCollection s, object? o) {
            s.update(o);
        }

        public static void SetAddForComprehension(SetCollection s, object? o) {
            s._items.AddNoLock(o);
        }

        public static void DictAddForComprehension(PythonDictionary d, object? k, object? v) {
            d._storage.AddNoLock(ref d._storage, k, v);
        }

        public static void ModuleStarted(CodeContext/*!*/ context, ModuleOptions features) {
            context.ModuleContext.Features |= features;
        }

        public static void Warn(CodeContext/*!*/ context, PythonType category, string message, params object?[] args) {
            WarnWithStackLevel(context, category, 2, message, args);
        }

        public static void WarnWithStackLevel(
            CodeContext/*!*/ context,
            PythonType category,
            int stackLevel,
            string message,
            params object?[] args) {
            PythonContext pc = context.LanguageContext;
            object? warnings = pc.GetWarningsModule();
            object? warn = null;

            if (warnings != null) {
                warn = PythonOps.GetBoundAttr(context, warnings, "warn");
            }

            message = FormatWarning(message, args);

            if (warn == null) {
                PythonOps.PrintWithDest(context, pc.SystemStandardError, $"warning: {category.Name}: {message}");
            } else {
                PythonCalls.Call(context, warn, message, category, stackLevel);
            }
        }

        public static void ShowWarning(CodeContext/*!*/ context, PythonType category, string message, string? filename, int lineNo) {
            PythonContext pc = context.LanguageContext;
            object? warnings = pc.GetWarningsModule();
            object? warn = null;

            if (warnings != null) {
                warn = PythonOps.GetBoundAttr(context, warnings, "showwarning");
            }

            if (warn == null) {
                PythonOps.PrintWithDest(context, pc.SystemStandardError, $"{filename}:{lineNo}: {category.Name}: {message}");
            } else {
                PythonCalls.Call(context, warn, message, category, filename ?? "", lineNo);
            }
        }

        private static string FormatWarning(string message, object?[] args) {
            for (int i = 0; i < args.Length; i++) {
                args[i] = PythonOps.ToString(args[i]);
            }

            message = string.Format(message, args);
            return message;
        }

        public static DynamicMetaObjectBinder MakeComboAction(CodeContext/*!*/ context, DynamicMetaObjectBinder opBinder, DynamicMetaObjectBinder convBinder) {
            return context.LanguageContext.BinaryOperationRetType((PythonBinaryOperationBinder)opBinder, (PythonConversionBinder)convBinder);
        }

        public static DynamicMetaObjectBinder MakeInvokeAction(CodeContext/*!*/ context, CallSignature signature) {
            return context.LanguageContext.Invoke(signature);
        }

        public static DynamicMetaObjectBinder MakeGetAction(CodeContext/*!*/ context, string name, bool isNoThrow) {
            return context.LanguageContext.GetMember(name);
        }

        public static DynamicMetaObjectBinder MakeCompatGetAction(CodeContext/*!*/ context, string name) {
            return context.LanguageContext.CompatGetMember(name, false);
        }

        public static DynamicMetaObjectBinder MakeCompatInvokeAction(CodeContext/*!*/ context, CallInfo callInfo) {
            return context.LanguageContext.CompatInvoke(callInfo);
        }

        public static DynamicMetaObjectBinder MakeCompatConvertAction(CodeContext/*!*/ context, Type toType, bool isExplicit) {
            return context.LanguageContext.Convert(toType, isExplicit ? ConversionResultKind.ExplicitCast : ConversionResultKind.ImplicitCast).CompatBinder;
        }

        public static DynamicMetaObjectBinder MakeSetAction(CodeContext/*!*/ context, string name) {
            return context.LanguageContext.SetMember(name);
        }

        public static DynamicMetaObjectBinder MakeDeleteAction(CodeContext/*!*/ context, string name) {
            return context.LanguageContext.DeleteMember(name);
        }

        public static DynamicMetaObjectBinder MakeConversionAction(CodeContext/*!*/ context, Type type, ConversionResultKind kind) {
            return context.LanguageContext.Convert(type, kind);
        }

        public static DynamicMetaObjectBinder MakeTryConversionAction(CodeContext/*!*/ context, Type type, ConversionResultKind kind) {
            return context.LanguageContext.Convert(type, kind);
        }

        public static DynamicMetaObjectBinder MakeOperationAction(CodeContext/*!*/ context, int operationName) {
            return context.LanguageContext.Operation((PythonOperationKind)operationName);
        }

        public static DynamicMetaObjectBinder MakeUnaryOperationAction(CodeContext/*!*/ context, ExpressionType expressionType) {
            return context.LanguageContext.UnaryOperation(expressionType);
        }

        public static DynamicMetaObjectBinder MakeBinaryOperationAction(CodeContext/*!*/ context, ExpressionType expressionType) {
            return context.LanguageContext.BinaryOperation(expressionType);
        }

        public static DynamicMetaObjectBinder MakeGetIndexAction(CodeContext/*!*/ context, int argCount) {
            return context.LanguageContext.GetIndex(argCount);
        }

        public static DynamicMetaObjectBinder MakeSetIndexAction(CodeContext/*!*/ context, int argCount) {
            return context.LanguageContext.SetIndex(argCount);
        }

        public static DynamicMetaObjectBinder MakeDeleteIndexAction(CodeContext/*!*/ context, int argCount) {
            return context.LanguageContext.DeleteIndex(argCount);
        }

        public static DynamicMetaObjectBinder MakeGetSliceBinder(CodeContext/*!*/ context) {
            return context.LanguageContext.GetSlice;
        }

        public static DynamicMetaObjectBinder MakeSetSliceBinder(CodeContext/*!*/ context) {
            return context.LanguageContext.SetSliceBinder;
        }

        public static DynamicMetaObjectBinder MakeDeleteSliceBinder(CodeContext/*!*/ context) {
            return context.LanguageContext.DeleteSlice;
        }

#if FEATURE_REFEMIT
        /// <summary>
        /// Provides access to AppDomain.DefineDynamicAssembly which cannot be called from a DynamicMethod
        /// </summary>
        public static AssemblyBuilder DefineDynamicAssembly(AssemblyName name, AssemblyBuilderAccess access) {
#if FEATURE_ASSEMBLYBUILDER_DEFINEDYNAMICASSEMBLY
            return AssemblyBuilder.DefineDynamicAssembly(name, access);
#else
            return AppDomain.CurrentDomain.DefineDynamicAssembly(name, access);
#endif
        }

        /// <summary>
        /// Generates a new delegate type.  The last type in the array is the return type.
        /// </summary>
        public static Type/*!*/ MakeNewCustomDelegate(Type/*!*/[]/*!*/ types) {
            return MakeNewCustomDelegate(types, null);
        }

        /// <summary>
        /// Generates a new delegate type.  The last type in the array is the return type.
        /// </summary>
        public static Type/*!*/ MakeNewCustomDelegate(Type/*!*/[]/*!*/ types, CallingConvention? callingConvention) {
            const MethodAttributes CtorAttributes = MethodAttributes.RTSpecialName | MethodAttributes.HideBySig | MethodAttributes.Public;
            const MethodImplAttributes ImplAttributes = MethodImplAttributes.Runtime | MethodImplAttributes.Managed;
            const MethodAttributes InvokeAttributes = MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.NewSlot | MethodAttributes.Virtual;

            Type returnType = types[types.Length - 1];
            Type[] parameters = ArrayUtils.RemoveLast(types);

            TypeBuilder builder = Snippets.Shared.DefineDelegateType("Delegate" + types.Length);
            builder.DefineConstructor(CtorAttributes, CallingConventions.Standard, _DelegateCtorSignature).SetImplementationFlags(ImplAttributes);
            builder.DefineMethod("Invoke", InvokeAttributes, returnType, parameters).SetImplementationFlags(ImplAttributes);

            if (callingConvention != null) {
                builder.SetCustomAttribute(new CustomAttributeBuilder(
                    typeof(UnmanagedFunctionPointerAttribute).GetConstructor(new[] { typeof(CallingConvention) })!,
                    new object[] { callingConvention })
                );
            }

            return builder.CreateTypeInfo()!;
        }

        /// <summary>
        /// Provides the entry point for a compiled module.  The stub exe calls into InitializeModule which
        /// does the actual work of adding references and importing the main module.  Upon completion it returns
        /// the exit code that the program reported via SystemExit or 0.
        /// </summary>
        public static int InitializeModule(Assembly/*!*/ precompiled, string/*!*/ main, string[] references) {
            return InitializeModuleEx(precompiled, main, references, false, null);
        }

        /// <summary>
        /// Provides the entry point for a compiled module.  The stub exe calls into InitializeModule which
        /// does the actual work of adding references and importing the main module.  Upon completion it returns
        /// the exit code that the program reported via SystemExit or 0.
        /// </summary>
        public static int InitializeModuleEx(Assembly/*!*/ precompiled, string/*!*/ main, string[] references, bool ignoreEnvVars) {
            return InitializeModuleEx(precompiled, main, references, ignoreEnvVars, null);
        }


        public static int InitializeModuleEx(Assembly/*!*/ precompiled, string/*!*/ main, string[] references, bool ignoreEnvVars, Dictionary<string, object>? options) {
            ContractUtils.RequiresNotNull(precompiled, nameof(precompiled));
            ContractUtils.RequiresNotNull(main, nameof(main));

            if (options == null) {
                options = new Dictionary<string, object>();
            }
            options["Arguments"] = Environment.GetCommandLineArgs();

            var pythonEngine = Python.CreateEngine(options);

            var pythonContext = (PythonContext)HostingHelpers.GetLanguageContext(pythonEngine);

            if (!ignoreEnvVars) {
                int pathIndex = pythonContext.PythonOptions.SearchPaths.Count;
                string? path = Environment.GetEnvironmentVariable("IRONPYTHONPATH");
                if (path != null && path.Length > 0) {
                    string[] paths = path.Split(Path.PathSeparator);
                    foreach (string p in paths) {
                        pythonContext.InsertIntoPath(pathIndex++, p);
                    }
                }
                // TODO: add more environment variable setup here...
            }

            foreach (var scriptCode in SavableScriptCode.LoadFromAssembly(pythonContext.DomainManager, precompiled)) {
                pythonContext.GetCompiledLoader().AddScriptCode(scriptCode);
            }

            if (references != null) {
                foreach (string referenceName in references) {
                    pythonContext.DomainManager.LoadAssembly(Assembly.Load(new AssemblyName(referenceName)));
                }
            }

            ModuleContext modCtx = new ModuleContext(new PythonDictionary(), pythonContext);
            // import __main__
            try {
                Importer.Import(modCtx.GlobalContext, main, PythonTuple.EMPTY, 0);
            } catch (SystemExitException ex) {
                return ex.GetExitCode(out _);
            }

            return 0;
        }
#endif

        public static CodeContext GetPythonTypeContext(PythonType pt) {
            return pt.PythonContext.SharedContext;
        }

        public static Delegate GetDelegate(CodeContext/*!*/ context, object target, Type type) {
            return context.LanguageContext.DelegateCreator.GetDelegate(target, type);
        }

        [Obsolete("Use Bytes(IList<byte>) instead.")]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static Bytes MakeBytes(byte[] bytes) {
            return Bytes.Make(bytes);
        }

        public static byte[] MakeByteArray(this string s) {
            return StringOps.Latin1Encoding.GetBytes(s);
        }

        public static string MakeString(this IList<byte> bytes) {
            return MakeString(bytes, bytes.Count);
        }

        internal static string MakeString(this IList<byte> bytes, int maxBytes) {
            return MakeString(bytes, 0, maxBytes);
        }

        internal static string MakeString(this IList<byte> bytes, int startIdx, int maxBytes) {
            Debug.Assert(startIdx >= 0);

            if (bytes.Count < maxBytes) maxBytes = bytes.Count;
            if (maxBytes <= 0 || startIdx >= bytes.Count) return string.Empty;

            byte[] byteArr = (bytes is byte[] arr) ? arr : bytes.ToArray();
            return StringOps.Latin1Encoding.GetString(byteArr, startIdx, maxBytes);
        }

        internal static string MakeString(this ReadOnlySpan<byte> bytes) {
            if (bytes.IsEmpty) {
                return string.Empty;
            } else {
                return StringOps.Latin1Encoding.GetString(bytes);
            }
        }

        /// <summary>
        /// Called from generated code, helper to remove a name
        /// </summary>
        public static void RemoveName(CodeContext/*!*/ context, string name) {
            if (!context.TryRemoveVariable(name)) {
                throw PythonOps.NameError(name);
            }
        }

        /// <summary>
        /// Called from generated code, helper to do name lookup
        /// </summary>
        public static object? LookupName(CodeContext/*!*/ context, string name) {
            object? value;
            if (name is "__build_type_alias__" or "__build_generic_base__" or "__build_type_parameter__"
                && context.TryLookupBuiltin(name, out value)) {
                return value;
            }
            if (context.TryLookupName(name, out value)) {
                return value;
            } else if (context.TryLookupBuiltin(name, out value)) {
                return value;
            }

            throw PythonOps.NameError(name);
        }

        public static object GetCompilerIntrinsic(CodeContext context, string name) {
            if (name is "__build_type_alias__" or "__build_generic_base__" or "__build_type_parameter__"
                && context.TryLookupBuiltin(name, out object? value)) {
                return value!;
            }
            throw PythonOps.NameError(name);
        }

        public static object? LookupLocalName(CodeContext context, string name, object? defaultValue) {
            if (name is "__build_type_alias__" or "__build_generic_base__" or "__build_type_parameter__"
                && context.TryLookupBuiltin(name, out object? intrinsic)) {
                return intrinsic;
            }
            if (context.TryGetVariable(name, out object? value)) {
                return value;
            }
            return LightExceptions.CheckAndThrow(defaultValue);
        }

        /// <summary>
        /// Called from generated code, helper to do name assignment
        /// </summary>
        public static object SetName(CodeContext/*!*/ context, string name, object value) {
            if (name == "__conditional_annotations__") {
                throw PythonOps.TypeError(
                    "cannot rebind __conditional_annotations__");
            }
            if (name == "__annotations__") {
                context.Dict.Remove("__annotate__");
            }
            context.SetVariable(name, value);
            return value;
        }

        public static void SetNameFromCurrentFrame(string name, object value) {
            TraceBackFrame frame =
                SysModule._getframeImpl(DefaultContext.Default);
            SetName(frame.Context, name, value);
        }

        public static object LookupNameFromCurrentFrame(string name) {
            TraceBackFrame frame =
                SysModule._getframeImpl(DefaultContext.Default);
            return LookupName(frame.Context, name)!;
        }

        /// <summary>
        /// Returns an IntPtr in the proper way to CPython - an int or a Python long
        /// </summary>
        public static object/*!*/ ToPython(this IntPtr handle) {
            long value = handle.ToInt64();
            if (value >= int.MinValue && value <= int.MaxValue) {
                return ScriptingRuntimeHelpers.Int32ToObject((int)value);
            }

            return (BigInteger)value;
        }

        #region Global Access

        public static CodeContext/*!*/ CreateLocalContext(CodeContext/*!*/ outerContext, MutableTuple boxes, string[] args, int numFreeVars, int arg0Idx, bool newAttribStorage) {
            return CreateLocalContext(
                outerContext,
                boxes,
                args,
                numFreeVars,
                arg0Idx,
                newAttribStorage,
                isClassNamespace: false);
        }

        public static CodeContext/*!*/ CreateClassLocalContext(CodeContext/*!*/ outerContext, MutableTuple boxes, string[] args, int numFreeVars, int arg0Idx, bool newAttribStorage) {
            Debug.Assert(!newAttribStorage);
            return CreateLocalContext(
                outerContext,
                boxes,
                args,
                numFreeVars,
                arg0Idx,
                newAttribStorage: false,
                isClassNamespace: true);
        }

        private static CodeContext/*!*/ CreateLocalContext(
            CodeContext/*!*/ outerContext,
            MutableTuple boxes,
            string[] args,
            int numFreeVars,
            int arg0Idx,
            bool newAttribStorage,
            bool isClassNamespace) {
            DictionaryStorage attribs;
            if (newAttribStorage) {
                attribs = new CommonDictionaryStorage();
            } else {
                attribs = outerContext.Dict._storage is RuntimeVariablesDictionaryStorage vars ?
                    vars.Storage : outerContext.Dict._storage;
            }

            return new CodeContext(
                new PythonDictionary(
                    new RuntimeVariablesDictionaryStorage(
                        boxes,
                        args,
                        numFreeVars,
                        arg0Idx,
                        attribs,
                        isClassNamespace)
                ),
                outerContext.ModuleContext
            );
        }

        public static CodeContext/*!*/ GetGlobalContext(CodeContext/*!*/ context) {
            return context.ModuleContext.GlobalContext;
        }

        public static ClosureCell/*!*/ MakeClosureCell() {
            return new ClosureCell(Uninitialized.Instance);
        }

        public static ClosureCell/*!*/ MakeClosureCellWithValue(object initialValue) {
            return new ClosureCell(initialValue);
        }

        public static MutableTuple/*!*/ GetClosureTupleFromFunction(PythonFunction/*!*/ function) {
            return GetClosureTupleFromContext(function.Context);
        }

        public static MutableTuple/*!*/ GetClosureTupleFromGenerator(PythonGenerator/*!*/ generator) {
            return GetClosureTupleFromContext(generator.Context);
        }

        public static MutableTuple/*!*/ GetClosureTupleFromContext(CodeContext/*!*/ context) {
            return ((RuntimeVariablesDictionaryStorage)context.Dict._storage).Tuple;
        }

        public static CodeContext/*!*/ GetParentContextFromFunction(PythonFunction/*!*/ function) {
            return function.Context;
        }

        public static CodeContext/*!*/ GetParentContextFromGenerator(PythonGenerator/*!*/ generator) {
            return generator.Context;
        }

        public static object? GetGlobal(CodeContext/*!*/ context, string name) {
            return GetVariable(context, name, true, false);
        }

        public static object? GetLocal(CodeContext/*!*/ context, string name) {
            return GetVariable(context, name, false, false);
        }

        internal static object? GetVariable(CodeContext/*!*/ context, string name, bool isGlobal, bool lightThrow) {
            object? res;
            if (isGlobal) {
                if (name is "__build_type_alias__" or "__build_generic_base__" or "__build_type_parameter__") {
                    var intrinsicBuiltins = context.GetBuiltinsDict();
                    if (intrinsicBuiltins is not null
                        && intrinsicBuiltins.TryGetValue(name, out res)) {
                        return res;
                    }
                }
                if (context.TryGetGlobalVariable(name, out res)) {
                    return res;
                }
            } else {
                if (context.TryLookupName(name, out res)) {
                    return res;
                }
            }

            var builtins = context.GetBuiltinsDict();
            if (builtins != null && builtins.TryGetValue(name, out res)) {
                return res;
            }

            var ex = NameError(name);
            if (lightThrow) {
                return LightExceptions.Throw(ex);
            }
            throw ex;
        }

        public static object? RawGetGlobal(CodeContext/*!*/ context, string name) {
            if (context.TryGetGlobalVariable(name, out object? res)) {
                return res;
            }

            return Uninitialized.Instance;
        }

        public static object? RawGetLocal(CodeContext/*!*/ context, string name) {
            if (context.TryLookupName(name, out object? res)) {
                return res;
            }

            return Uninitialized.Instance;
        }

        public static void SetGlobal(CodeContext/*!*/ context, string name, object value) {
            if (name == "__annotations__") {
                context.GlobalDict.Remove("__annotate__");
            }
            context.SetGlobalVariable(name, value);
        }

        public static void SetLocal(CodeContext/*!*/ context, string name, object value) {
            if (name == "__annotations__") {
                context.Dict.Remove("__annotate__");
            }
            context.SetVariable(name, value);
        }

        public static void DeleteGlobal(CodeContext/*!*/ context, string name) {
            if (context.TryRemoveGlobalVariable(name)) {
                return;
            }

            throw NameError(name);
        }

        public static void DeleteLocal(CodeContext/*!*/ context, string name) {
            if (context.TryRemoveVariable(name)) {
                return;
            }

            throw NameError(name);
        }

        public static PythonGlobal/*!*/[]? GetGlobalArrayFromContext(CodeContext/*!*/ context) {
            return context.GetGlobalArray();
        }

        #endregion

        #region Exception Factories

        public static Exception MultipleArgumentError(PythonFunction function, string name) {
            return TypeError("{0}() got multiple values for argument '{1}'", function.ErrorName, name);
        }

        public static Exception MultipleKeywordArgumentError(PythonFunction function, string name) {
            return TypeError("{0}() got multiple values for keyword argument '{1}'", function.ErrorName, name);
        }

        public static Exception PositionalOnlyArgumentError(PythonFunction function, string[] names) {
            return TypeError(
                "{0}() got some positional-only arguments passed as keyword arguments: '{1}'",
                function.ErrorName,
                string.Join(", ", names));
        }

        public static Exception MissingArgumentsError(
            PythonFunction function,
            bool positional,
            string[] names) {
            string argumentKind = positional ? "positional" : "keyword-only";
            string separator;
            switch (names.Length) {
                case 1:
                    separator = string.Empty;
                    break;
                case 2:
                    separator = " and ";
                    break;
                default:
                    separator = ", and ";
                    break;
            }

            string formattedNames = names.Length switch {
                1 => $"'{names[0]}'",
                2 => $"'{names[0]}'{separator}'{names[1]}'",
                _ => $"'{string.Join("', '", names, 0, names.Length - 1)}'{separator}'{names[^1]}'"
            };

            return TypeError(
                "{0}() missing {1} required {2} argument{3}: {4}",
                function.ErrorName,
                names.Length,
                argumentKind,
                names.Length == 1 ? string.Empty : "s",
                formattedNames);
        }

        public static Exception TooManyPositionalArgumentsError(
            PythonFunction function,
            int providedPositional,
            int providedKeywordOnly) {
            if (providedKeywordOnly == 0) {
                return function.BadArgumentError(providedPositional);
            }

            return TypeError(
                "{0}() takes {1} positional argument{2} but {3} positional arguments (and {4} keyword-only argument{5}) were given",
                function.ErrorName,
                function.NormalArgumentCount,
                function.NormalArgumentCount == 1 ? string.Empty : "s",
                providedPositional,
                providedKeywordOnly,
                providedKeywordOnly == 1 ? string.Empty : "s");
        }

        public static Exception UnexpectedKeywordArgumentError(PythonFunction function, string? name) {
            return TypeError("{0}() got an unexpected keyword argument '{1}'", function.ErrorName, name);
        }

        public static Exception StaticAssignmentFromInstanceError(PropertyTracker tracker, bool isAssignment) {
            if (isAssignment) {
                if (DynamicHelpers.GetPythonTypeFromType(tracker.DeclaringType).IsPythonType) {
                    return PythonOps.TypeError(
                        "can't set attributes of built-in/extension type '{0}'",
                        NameConverter.GetTypeName(tracker.DeclaringType));
                }

                return new MissingMemberException(string.Format(
                    Resources.StaticAssignmentFromInstanceError,
                    tracker.Name,
                    NameConverter.GetTypeName(tracker.DeclaringType)));
            }
            return new MissingMemberException(string.Format(Resources.StaticAccessFromInstanceError,
                tracker.Name,
                NameConverter.GetTypeName(tracker.DeclaringType)));
        }

        public static Exception FunctionBadArgumentError(PythonFunction func, int count) {
            return func.BadArgumentError(count);
        }

        public static Exception BadKeywordArgumentError(PythonFunction func, int count) {
            return func.BadKeywordArgumentError(count);
        }

        public static Exception AttributeErrorForMissingOrReadonly(CodeContext/*!*/ context, PythonType dt, string name) {
            if (dt.TryResolveSlot(context, name, out _)) {
                throw PythonOps.AttributeErrorForReadonlyAttribute(dt.Name, name);
            }

            throw PythonOps.AttributeErrorForMissingAttribute(dt.Name, name);
        }

        public static Exception AttributeErrorForSetMissingAttribute(
            string typeName,
            string attributeName,
            bool hasDictionary) {
            return PythonOps.AttributeError(
                hasDictionary
                    ? "'{0}' object has no attribute '{1}'"
                    : "'{0}' object has no attribute '{1}' and no __dict__ for setting new attributes",
                typeName,
                attributeName);
        }

        public static Exception AttributeErrorForMissingAttribute(object o, string name) {
            if (o is PythonType dt) {
                return PythonOps.AttributeErrorForMissingTypeAttribute(dt.Name, name);
            } else if (o is NamespaceTracker) {
                return PythonOps.AttributeErrorForMissingAttribute(PythonOps.GetPythonTypeName(o), name);
            }

            return AttributeErrorForReadonlyAttribute(PythonOps.GetPythonTypeName(o), name);
        }

        internal static Exception ValueError(string message) => new ValueErrorException(message);
        public static Exception ValueError(string format, params object?[] args) => new ValueErrorException(string.Format(format, args));

        public static Exception KeyError(object? key) {
            Exception exception =
                PythonExceptions.CreateThrowable(PythonExceptions.KeyError, key);
            if (exception.GetPythonException() is PythonExceptions.BaseException pythonError) {
                PythonExceptions.BaseException? context = GetRawContextException();
                if (context is not null && !ReferenceEquals(context, pythonError)) {
                    pythonError.Context = context;
                }
            }
            return exception;
        }

        internal static Exception KeyError(string message) => new KeyNotFoundException(message);
        public static Exception KeyError(string format, params object?[] args) => new KeyNotFoundException(string.Format(format, args));

        public static Exception UnicodeDecodeError(string message, byte[] bytesUnknown, int index) {
            return new DecoderFallbackException(message, bytesUnknown, index);
        }

        public static Exception UnicodeEncodeError(string encoding, string @object, int start, int end, string reason) {
            return PythonExceptions.CreateThrowable(PythonExceptions.UnicodeEncodeError, encoding, @object, start, end, reason);
        }

        // access to possibly internal constructors of EncoderFallbackException
        public static Exception UnicodeEncodeError(string message, char charUnknown, int index) {
            var ctor = typeof(EncoderFallbackException).GetConstructor(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, new[] { typeof(string), typeof(char), typeof(int) }, null)!;
            return (EncoderFallbackException)ctor.Invoke(new object[] { message, charUnknown, index });
        }

        public static Exception UnicodeEncodeError(string message, char charUnknownHigh, char charUnknownLow, int index) {
            var ctor = typeof(EncoderFallbackException).GetConstructor(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, new[] { typeof(string), typeof(char), typeof(char), typeof(int) }, null)!;
            return (EncoderFallbackException)ctor.Invoke(new object[] { message, charUnknownHigh, charUnknownLow, index });
        }

        internal static Exception UnicodeEncodeError(string message, int runeUnknown, int index) {
            if (runeUnknown <= char.MaxValue) {
                return PythonOps.UnicodeEncodeError(message, (char)runeUnknown, index);
            } else {
                string s = char.ConvertFromUtf32(runeUnknown);
                return PythonOps.UnicodeEncodeError(message, s[0], s[1], index);
            }
        }

        [Obsolete("Use OSError instead")]
        public static Exception IOError(Exception inner) => new OSException(inner.Message, inner);

        [Obsolete("Use OSError instead")]
        public static Exception IOError(string format, params object?[] args) => OSError(format, args);

        internal static Exception OSError(int errno, string strerror, string? filename = null, int? winerror = null, string? filename2 = null) {
            if (filename2 != null) {
                return PythonExceptions.CreateThrowable(PythonExceptions.OSError, errno, strerror, filename, winerror, filename2);
            } else if (winerror != null) {
                return PythonExceptions.CreateThrowable(PythonExceptions.OSError, errno, strerror, filename, winerror);
            } else if (filename != null) {
                return PythonExceptions.CreateThrowable(PythonExceptions.OSError, errno, strerror, filename);
            } else {
                return PythonExceptions.CreateThrowable(PythonExceptions.OSError, errno, strerror);
            }
        }

        internal static Exception EofError(string message) => new EndOfStreamException(message);
        public static Exception EofError(string format, params object?[] args) => new EndOfStreamException(string.Format(format, args));

        internal static Exception ZeroDivisionError(string message) => new DivideByZeroException(message);
        public static Exception ZeroDivisionError(string format, params object?[] args) => new DivideByZeroException(string.Format(format, args));

        internal static Exception SystemError(string message) => new SystemException(message);
        public static Exception SystemError(string format, params object?[] args) => new SystemException(string.Format(format, args));

        internal static Exception TypeError(string message) => new TypeErrorException(message);
        public static Exception TypeError(string format, params object?[] args) => new TypeErrorException(string.Format(format, args));

        internal static Exception IndexError(string message) => new IndexOutOfRangeException(message);
        public static Exception IndexError(string format, params object?[] args) => new IndexOutOfRangeException(string.Format(format, args));

        public static Exception MemoryError() => new OutOfMemoryException();
        public static Exception MemoryError(string message) => new OutOfMemoryException(message);
        public static Exception MemoryError(string format, params object?[] args) => new OutOfMemoryException(string.Format(format, args));

        internal static Exception ArithmeticError(string message) => new ArithmeticException(message);
        public static Exception ArithmeticError(string format, params object?[] args) => new ArithmeticException(string.Format(format, args));

        internal static Exception NotImplementedError(string message) => new NotImplementedException(message);
        public static Exception NotImplementedError(string format, params object?[] args) => new NotImplementedException(string.Format(format, args));

        internal static Exception AttributeError(string message) => new AttributeErrorException(message);
        public static Exception AttributeError(string format, params object?[] args) => new AttributeErrorException(string.Format(format, args));

        internal static Exception OverflowError(string message) => new OverflowException(message);
        public static Exception OverflowError(string format, params object?[] args) => new OverflowException(string.Format(format, args));

        [Obsolete("Use OSError instead")]
        public static Exception WindowsError(string format, params object?[] args) => OSError(format, args);

        internal static Exception TimeoutError(string message) => new TimeoutException(message);
        public static Exception TimeoutError(string format, params object?[] args) => new TimeoutException(string.Format(format, args));

        public static Exception SystemExit() => new SystemExitException();

        public static void SyntaxWarning(string message, SourceUnit sourceUnit, SourceSpan span, int errorCode) {
            SyntaxWarning(message, sourceUnit, span, errorCode, null);
        }

        public static void SyntaxWarning(
            string message,
            SourceUnit sourceUnit,
            SourceSpan span,
            int errorCode,
            string? moduleName) {
            PythonContext pc = (PythonContext)sourceUnit.LanguageContext;
            CodeContext context = pc.SharedContext;

            object? warnings = pc.GetWarningsModule();
            string filename = sourceUnit.Path ?? "<unknown>";
            string warningMessage = message;
            if (message == "invalid escape sequence"
                && moduleName is not null) {
                string? sourceLine = sourceUnit.GetCodeLine(
                    span.Start.Line)?.TrimEnd('\r', '\n');
                if (!string.IsNullOrEmpty(sourceLine)) {
                    warningMessage += "\n" + sourceLine;
                }
            }
            if (warnings is not null
                && TryGetBoundAttr(
                    context,
                    warnings,
                    "warn_explicit",
                    out object? warnExplicit)
                && warnExplicit is not null) {
                try {
                    PythonCalls.Call(
                        context,
                        warnExplicit,
                        warningMessage,
                        PythonExceptions.SyntaxWarning,
                        filename,
                        span.Start.Line,
                        moduleName ?? filename);
                } catch (SyntaxWarningException warning) {
                    throw SyntaxError(
                        warning.Message,
                        sourceUnit,
                        span,
                        errorCode);
                }
            } else {
                ShowWarning(
                    context,
                    PythonExceptions.SyntaxWarning,
                    message,
                    filename,
                    span.Start.Line);
            }
        }

        internal static Exception SyntaxError(string message) => new SyntaxErrorException(message);
        public static SyntaxErrorException SyntaxError(string format, params object?[] args) => new SyntaxErrorException(string.Format(format, args));

        public static SyntaxErrorException SyntaxError(string message, SourceUnit sourceUnit, SourceSpan span, int errorCode) {
            SyntaxErrorException result = (errorCode & (
                    ErrorCodes.IndentationError
                    | ErrorCodes.TabError))
                switch {
                    ErrorCodes.IndentationError =>
                        new IndentationException(
                            message,
                            sourceUnit,
                            span,
                            errorCode,
                            Severity.FatalError),
                    ErrorCodes.TabError =>
                        new TabException(
                            message,
                            sourceUnit,
                            span,
                            errorCode,
                            Severity.FatalError),
                    _ => new SyntaxErrorException(
                        message,
                        sourceUnit,
                        span,
                        errorCode,
                        Severity.FatalError)
                };
            if ((errorCode & ErrorCodes.NoCaret) != 0) {
                result.Data[PythonContext._syntaxErrorNoCaret] =
                    ScriptingRuntimeHelpers.True;
            }
            return result;
        }

        public static SyntaxErrorException BadSourceEncodingError(string message, int line, string path) {
            SourceLocation sloc = new SourceLocation(0, line, 1); // index and column will be ignored
            SyntaxErrorException res = new SyntaxErrorException(
                message,
                path,
                null,
                null,
                new SourceSpan(sloc, sloc),
                ErrorCodes.SyntaxError,
                Severity.FatalError
            );
            res.Data[PythonContext._syntaxErrorNoCaret] = ScriptingRuntimeHelpers.True;
            return res;
        }

        public static Exception StopIteration() {
            return StopIteration("");
        }

        public static Exception InvalidType(object o, RuntimeTypeHandle handle) {
            return PythonOps.TypeErrorForTypeMismatch(DynamicHelpers.GetPythonTypeFromType(Type.GetTypeFromHandle(handle)!).Name, o);
        }

        public static Exception ZeroDivisionError() {
            return ZeroDivisionError("division by zero");
        }

        // If you do "(a, b) = (1, 2, 3, 4)"
        public static Exception ValueErrorForUnpackMismatch(int left, int argcntafter, int right) {
            if (argcntafter == -1) {
                Debug.Assert(left != right);
                if (left > right)
                    return ValueError("not enough values to unpack (expected {0}, got {1})", left, right);
                else
                    return ValueError("too many values to unpack (expected {0})", left);
            } else {
                Debug.Assert(right < left + argcntafter);
                return ValueError("not enough values to unpack (expected at least {0}, got {1})", left + argcntafter, right);
            }
        }

        public static Exception NameError(string name) {
            return new UnboundNameException(
                string.Format("name '{0}' is not defined", name),
                name);
        }

        public static Exception GlobalNameError(string name) {
            return new UnboundNameException(
                string.Format("global name '{0}' is not defined", name),
                name);
        }

        // If an unbound method is called without a "self" argument, or a "self" argument of a bad type
        public static Exception TypeErrorForUnboundMethodCall(string methodName, Type methodType, object instance) {
            return TypeErrorForUnboundMethodCall(methodName, DynamicHelpers.GetPythonTypeFromType(methodType), instance);
        }

        public static Exception TypeErrorForUnboundMethodCall(string methodName, PythonType methodType, object instance) {
            string message = string.Format("unbound method {0}() must be called with {1} instance as first argument (got {2} instead)",
                                           methodName, methodType.Name, PythonOps.GetPythonTypeName(instance));
            return TypeError(message);
        }

        // When a generator first starts, before it gets to the first yield point, you can't call generator.Send(x) where x != null.
        // See Pep342 for details.
        public static Exception TypeErrorForIllegalSend() {
            return TypeError("can't send non-None value to a just-started generator");
        }

        // If a method is called with an incorrect number of arguments
        // You should use TypeErrorForUnboundMethodCall() for unbound methods called with 0 arguments
        public static Exception TypeErrorForArgumentCountMismatch(string methodName, int expectedArgCount, int actualArgCount) {
            return TypeError("{0}() takes exactly {1} argument{2} ({3} given)",
                             methodName, expectedArgCount, expectedArgCount == 1 ? "" : "s", actualArgCount);
        }

        public static Exception TypeErrorForOptionalArgumentCountMismatch(string methodName, int expectedArgCount, int actualArgCount, bool positional = false) {
            return TypeError("{0}() takes at most {1} {2}argument{3} ({4} given)",
                             methodName, expectedArgCount, positional ? "positional " : "", expectedArgCount == 1 ? "" : "s", actualArgCount);
        }

        public static Exception TypeErrorForTypeMismatch(string expectedTypeName, object? instance) {
            return TypeError("expected {0}, got {1}", expectedTypeName, PythonOps.GetPythonTypeName(instance));
        }

        public static Exception TypeErrorForBytesLikeTypeMismatch(object? instance) {
            return TypeError("a bytes-like object is required, not '{0}'", PythonOps.GetPythonTypeName(instance));
        }

        // If hash is called on an instance of an unhashable type
        internal static Exception TypeErrorForUnhashableType(string typeName) {
            return TypeError("unhashable type: '{0}'", typeName);
        }

        public static Exception TypeErrorForUnhashableObject(object? obj) {
            return TypeErrorForUnhashableType(PythonOps.GetPythonTypeName(obj));
        }

        internal static Exception TypeErrorForIncompatibleObjectLayout(string prefix, PythonType type, Type newType) {
            return TypeError("{0}: '{1}' object layout differs from '{2}'", prefix, type.Name, newType);
        }

        public static Exception TypeErrorForNonStringAttribute() {
            return TypeError("attribute name must be string");
        }

        internal static Exception TypeErrorForBadInstance(string template, object? instance) {
            return TypeError(template, PythonOps.GetPythonTypeName(instance));
        }

        public static Exception TypeErrorForBinaryOp(string opSymbol, object? x, object? y) {
            if (opSymbol is "<" or ">" or "<=" or ">=" or "==" or "!=") {
                throw PythonOps.TypeError(
                    "'{0}' not supported between instances of '{1}' and '{2}'",
                    opSymbol,
                    GetPythonTypeName(x),
                    GetPythonTypeName(y));
            }
            throw PythonOps.TypeError(
                "unsupported operand type(s) for {0}: '{1}' and '{2}'",
                opSymbol,
                GetPythonTypeName(x),
                GetPythonTypeName(y));
        }

        public static Exception TypeErrorForUnaryOp(string opSymbol, object? x) {
            throw PythonOps.TypeError("unsupported operand type for {0}: '{1}'",
                                opSymbol, GetPythonTypeName(x));
        }

        public static Exception TypeErrorForNonIterableObject(object? o) {
            return PythonOps.TypeError(
                "argument of type '{0}' is not a container or iterable",
                PythonOps.GetPythonTypeName(o)
            );
        }

        public static Exception TypeErrorForDefaultArgument(string message) {
            return PythonOps.TypeError(message);
        }

        public static Exception AttributeErrorForReadonlyAttribute(string typeName, string attributeName) {
            // CPython uses AttributeError for all attributes except "__class__"
            if (attributeName == "__class__")
                return PythonOps.TypeError("can't delete __class__ attribute");

            return PythonOps.AttributeError("'{1}' object attribute '{0}' is read-only", attributeName, typeName);
        }

        public static Exception AttributeErrorForBuiltinAttributeDeletion(string typeName, string attributeName) {
            return PythonOps.AttributeError("cannot delete attribute '{0}' of builtin type '{1}'", attributeName, typeName);
        }

        public static Exception MissingInvokeMethodException(object o, string name) {
            throw PythonOps.AttributeError("'{0}' object has no attribute '{1}'", GetPythonTypeName(o), name);
        }

        public static Exception AttributeErrorForObjectMissingAttribute(object obj, string attributeName) {
            if (obj is PythonType pythonType) {
                return PythonOps.AttributeErrorForMissingTypeAttribute(
                    pythonType.Name,
                    attributeName);
            }
            return new AttributeErrorException(
                string.Format(
                    "'{0}' object has no attribute '{1}'",
                    PythonOps.GetPythonTypeName(obj),
                    attributeName),
                attributeName,
                obj);
        }

        private static Exception AttributeErrorForObjectSetMissingAttribute(
            object obj,
            string attributeName) {
            PythonType type = DynamicHelpers.GetPythonType(obj);
            string message = type.HasDictionary
                ? string.Format(
                    "'{0}' object has no attribute '{1}'",
                    PythonOps.GetPythonTypeName(obj),
                    attributeName)
                : string.Format(
                    "'{0}' object has no attribute '{1}' and no __dict__ for setting new attributes",
                    PythonOps.GetPythonTypeName(obj),
                    attributeName);
            return new AttributeErrorException(
                message,
                attributeName,
                obj);
        }

        public static Exception AttributeErrorForMissingAttribute(string typeName, string attributeName) {
            return PythonOps.AttributeError("'{0}' object has no attribute '{1}'", typeName, attributeName);
        }

        public static Exception AttributeErrorForMissingTypeAttribute(
            string typeName,
            string attributeName) {
            return PythonOps.AttributeError(
                "type object '{0}' has no attribute '{1}'",
                typeName,
                attributeName);
        }

        public static Exception AttributeErrorForOldInstanceMissingAttribute(string typeName, string attributeName) {
            return PythonOps.AttributeError("{0} instance has no attribute '{1}'", typeName, attributeName);
        }

        public static Exception AttributeErrorForOldClassMissingAttribute(string typeName, string attributeName) {
            return PythonOps.AttributeError("class {0} has no attribute '{1}'", typeName, attributeName);
        }

        public static Exception UncallableError(object? func) {
            return PythonOps.TypeError("'{0}' object is not callable", PythonOps.GetPythonTypeName(func));
        }

        public static Exception TypeErrorForProtectedMember(Type/*!*/ type, string/*!*/ name) {
            return PythonOps.TypeError("cannot access protected member {0} without a python subclass of {1}", name, NameConverter.GetTypeName(type));
        }

        public static Exception TypeErrorForGenericMethod(Type/*!*/ type, string/*!*/ name) {
            return PythonOps.TypeError("{0}.{1} is a generic method and must be indexed with types before calling", NameConverter.GetTypeName(type), name);
        }

        public static Exception TypeErrorForUnIndexableObject(object? o) {
            return TypeError("'{0}' object cannot be interpreted as an integer", PythonOps.GetPythonTypeName(o));
        }

        public static T TypeErrorForBadEnumConversion<T>(object? value) {
            throw TypeError("Cannot convert numeric value {0} to {1}.  The value must be zero.", value, NameConverter.GetTypeName(typeof(T)));
        }

        public static Exception/*!*/ UnreadableProperty() {
            return PythonOps.AttributeError("unreadable attribute");
        }

        public static Exception UnreadableProperty(
            CodeContext context,
            PythonProperty property,
            object instance)
            => property.PropertyDescriptorError(context, instance, "getter");


        public static Exception/*!*/ UnsetableProperty() {
            return PythonOps.AttributeError("readonly attribute");
        }

        public static Exception UnsetableProperty(
            CodeContext context,
            PythonProperty property,
            object instance)
            => property.PropertyDescriptorError(context, instance, "setter");

        public static Exception/*!*/ UndeletableProperty() {
            return PythonOps.AttributeError("undeletable attribute");
        }

        public static Exception UndeletableProperty(
            CodeContext context,
            PythonProperty property,
            object instance)
            => property.PropertyDescriptorError(context, instance, "deleter");

        internal static Exception Warning(string message) => new WarningException(message);
        public static Exception Warning(string format, params object?[] args) => new WarningException(string.Format(format, args));

        #endregion

        [ThreadStatic]
        private static List<FunctionStack>? _funcStack;
        [ThreadStatic]
        internal static int _funcLine;
        [ThreadStatic]
        internal static TraceBackFrame? _funcFrame;

        public static List<FunctionStack> GetFunctionStack() {
            return _funcStack ?? (_funcStack = new List<FunctionStack>());
        }

        public static List<FunctionStack>? GetFunctionStackNoCreate() {
            return _funcStack;
        }

        public static void ProfileBuiltinCallStart(
            PythonContext context,
            object callable) {
            if (!context.IsBuiltinProfileScopeActive) {
                context.DispatchBuiltinProfileEvent("c_call", callable);
            }
        }

        public static void ProfileBuiltinCallEnd(
            PythonContext context,
            object callable) {
            if (!context.IsBuiltinProfileScopeActive) {
                context.DispatchBuiltinProfileEvent("c_return", callable);
            }
        }

        public static List<FunctionStack> PushFrame(CodeContext/*!*/ context, FunctionCode function) {
            List<FunctionStack> stack = GetFunctionStack();
            AddFunctionStackEntry(stack, new FunctionStack(context, function));
            return stack;
        }

        internal static void AddFunctionStackEntry(
            List<FunctionStack> stack,
            FunctionStack entry) {
            SaveCurrentLine(stack);
            int count = stack.Count;
            if (count == stack.Capacity) {
                stack.Add(entry);
            } else {
                CollectionsMarshal.SetCount(stack, count + 1);
                CollectionsMarshal.AsSpan(stack)[count] = entry;
            }
            _funcLine = entry.Line;
            _funcFrame = entry.Frame;
        }

        internal static int GetFunctionStackLine(int index) {
            List<FunctionStack> stack = _funcStack!;
            return index == stack.Count - 1
                ? _funcLine
                : stack[index].Line;
        }

        internal static int GetTracebackFrameLine(TraceBackFrame frame) {
            return ReferenceEquals(_funcFrame, frame)
                ? _funcLine
                : frame._lineNo;
        }

        internal static void SetFunctionStackEntry(
            List<FunctionStack> stack,
            int index,
            FunctionStack entry) {
            stack[index] = entry;
            if (index == stack.Count - 1) {
                _funcLine = entry.Line;
                _funcFrame = entry.Frame;
            }
        }

        internal static void SetFunctionStackEntry(
            IList<FunctionStack> stack,
            int index,
            FunctionStack entry) {
            stack[index] = entry;
            if (ReferenceEquals(stack, _funcStack)
                && index == stack.Count - 1) {
                _funcLine = entry.Line;
                _funcFrame = entry.Frame;
            }
        }

        internal static void RemoveFunctionStackRange(
            List<FunctionStack> stack,
            int index,
            int count) {
            if (index + count == stack.Count) {
                CollectionsMarshal.SetCount(stack, index);
            } else {
                stack.RemoveRange(index, count);
            }
            RestoreCurrentLine(stack);
        }

        internal static void RemoveFunctionStackEntry(
            List<FunctionStack> stack,
            int index) {
            if (index == stack.Count - 1) {
                CollectionsMarshal.SetCount(stack, index);
            } else {
                stack.RemoveAt(index);
            }
            RestoreCurrentLine(stack);
        }

        private static void SaveCurrentLine(List<FunctionStack> stack) {
            if (stack.Count == 0) {
                return;
            }
            ref FunctionStack current =
                ref CollectionsMarshal.AsSpan(stack)[stack.Count - 1];
            current.Line = _funcLine;
        }

        private static void RestoreCurrentLine(List<FunctionStack> stack) {
            if (stack.Count == 0) {
                _funcLine = 0;
                _funcFrame = null;
                return;
            }
            FunctionStack current = stack[stack.Count - 1];
            _funcLine = current.Line;
            _funcFrame = current.Frame;
        }

        /// <summary>
        ///   Removes the entry that <see cref="PushFrame"/> pushed for code that can't suspend, after checking it in debug builds.
        /// </summary>
        /// <remarks>
        ///   Generated code calls this only in debug builds. In release builds it removes the top entry itself, without checking.
        /// </remarks>
        public static void PopFrame(CodeContext/*!*/ context, FunctionCode function, List<FunctionStack> stack) {
            int index = stack.Count - 1;
            while (index >= 0
                && (stack[index].Code != function || stack[index].Context != context)) {
                index--;
            }
            Debug.Assert(index >= 0, "the frame being removed should exist on the stack");
            if (index >= 0) {
                // Completed nested scopes should already be gone. Remove any stale entries
                // they left behind so the caller restores the frame stack it started with.
                RemoveFunctionStackRange(stack, index, stack.Count - index);
            }
        }

        public static void PopFrameTop(List<FunctionStack> stack) {
            if (stack.Count > 0) {
                RemoveFunctionStackEntry(stack, stack.Count - 1);
            }
        }

        /// <summary>
        ///   Asserts that the entry on top of <paramref name="stack"/> is the one that <paramref name="function"/>, running in
        ///   <paramref name="context"/>, pushed and is about to remove.
        /// </summary>
        /// <remarks>
        ///   Code that can't suspend pushes its entry and removes it on the same thread, so the entry is on top when it is removed, unless
        ///   other code has left an entry behind or removed one that wasn't its own. The assertion makes that fail where it happens,
        ///   instead of showing up later as wrong frames. Calls to this method are compiled only in debug builds.
        /// </remarks>
        [Conditional("DEBUG")]
        internal static void AssertOwnFrameOnTop(CodeContext/*!*/ context, FunctionCode function, List<FunctionStack> stack) {
            // sys._getframe replaces entries by copies with frame objects, so compare the parts.
            Debug.Assert(stack.Count > 0 && stack[stack.Count - 1].Code == function && stack[stack.Count - 1].Context == context,
                "the entry of code that can't suspend should be on top of the frame stack when the code removes it");
        }

        /// <summary>
        ///   Pushes the frame of a generator body on the current thread, and hands it over to <paramref name="generator"/>, which removes
        ///   it at each suspension, adds it back at each resumption, and removes it when the body finishes.
        /// </summary>
        public static void PushGeneratorFrame(CodeContext/*!*/ context, PythonGenerator generator, FunctionCode function) {
            generator.PushFrame(context, function);
        }

#if FEATURE_NET_ASYNC
        /// <summary>
        ///   Pushes the frame of an async body on the current thread, and hands it over to <paramref name="frame"/>, which removes it each
        ///   time the body suspends, adds it back each time the body resumes, and removes it when the body finishes.
        /// </summary>
        public static void PushAsyncFrame(CodeContext/*!*/ context, AsyncBodyFrame frame, FunctionCode function) {
            frame.PushFrame(context, function);
        }
#endif

        /// <summary>
        ///   Removes the entry of a body that can suspend (a generator or an async body) from the current thread's frame stack.
        /// </summary>
        /// <remarks>
        ///   The entry is on top, unless something the body called has left an entry of its own behind. Then this removes only the body's
        ///   entry, if it is there at all. On a mismatch, debug builds assert.
        /// </remarks>
        internal static void PopOwnFrame(FunctionStack entry) {
            // sys._getframe replaces entries by copies with frame objects, so compare the parts.
            var stack = GetFunctionStack();
            lock (stack) {
                int index = stack.Count - 1;
                while (index >= 0 && !(stack[index].Code == entry.Code && stack[index].Context == entry.Context)) {
                    index--;
                }
                // Async suspension notifications can race or become duplicate when
                // multiple bodies resume on the same managed context. Removing the
                // matching frame is therefore intentionally idempotent.
                if (index >= 0) {
                    try {
                        RemoveFunctionStackEntry(stack, index);
                    } catch (ArgumentOutOfRangeException) {
                        // Another suspension notification already removed it.
                    }
                }
            }
        }

        internal static LightLambdaExpression ToGenerator(this LightLambdaExpression code, bool shouldInterpret, bool debuggable, int compilationThreshold, bool isCoroutine = false) {
#pragma warning disable CA2263 // Prefer generic overload when type is known
            return Utils.LightLambda(
                typeof(object),
                code.Type,
                new GeneratorRewriter(code.Name, code.Body, isCoroutine).Reduce(shouldInterpret, debuggable, compilationThreshold, code.Parameters, x => x),
                code.Name,
                code.Parameters
            );
#pragma warning restore CA2263 // Prefer generic overload when type is known
        }

        public static void UpdateStackTrace(Exception e, CodeContext context, FunctionCode funcCode, int line) {
            if (line != -1) {
                Debug.Assert(line != SourceLocation.None.Line);

                List<DynamicStackFrame> pyFrames = e.GetFrameList();

                if (pyFrames == null) {
                    e.SetFrameList(pyFrames = new List<DynamicStackFrame>());
                }

                var frame = new PythonDynamicStackFrame(context, funcCode, line);
                funcCode.LightThrowCompile(context);
                pyFrames.Add(frame);
                e.RemoveTraceBack();
            }
        }

        /// <summary>
        /// Gets a list of DynamicStackFrames for the given exception.  These stack frames
        /// can be programmatically inspected to understand the frames the exception crossed
        /// through including Python frames.
        ///
        /// Dynamic stack frames are not preserved when an exception crosses an app domain
        /// boundary.
        /// </summary>
        public static DynamicStackFrame[] GetDynamicStackFrames(Exception e) {
            return PythonExceptions.GetDynamicStackFrames(e);
        }

        public static bool ModuleTryGetMember(CodeContext/*!*/ context, PythonModule module, string name, out object? res) {
            object? value = module.GetAttributeNoThrow(context, name);
            if (value != OperationFailed.Value) {
                res = value;
                return true;
            }

            res = null;
            return false;
        }

        internal static void ScopeSetMember(CodeContext/*!*/ context, Scope scope, string name, object value) {
            if (((object)scope.Storage) is ScopeStorage scopeStorage) {
                scopeStorage.SetValue(name, false, value);
                return;
            }

            PythonOps.SetAttr(context, scope, name, value);
        }

        internal static object? ScopeGetMember(CodeContext/*!*/ context, Scope scope, string name) {
            if (scope.Storage is ScopeStorage scopeStorage) {
                return scopeStorage.GetValue(name, false);
            }

            return PythonOps.GetBoundAttr(context, scope, name);
        }

        internal static bool ScopeTryGetMember(CodeContext/*!*/ context, Scope scope, string name, out object? value) {
            if (scope.Storage is ScopeStorage scopeStorage) {
                return scopeStorage.TryGetValue(name, false, out value);
            }

            return PythonOps.TryGetBoundAttr(context, scope, name, out value);
        }

        internal static bool ScopeContainsMember(CodeContext/*!*/ context, Scope scope, string name) {
            if (scope.Storage is ScopeStorage scopeStorage) {
                return scopeStorage.HasValue(name, false);
            }

            return PythonOps.HasAttr(context, scope, name);
        }

        internal static bool ScopeDeleteMember(CodeContext/*!*/ context, Scope scope, string name) {
            if (scope.Storage is ScopeStorage scopeStorage) {
                return scopeStorage.DeleteValue(name, false);
            }

            bool res = PythonOps.HasAttr(context, scope, name);
            PythonOps.DeleteAttr(context, scope, name);
            return res;
        }

        internal static IList<object?> ScopeGetMemberNames(CodeContext/*!*/ context, Scope scope) {
            if (scope.Storage is ScopeStorage scopeStorage) {
                List<object?> res = new List<object?>();

                foreach (string name in scopeStorage.GetMemberNames()) {
                    res.Add(name);
                }

                var objKeys = ((PythonScopeExtension)context.LanguageContext.EnsureScopeExtension(scope)).ObjectKeys;
                if (objKeys != null) {
                    foreach (object o in objKeys.Keys) {
                        res.Add(o);
                    }
                }

                return res;
            }

            return PythonOps.GetAttrNames(context, scope);
        }

        public static bool IsExtensionSet(CodeContext codeContext, int id) {
            return codeContext.ModuleContext.ExtensionMethods.Id == id;
        }

        public static object GetExtensionMethodSet(CodeContext context) {
            return context.ModuleContext.ExtensionMethods;
        }
    }

    [DebuggerDisplay("Code = {Code.co_name}, Line = {Frame.f_lineno}")]
    public struct FunctionStack {
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Microsoft.Security", "CA2104:DoNotDeclareReadOnlyMutableReferenceTypes")]
        public readonly CodeContext/*!*/ Context;
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Microsoft.Security", "CA2104:DoNotDeclareReadOnlyMutableReferenceTypes")]
        public readonly FunctionCode/*!*/ Code;
        public readonly TraceBackFrame? Frame;
        public int Line;

        internal FunctionStack(CodeContext/*!*/ context, FunctionCode/*!*/ code) {
            Assert.NotNull(context, code);

            Context = context;
            Code = code;
            Frame = null;
            Line = 0;
        }

        internal FunctionStack(CodeContext/*!*/ context, FunctionCode/*!*/ code, TraceBackFrame frame) {
            Assert.NotNull(context, code);

            Context = context;
            Code = code;
            Frame = frame;
            Line = 0;
        }

        internal FunctionStack(
            CodeContext/*!*/ context,
            FunctionCode/*!*/ code,
            TraceBackFrame? frame,
            int line) {
            Assert.NotNull(context, code);

            Context = context;
            Code = code;
            Frame = frame;
            Line = line;
        }

        internal FunctionStack(TraceBackFrame frame) {
            Context = frame.Context;
            Code = frame.f_code;
            Frame = frame;
            Line = 0;
        }
    }
}
