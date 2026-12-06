// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Buffers;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;

using IronPython.Compiler;
using IronPython.Compiler.Ast;
using IronPython.Runtime;
using IronPython.Runtime.Binding;
using IronPython.Runtime.Exceptions;
using IronPython.Runtime.Operations;
using IronPython.Runtime.Types;

using Microsoft.Scripting;
using Microsoft.Scripting.Runtime;
using Microsoft.Scripting.Utils;

[assembly: PythonModule("builtins", typeof(IronPython.Modules.Builtin))]
namespace IronPython.Modules {
    [Documentation("")]  // Documentation suppresses XML Doc on startup.
    public static partial class Builtin {
        public const string __doc__ = @"Built-in functions, exceptions, and other objects.

Noteworthy: None is the `nil' object; Ellipsis represents `...' in slices.";
        public const object? __package__ = null;
        public const string __name__ = "builtins";

        public static object True => ScriptingRuntimeHelpers.True;

        public static object False => ScriptingRuntimeHelpers.False;

        // This will always stay null
        public static readonly object? None;

        public static Ellipsis Ellipsis => Ellipsis.Value;

        public static NotImplementedType NotImplemented => NotImplementedType.Value;

        [Documentation("__import__(name, globals, locals, fromlist, level) -> module\n\nImport a module.")]
        [LightThrowing]
        public static object __import__(CodeContext/*!*/ context, [NotNone] string name, object? globals = null, object? locals = null, object? fromlist = null, int level = 0) {
            PythonContext pc = context.LanguageContext;
            PythonModule? bootstrap = pc.ImportLibBootstrap;

            if (bootstrap is not null) {
                var hasFromList = PythonOps.IsTrue(fromlist);

                object module = Importer.ImportModule(context, globals, name, hasFromList, level);

                if (hasFromList && HasPath(context, module)) {
                    return PythonOps.Invoke(context, bootstrap, "_handle_fromlist", module, fromlist, PythonOps.GetBoundAttr(context, bootstrap, "_gcd_import"))!;
                }
                return module;
            } else {
                if (fromlist is string || fromlist is Extensible<string>) {
                    fromlist = new List<object> { fromlist };
                }
                IList? from = fromlist as IList;
                var hasFromList = from != null && from.Count > 0;

                object module = Importer.ImportModule(context, globals, name, hasFromList, level);
                if (module is null) return ModuleNotFound(context, name);

                if (hasFromList && from is not null && module is PythonModule mod && mod.__dict__._storage.TryGetPath(out _)) {
                    string strAttrName;
                    for (int i = 0; i < from.Count; i++) {
                        object? attrName = from[i];

                        if (pc.TryConvertToString(attrName, out strAttrName) &&
                            !string.IsNullOrEmpty(strAttrName) &&
                            strAttrName != "*") {
                            try {
                                Importer.ImportFrom(context, mod, strAttrName);
                            } catch (ImportException) {
                                continue;
                            }
                        }
                    }
                }

                return module;
            }

            static bool HasPath(CodeContext context, object module) {
                // the module type has no __path__ or __getattr__, so only the dict matters (and a miss through HasAttr is slow)
                if (module is PythonModule mod && mod.GetType() == typeof(PythonModule)) return mod.__dict__._storage.TryGetPath(out _);
                return PythonOps.HasAttr(context, module, "__path__");
            }

            static object ModuleNotFound(CodeContext context, string name) {
#if PYTHON_36_OR_GREATER // ModuleNotFoundError since Python 3.6
                var err = PythonOps.ModuleNotFoundError("No module named {0}", PythonOps.Repr(context, name));
#else
                var err = PythonOps.ImportError("No module named '{0}'", name);
#endif
                ((PythonExceptions._ImportError)err.GetPythonException()!).name = name;
                return LightExceptions.Throw(err);
            }
        }

        [Documentation("abs(number) -> number\n\nReturn the absolute value of the argument.")]
        public static object abs(CodeContext/*!*/ context, object? o) {
            if (o is int i32) return Int32Ops.Abs(i32);
            if (o is long i64) return Int64Ops.Abs(i64);
            if (o is double d) return DoubleOps.Abs(d);
            if (o is bool b) return (b ? 1 : 0);

            if (o is BigInteger bi) return BigIntegerOps.Abs(bi);
            if (o is Complex z) return ComplexOps.Abs(z);

            if (PythonTypeOps.TryInvokeUnaryOperator(context, o, "__abs__", out object? value)) {
                return value;
            }

            throw PythonOps.TypeErrorForBadInstance("bad operand type for abs(): '{0}'", o);
        }

        public static bool all(CodeContext context, object? x) {
            IEnumerator i = PythonOps.GetEnumerator(context, x);
            while (i.MoveNext()) {
                if (!PythonOps.IsTrue(i.Current)) return false;
            }
            return true;
        }

        public static bool any(CodeContext context, object? x) {
            IEnumerator i = PythonOps.GetEnumerator(context, x);
            while (i.MoveNext()) {
                if (PythonOps.IsTrue(i.Current)) return true;
            }
            return false;
        }

        public static string ascii(CodeContext/*!*/ context, object? @object) {
            return PythonOps.Ascii(context, @object);
        }

        public static string bin(object? number) {
            object index = PythonOps.Index(number);
            if (index is int i) {
                return Int32Ops.ToBinary(i);
            } else if (index is BigInteger bi) {
                return BigIntegerOps.ToBinary(bi);
            } else {
                throw new InvalidOperationException();
            }
        }

        public static PythonType @bool => TypeCache.Boolean;

        public static PythonType bytes => TypeCache.Bytes;

        public static PythonType bytearray => TypeCache.ByteArray;

        public static object __build_class__(
            CodeContext context,
            [NotNone] object function,
            [NotNone] string name,
            [ParamDictionary] IDictionary<object, object> keywordArguments,
            [NotNone] params object[] bases) {
            var classDictionary = new PythonDictionary();
            PythonCalls.Call(context, function, classDictionary);
            object metaclass = TypeCache.PythonType;
            if (keywordArguments.TryGetValue(
                    "metaclass",
                    out object? configuredMetaclass)) {
                metaclass = configuredMetaclass!;
                keywordArguments.Remove("metaclass");
            }
            return PythonCalls.CallWithKeywordArgs(
                context,
                metaclass,
                new object[] {
                    name,
                    PythonTuple.MakeTuple(bases),
                    classDictionary
                },
                keywordArguments)!;
        }

        public static object? breakpoint(
            CodeContext context,
            [ParamDictionary] IDictionary<object, object> keywordArguments,
            [NotNone] params object[] args) {
            object sys = Importer.ImportModule(context, null, "sys", false, 0);
            if (!PythonOps.TryGetBoundAttr(
                    context,
                    sys,
                    "breakpointhook",
                    out object? hook)
                || hook is null) {
                throw PythonOps.RuntimeError(
                    "lost sys.breakpointhook");
            }
            return PythonCalls.CallWithKeywordArgs(
                context,
                hook,
                args,
                keywordArguments);
        }

        [Documentation("callable(object) -> bool\n\nReturn whether the object is callable (i.e., some kind of function).")]
        public static bool callable(CodeContext/*!*/ context, object? o) {
            return PythonOps.IsCallable(context, o);
        }

        [Documentation("chr(i) -> character\n\nReturn a Unicode string of one character with ordinal i; 0 <= i <= 0x10ffff.")]
        [LightThrowing]
        public static object chr([NotNone] object value) {
            object index = PythonOps.Index(value)!;
            BigInteger ordinal = Converter.ConvertToBigInteger(index);
            if (ordinal < 0 || ordinal > 0x10ffff) {
                return LightExceptions.Throw(PythonOps.ValueError("chr() arg not in range(0x110000)"));
            }

            int scalar = (int)ordinal;
            if (scalar > char.MaxValue) return char.ConvertFromUtf32(scalar); // IronPython strings use UTF-16
            return ScriptingRuntimeHelpers.CharToString((char)scalar);
        }

        public static PythonType classmethod => DynamicHelpers.GetPythonTypeFromType(typeof(classmethod));

        [Documentation("compile(source, filename, mode[, flags[, dont_inherit]]) -> code object\n\n" +
            "Compile a unit of source code.\n\n" +
            "The source can be compiled either as exec, eval, or single.\n" +
            "exec compiles the code as if it were a file\n" +
            "eval compiles the code as if were an expression\n" +
            "single compiles a single statement\n\n" +
            "source can either be a string, bytes or an AST object")]
        public static object compile(
            CodeContext/*!*/ context,
            [NotNone] _ast.AST source,
            [NotNone] object filename,
            [NotNone] string mode,
            object? flags = null,
            bool dont_inherit = false,
            object? optimize = null,
            object? module = null,
            int _feature_version = -1) {
            // TODO: implement optimize

            string sfilename = PythonOps.FsPathDecoded(context, filename);
            ValidateCompileMode(mode);

            if (source is not _ast.mod) {
                throw PythonOps.TypeError(
                    "compile() arg 1 must be a string, bytes or AST object");
            }

            int astFlags = flags != null
                ? Converter.ConvertToIndex(flags)
                : 0;
            int optimizeValue = optimize is null
                ? -1
                : Converter.ConvertToIndex(optimize);
            bool astOnly = (astFlags & _ast.PyCF_ONLY_AST) != 0;
            bool optimizedAst =
                (astFlags & _ast.PyCF_OPTIMIZED_AST) == _ast.PyCF_OPTIMIZED_AST;

            source = _ast.OptimizeAst(
                source,
                optimizeValue,
                optimizedAst);
            if (astOnly) {
                return source;
            } else {
                PythonAst ast = _ast.ConvertToPythonAst(context, (_ast.AST)source, sfilename);
                ast.Bind();
                ScriptCode code = ast.ToScriptCode();
                return ((RunnableScriptCode)code).GetFunctionCode(true);
            }
        }

        [Documentation("")] // provided by first overload
        public static object compile(
            CodeContext/*!*/ context,
            [NotNone] IBufferProtocol source,
            [NotNone] object filename,
            [NotNone] string mode,
            object? flags = null,
            bool dont_inherit = false,
            object? optimize = null,
            object? module = null,
            int _feature_version = -1) {
            // TODO: implement optimize

            string sfilename = PythonOps.FsPathDecoded(context, filename);
            var sourceCodeKind = ValidateCompileMode(mode);

            using var buffer = source.GetBuffer();
            byte[] bytes = buffer.AsUnsafeArray() ?? buffer.ToArray();
            var contentProvider = new MemoryStreamContentProvider(context.LanguageContext, bytes, sfilename);
            var sourceUnit = context.LanguageContext.CreateSourceUnit(contentProvider, sfilename, sourceCodeKind);

            return CompileHelper(
                context,
                sourceUnit,
                mode,
                flags,
                dont_inherit,
                _feature_version,
                optimize,
                module,
                sourceBytes: bytes);
        }

        [Documentation("")] // provided by first overload
        public static object compile(
            CodeContext/*!*/ context,
            [NotNone] string source,
            [NotNone] object filename,
            [NotNone] string mode,
            object? flags = null,
            bool dont_inherit = false,
            object? optimize = null,
            object? module = null,
            int _feature_version = -1) {
            // TODO: implement optimize

            string sfilename = PythonOps.FsPathDecoded(context, filename);
            var sourceCodeKind = ValidateCompileMode(mode);

            if (source.Contains('\0')) {
                throw PythonOps.SyntaxError(
                    "source code string cannot contain null bytes");
            }
            bool sourceIsAscii = Ascii.IsValid(source);
            ValidateSourceString(source, sourceIsAscii);

            var sourceUnit = context.LanguageContext.CreateSnippet(source, sfilename, sourceCodeKind);

            return CompileHelper(
                context,
                sourceUnit,
                mode,
                flags,
                dont_inherit,
                _feature_version,
                optimize,
                module,
                source,
                sourceIsAscii);
        }

        private static SourceCodeKind ValidateCompileMode(string mode) {
            switch (mode) {
                case "exec": return SourceCodeKind.Statements;
                case "eval": return SourceCodeKind.Expression;
                case "single": return SourceCodeKind.InteractiveCode;
                default:
                    throw PythonOps.ValueError("compile() arg 3 must be 'exec' or 'eval' or 'single'");
            }
        }

        private static void ValidateSourceString(
            string source,
            bool? sourceIsAscii = null) {
            if (sourceIsAscii == true) {
                return;
            }
            int index = 0;
            while (index < source.Length) {
                int relative = source.AsSpan(index)
                    .IndexOfAnyInRange('\uD800', '\uDFFF');
                if (relative < 0) {
                    return;
                }
                index += relative;
                char current = source[index];
                if (char.IsHighSurrogate(current)) {
                    if (index + 1 < source.Length
                        && char.IsLowSurrogate(source[index + 1])) {
                        // skip the complete surrogate pair; re-scanning from
                        // the low surrogate would treat it as unpaired
                        index += 2;
                        continue;
                    }
                    throw PythonOps.UnicodeEncodeError(
                        "utf-8",
                        source,
                        index,
                        index + 1,
                        "surrogates not allowed");
                }
                if (char.IsLowSurrogate(current)) {
                    throw PythonOps.UnicodeEncodeError(
                        "utf-8",
                        source,
                        index,
                        index + 1,
                        "surrogates not allowed");
                }
                index++;
            }
        }

        private static object CompileHelper(
            CodeContext/*!*/ context,
            SourceUnit sourceUnit,
            string mode,
            object? flags,
            bool dont_inherit,
            int featureVersion,
            object? optimize,
            object? module,
            string? sourceCode = null,
            bool? sourceIsAscii = null,
            byte[]? sourceBytes = null) {
            sourceCode ??= ReadSourceCode(context, sourceUnit, sourceBytes);
            bool astOnly = false;
            int iflags = flags != null
                ? Converter.ConvertToIndex(flags)
                : 0;
            int optimizeValue = optimize is null
                ? -1
                : Converter.ConvertToIndex(optimize);
            bool optimizedAst =
                (iflags & _ast.PyCF_OPTIMIZED_AST) == _ast.PyCF_OPTIMIZED_AST;
            if ((iflags & _ast.PyCF_ONLY_AST) != 0) {
                astOnly = true;
                iflags &= ~(
                    _ast.PyCF_ONLY_AST
                    | (_ast.PyCF_OPTIMIZED_AST
                        & ~_ast.PyCF_ONLY_AST));
            }
            if ((iflags & _ast.PyCF_TYPE_COMMENTS) != 0
                && ContainsBareStarTypeComment(
                    sourceCode)) {
                throw PythonOps.SyntaxError(
                    "bare * has associated type comment");
            }
            if (mode == "single"
                && TryGetTopLevelIndent(
                    sourceCode,
                    out int indent,
                    out int indentLine,
                    out int indentColumn)) {
                var start = new SourceLocation(
                    indent,
                    indentLine,
                    indentColumn);
                throw PythonOps.SyntaxError(
                    "unexpected indent",
                    sourceUnit,
                    new SourceSpan(start, new SourceLocation(
                        indent + 1,
                        indentLine,
                        indentColumn + 1)),
                    ErrorCodes.IndentationError
                        | ErrorCodes.NoCaret);
            }

            bool inheritContext = GetCompilerInheritance(dont_inherit);
            CompileFlags cflags = GetCompilerFlags(iflags);
            PythonCompilerOptions opts = GetRuntimeGeneratedCodeCompilerOptions(context, inheritContext, cflags);
            opts.ModuleName =
                module as string
                ?? GetWarningModuleName(context, null);
            opts.FeatureVersion = featureVersion;
            opts.AllowTopLevelAwait =
                (cflags & (CompileFlags)_ast.PyCF_ALLOW_TOP_LEVEL_AWAIT) != 0;
            if ((cflags & CompileFlags.CO_DONT_IMPLY_DEDENT) != 0) {
                opts.DontImplyDedent = true;
            }
            if (mode == "exec" && context.LanguageContext.IsImportLibBootstrap(context.ModuleContext.Module)) {
                // importlib compiles the source of the modules it loads; unlike other code from compile, exec and eval,
                // such code is not forced to be interpreted, so that -X Debug applies to it as to a script run from a file
                opts.Interpreted = false;
            }

            if (!astOnly
                && !System.IO.File.Exists(sourceUnit.Path)) {
                WarnCodeGeneration(
                    context,
                    sourceUnit,
                    sourceCode,
                    null);
            }

            return !astOnly ?
                (object)FunctionCode.FromSourceUnit(
                    sourceUnit,
                    opts,
                    true,
                    sourceCode) :
                (object)_ast.BuildAst(
                    context,
                    sourceUnit,
                    sourceCode,
                    opts,
                    mode,
                    (iflags & _ast.PyCF_TYPE_COMMENTS) != 0,
                optimizeValue,
                    module as string,
                    optimizedAst,
                    sourceIsAscii);
        }

        /// <summary>
        /// Reads the source text of a compilation unit, converting a source
        /// decoding failure into the SyntaxError CPython raises instead of
        /// letting the raw DecoderFallbackException escape as a
        /// UnicodeDecodeError.
        /// </summary>
        private static string ReadSourceCode(
            CodeContext context,
            SourceUnit sourceUnit,
            byte[]? sourceBytes) {
            try {
                return sourceUnit.GetCode();
            } catch (DecoderFallbackException dfe) {
                throw CreateBadSourceEncodingError(
                    context,
                    sourceUnit,
                    dfe,
                    sourceBytes);
            }
        }

        private static Exception CreateBadSourceEncodingError(
            CodeContext context,
            SourceUnit sourceUnit,
            DecoderFallbackException dfe,
            byte[]? sourceBytes) {
            string path = sourceUnit.Path ?? "<unknown>";

            Encoding? encoding = null;
            try {
                using SourceCodeReader reader = sourceUnit.GetReader();
                encoding = reader.Encoding;
            } catch (DecoderFallbackException) {
                // The header was already read once, this should not happen.
            }

            bool isDefaultEncoding = encoding is not null
                && context.LanguageContext is PythonContext pc
                && ReferenceEquals(encoding, pc.DefaultEncoding);

            // DecoderFallbackException.Index is relative to the reader's
            // buffer, not the stream. For the default UTF-8 source encoding
            // the raw bytes are available, so locate the offending byte
            // directly to report the actual line.
            int line = GetSourceLine(sourceBytes, dfe.Index);
            if (sourceBytes is not null
                && dfe.BytesUnknown is { Length: > 0 }
                && isDefaultEncoding) {
                line = GetSourceLine(
                    sourceBytes,
                    FindFirstInvalidUtf8Byte(sourceBytes));
            }

            string message;
            if (encoding is null) {
                message = "encoding problem";
            } else if (dfe.BytesUnknown is { Length: > 0 }) {
                if (isDefaultEncoding) {
                    // more specific error message if default encoding is used
                    message = string.Format(
                        "Non-UTF-8 code starting with '\\x{0:x2}' in file {1} on line {2}, but no encoding declared; see http://python.org/dev/peps/pep-0263/ for details",
                        dfe.BytesUnknown[0],
                        path,
                        line);
                } else {
                    int cp = encoding.CodePage;
                    message = string.Format(
                        "{0}'{1}' codec can't decode byte 0x{2:x2} in position {3}: {4}",
                        cp == 65001 || cp == 1200 || cp == 1201 || cp == 12000 || cp == 12001
                            ? "(unicode error) "
                            : string.Empty,
                        StringOps.GetEncodingName(encoding, normalize: false),
                        dfe.BytesUnknown[0],
                        dfe.Index,
                        dfe.Message);
                }
            } else if (!string.IsNullOrEmpty(dfe.Message)) {
                message = string.Format(
                    "encoding problem: {0}: {1}",
                    StringOps.GetEncodingName(encoding),
                    dfe.Message);
            } else {
                message = string.Format(
                    "encoding problem: {0}",
                    StringOps.GetEncodingName(encoding));
            }

            return PythonOps.BadSourceEncodingError(
                message,
                line,
                path);
        }

        private static int GetSourceLine(
            byte[]? sourceBytes,
            int byteIndex) {
            if (sourceBytes is null || byteIndex <= 0) {
                return 1;
            }

            int end = Math.Min(sourceBytes.Length, byteIndex);
            int line = 1;
            for (int i = 0; i < end; i++) {
                if (sourceBytes[i] == (byte)'\n') {
                    line++;
                }
            }
            return line;
        }

        private static int FindFirstInvalidUtf8Byte(
            byte[] sourceBytes) {
            int index = 0;
            while (index < sourceBytes.Length) {
                OperationStatus status = Rune.DecodeFromUtf8(
                    sourceBytes.AsSpan(index),
                    out _,
                    out int consumed);
                if (status != OperationStatus.Done) {
                    return index;
                }
                index += consumed;
            }
            return sourceBytes.Length;
        }

        private static bool TryGetTopLevelIndent(
            string source,
            out int indent,
            out int line,
            out int column) {
            indent = 0;
            line = 1;
            column = 1;
            for (int lineStart = 0;
                lineStart < source.Length;
                line++) {
                int lineEnd = source.IndexOfAny(
                    new[] { '\r', '\n' },
                    lineStart);
                if (lineEnd < 0) lineEnd = source.Length;
                int content = lineStart;
                while (content < lineEnd
                    && source[content] is ' ' or '\t') {
                    content++;
                }
                if (content < lineEnd) {
                    if (content == lineStart) {
                        return false;
                    }
                    indent = content;
                    column = content - lineStart + 1;
                    return true;
                }
                lineStart = lineEnd;
                if (lineStart < source.Length
                    && source[lineStart] == '\r') {
                    lineStart++;
                }
                if (lineStart < source.Length
                    && source[lineStart] == '\n') {
                    lineStart++;
                }
            }
            return false;
        }

        private static void WarnCodeGeneration(
            CodeContext context,
            SourceUnit sourceUnit,
            string source,
            object? globals) {
            _ast.WarnCodeGenerationWarnings(
                sourceUnit,
                source,
                GetWarningModuleName(context, globals));
        }

        private static string? GetWarningModuleName(
            CodeContext context,
            object? globals) {
            PythonDictionary warningGlobals = globals is null
                ? context.GlobalDict
                : GetGlobals(context, globals);
            return warningGlobals.TryGetValue(
                "__name__",
                out object? configuredName)
                ? configuredName as string
                : null;
        }

        private static bool ContainsBareStarTypeComment(
            string source) {
            string[] lines = source.Split('\n');
            foreach (string sourceLine in lines) {
                string line = sourceLine.Trim();
                int comment = line.IndexOf(
                    "# type:",
                    StringComparison.Ordinal);
                if (comment > 0
                    && line.Substring(0, comment)
                        .TrimEnd()
                        .TrimEnd(',')
                        .EndsWith('*')) {
                    return true;
                }
            }
            return false;
        }

        public static PythonType complex => TypeCache.Complex;

        public static void delattr(CodeContext/*!*/ context, object? o, object? name) {
            PythonOps.DeleteAttr(context, o, GetAttributeName(name));
        }

        public static PythonType dict => TypeCache.Dict;

        public static PythonList dir(CodeContext/*!*/ context) {
            PythonList res = new PythonList(context, context.Dict.Keys);

            res.Sort(context);
            return res;
        }

        public static PythonList dir(CodeContext/*!*/ context, object? o) {
            IList<object?> ret = PythonOps.GetAttrNames(context, o);
            PythonList lret = new PythonList(context, ret);
            lret.Sort(context);
            return lret;
        }

        public static object divmod(CodeContext/*!*/ context, object? x, object? y) {
            return context.LanguageContext.DivMod(x, y);
        }

        public static PythonType enumerate => TypeCache.Enumerate;

        internal static PythonDictionary? GetAttrLocals(CodeContext/*!*/ context, object? locals) {
            PythonDictionary? attrLocals = null;
            if (locals == null) {
                if (context.IsTopLevel) {
                    attrLocals = context.Dict;
                }
            } else {
                attrLocals = locals as PythonDictionary ?? new PythonDictionary(new ObjectAttributesAdapter(context, locals));
            }
            return attrLocals;
        }

        [Documentation("eval(source[, globals[, locals]]) -> value\n\n" +
            "Evaluate the expression in the context of globals and locals.\n" +
            "The expression can be either be a string, bytes\n" +
            "or a code object returned by compile()")]
        [LightThrowing]
        public static object eval(CodeContext/*!*/ context, [NotNone] FunctionCode code, object? globals = null, object? locals = null) {
            PythonDictionary? globalDict = globals is null ? null : GetGlobals(context, globals);
            return code.Call(GetExecEvalScopeOptional(
                context,
                globalDict,
                locals,
                copyModule: false));
        }

        [Documentation("")] // provided by first overload
        [LightThrowing]
        public static object eval(CodeContext/*!*/ context, [NotNone] IBufferProtocol expression, object? globals = null, object? locals = null) {
            if (locals != null && !PythonOps.IsMappingType(context, locals)) {
                throw PythonOps.TypeError("locals must be mapping");
            }
            PrepareGlobalsForCompilation(context, globals);

            using var buffer = expression.GetBuffer();
            byte[] bytes = buffer.AsUnsafeArray() ?? buffer.ToArray();

            // Count number of whitespace characters to skip at the beginning.
            // It assumes an ASCII compatible encoding (like UTF-8 or Latin-1) but excludes UTF-16 or UTF-32.
            // This is not a problem as widechar Unicode encodings, to be recognized, must start with a BOM anyway
            // Whitespace after a BOM is not skipped (CPython behavior).
            int skip = 0;
            while (skip < bytes.Length && (bytes[skip] == (byte)' ' || bytes[skip] == (byte)'\t')) skip++;
            if (skip + 3 <= bytes.Length
                && bytes[skip] == 0xEF
                && bytes[skip + 1] == 0xBB
                && bytes[skip + 2] == 0xBF) {
                skip += 3;
            }

            var sourceUnit = context.LanguageContext.CreateSourceUnit(
                new MemoryStreamContentProvider(context.LanguageContext, bytes, skip, bytes.Length - skip, "<string>"),
                "<string>",
                SourceCodeKind.Expression);
            FunctionCode code;
            try {
                WarnCodeGeneration(
                    context,
                    sourceUnit,
                    ReadSourceCode(context, sourceUnit, bytes),
                    globals);
                PythonCompilerOptions compilerOptions =
                    GetRuntimeGeneratedCodeCompilerOptions(
                        context,
                        inheritContext: true,
                        cflags: 0);
                compilerOptions.ModuleName =
                    GetWarningModuleName(context, globals);
                compilerOptions.Module |= ModuleOptions.LightThrow;
                compilerOptions.Module &= ~ModuleOptions.ModuleBuiltins;
                code = FunctionCode.FromSourceUnit(
                    sourceUnit,
                    compilerOptions,
                    register: false);
            } catch (Exception ex) when (
                ex is DecoderFallbackException
                || ex.GetPythonException()
                    is PythonExceptions._UnicodeDecodeError) {
                throw PythonOps.SyntaxError(ex.Message);
            }

            return eval(context, code, globals, locals);
        }

        [LightThrowing]
        public static object eval(CodeContext/*!*/ context, [NotNone] string expression, object? globals = null, object? locals = null) {
            if (locals != null && !PythonOps.IsMappingType(context, locals)) {
                throw PythonOps.TypeError("locals must be mapping");
            }
            PrepareGlobalsForCompilation(context, globals);

            expression = expression.TrimStart(' ', '\t'); // CPython does whitespace trimming, but does not remove BOM
            ValidateSourceString(expression);

            var sourceUnit = context.LanguageContext.CreateSnippet(expression, "<string>", SourceCodeKind.Expression);
            WarnCodeGeneration(context, sourceUnit, expression, globals);
            var compilerOptions = GetRuntimeGeneratedCodeCompilerOptions(context, inheritContext: true, cflags: 0);
            compilerOptions.ModuleName =
                GetWarningModuleName(context, globals);
            compilerOptions.Module |= ModuleOptions.LightThrow;
            compilerOptions.Module &= ~ModuleOptions.ModuleBuiltins;
            var code = FunctionCode.FromSourceUnit(sourceUnit, compilerOptions, register: false);

            return eval(context, code, globals, locals);
        }

        [Documentation("exec(object[, globals[, locals]])\n\n" +
            "Read and execute code from an object, which can be a string, bytes or a code object.\n" +
            "The globals and locals are dictionaries providing the context.")]
        public static void exec(
            CodeContext/*!*/ context,
            [NotNone] FunctionCode code,
            object? globals = null,
            object? locals = null,
            object? closure = null) {
            if (closure is not null) {
                if (closure is not PythonTuple closureTuple) {
                    throw PythonOps.TypeError(
                        "closure must be a tuple, not {0}",
                        PythonOps.GetPythonTypeName(closure));
                }
                PythonTuple freeVariables = code.co_freevars;
                if (freeVariables.Count != closureTuple.Count) {
                    throw PythonOps.TypeError(
                        "{0}() requires a closure of exactly length {1}",
                        code.co_name,
                        freeVariables.Count);
                }
                foreach (object cell in closureTuple) {
                    if (cell is not ClosureCell) {
                        throw PythonOps.TypeError(
                            "closure must be a tuple of cell objects");
                    }
                }
                PythonDictionary functionGlobals = GetGlobals(context, globals);
                var internalClosure = new List<object>(closureTuple.Count + 1);
                foreach (object cell in closureTuple) {
                    internalClosure.Add(cell);
                }
                while (internalClosure.Count < 4) {
                    internalClosure.Add(
                        new ClosureCell(Uninitialized.Instance));
                }
                var function = new PythonFunction(
                    context,
                    code,
                    functionGlobals,
                    code.co_name,
                    argdefs: null,
                    closure: PythonTuple.MakeTuple(
                        internalClosure.ToArray()),
                    kwdefaults: null);
                code.Call(
                    function.Context,
                    allowFreeVariables: true);
                return;
            }

            PythonDictionary? execGlobals = globals is null
                ? null
                : GetGlobals(context, globals);

            if (locals != null && !PythonOps.IsMappingType(context, locals)) {
                throw PythonOps.TypeError($"locals must be mapping or None, not {PythonOps.GetPythonTypeName(locals)}");
            }

            CodeContext execContext = Builtin.GetExecEvalScopeOptional(
                context,
                execGlobals,
                locals,
                copyModule: true);
            code.Call(execContext);
        }

        [Documentation("")] // provided by first overload
        public static void exec(
            CodeContext/*!*/ context,
            [NotNone] string code,
            object? globals = null,
            object? locals = null,
            object? closure = null) {
            PrepareGlobalsForCompilation(context, globals);
            ValidateSourceString(code);
            SourceUnit source = context.LanguageContext.CreateSnippet(code, "<string>", SourceCodeKind.Statements);
            WarnCodeGeneration(context, source, code, globals);
            PythonCompilerOptions compilerOptions =
                GetRuntimeGeneratedCodeCompilerOptions(context, true, 0);
            compilerOptions.ModuleName =
                GetWarningModuleName(context, globals);
            var funcCode = FunctionCode.FromSourceUnit(source, compilerOptions, false);

            exec(context, funcCode, globals, locals, closure);
        }

        [Documentation("")] // provided by first overload
        public static void exec(
            CodeContext/*!*/ context,
            [NotNone] IBufferProtocol code,
            object? globals = null,
            object? locals = null,
            object? closure = null) {
            PrepareGlobalsForCompilation(context, globals);
            using var buffer = code.GetBuffer();
            byte[] bytes = buffer.AsUnsafeArray() ?? buffer.ToArray();
            SourceUnit source = context.LanguageContext.CreateSourceUnit(
                new MemoryStreamContentProvider(context.LanguageContext, bytes, "<string>"),
                "<string>",
                SourceCodeKind.Statements);
            WarnCodeGeneration(
                context,
                source,
                ReadSourceCode(context, source, bytes),
                globals);
            PythonCompilerOptions compilerOptions =
                GetRuntimeGeneratedCodeCompilerOptions(context, true, 0);
            compilerOptions.ModuleName =
                GetWarningModuleName(context, globals);
            var funcCode = FunctionCode.FromSourceUnit(source, compilerOptions, false);

            exec(context, funcCode, globals, locals, closure);
        }

        public static PythonType filter => DynamicHelpers.GetPythonTypeFromType(typeof(Filter));

        public static PythonType @float => TypeCache.Double;

        public static string format(CodeContext/*!*/ context, object? argValue, [NotNone] string formatSpec = "")
            => PythonOps.Format(context, argValue, formatSpec);

        public static PythonType frozenset => TypeCache.FrozenSet;

        public static object? getattr(CodeContext/*!*/ context, object? o, object? name) {
            return PythonOps.GetBoundAttr(context, o, GetAttributeName(name));
        }

        public static object? getattr(CodeContext/*!*/ context, object? o, object? name, object? def) {
            return PythonOps.TryGetBoundAttr(
                context,
                o,
                GetAttributeName(name),
                out object? ret)
                ? ret
                : def;
        }

        public static PythonDictionary globals(CodeContext/*!*/ context) {
            return context.ModuleContext.Globals;
        }

        public static bool hasattr(CodeContext/*!*/ context, object? o, object? name) {
            return PythonOps.HasAttr(context, o, GetAttributeName(name));
        }

        public static int hash(CodeContext/*!*/ context, object? o) {
            return PythonContext.Hash(o);
        }

        public static int hash(CodeContext/*!*/ context, [NotNone] PythonTuple o) {
            return ((IStructuralEquatable)o).GetHashCode(context.LanguageContext.EqualityComparerNonGeneric);
        }

        // this is necessary because overload resolution selects the int form.
        public static int hash(CodeContext/*!*/ context, char o) {
            return PythonContext.Hash(o);
        }

        public static int hash(CodeContext/*!*/ context, int o) {
            return Int32Ops.__hash__(o);
        }

        public static int hash(CodeContext/*!*/ context, [NotNone] string o) {
            return o.GetHashCode();
        }

        // this is necessary because overload resolution will coerce extensible strings to strings.
        public static int hash(CodeContext/*!*/ context, [NotNone] ExtensibleString o) {
            return hash(context, (object)o);
        }

        public static int hash(CodeContext/*!*/ context, [NotNone] BigInteger o) {
            return BigIntegerOps.__hash__(o);
        }

        public static int hash(CodeContext/*!*/ context, [NotNone] Extensible<BigInteger> o) {
            return PythonContext.Hash(o);
        }

        public static void help(CodeContext/*!*/ context, object? o) {
            StringBuilder doc = new StringBuilder();
            List<object?> doced = new List<object?>();  // document things only once

            help(context, doced, doc, 0, o);

            if (doc.Length == 0) {
                if (!(o is string)) {
                    help(context, DynamicHelpers.GetPythonType(o));
                    return;
                }
                doc.Append("no documentation found for ");
                doc.Append(PythonOps.Repr(context, o));
            }

            string[] strings = doc.ToString().Split('\n');
            for (int i = 0; i < strings.Length; i++) {
                /* should read only a key, not a line, but we don't seem
                 * to have a way to do that...
                if ((i % Console.WindowHeight) == 0) {
                    Ops.Print(context.SystemState, "-- More --");
                    Ops.ReadLineFromSrc(context.SystemState);
                }*/
                PythonOps.PrintWithDest(context, context.LanguageContext.SystemStandardOut, strings[i]);
            }
        }

        private static void help(CodeContext/*!*/ context, List<object?>/*!*/ doced, StringBuilder/*!*/ doc, int indent, object? obj) {
            if (doced.Contains(obj)) return;  // document things only once
            doced.Add(obj);

            if (obj is string strVal) {
                if (indent != 0) return;

                // try and find things that string could refer to,
                // then call help on them.
                foreach (object module in context.LanguageContext.SystemStateModules.Values) {
                    IList<object?> attrs = PythonOps.GetAttrNames(context, module);
                    PythonList candidates = new PythonList();
                    foreach (string? s in attrs) {
                        if (s == strVal) {
                            object? modVal;
                            if (!PythonOps.TryGetBoundAttr(context, module, strVal, out modVal))
                                continue;

                            candidates.append(modVal);
                        }
                    }

                    // favor types, then built-in functions, then python functions,
                    // and then only display help for one.
                    PythonType? type = null;
                    BuiltinFunction? builtinFunction = null;
                    PythonFunction? function = null;
                    for (int i = 0; i < candidates.__len__(); i++) {
                        if ((type = candidates[i] as PythonType) != null) {
                            break;
                        }

                        if (builtinFunction == null && (builtinFunction = candidates[i] as BuiltinFunction) != null)
                            continue;

                        if (function == null && (function = candidates[i] as PythonFunction) != null)
                            continue;
                    }

                    if (type != null) help(context, doced, doc, indent, type);
                    else if (builtinFunction != null) help(context, doced, doc, indent, builtinFunction);
                    else if (function != null) help(context, doced, doc, indent, function);
                }
            } else if (obj is PythonType type) {
                // find all the functions, and display their
                // documentation
                if (indent == 0) {
                    doc.AppendFormat("Help on {0} in module {1}\n\n", type.Name, PythonOps.GetBoundAttr(context, type, "__module__"));
                }

                if (type.TryResolveSlot(context, "__doc__", out PythonTypeSlot dts)) {
                    if (dts.TryGetValue(context, null, type, out object docText) && docText != null)
                        AppendMultiLine(doc, docText.ToString() + Environment.NewLine, indent);
                    AppendIndent(doc, indent);
                    doc.AppendLine("Data and other attributes defined here:");
                    AppendIndent(doc, indent);
                    doc.AppendLine();
                }

                PythonList names = type.GetMemberNames(context);
                names.Sort(context);

                foreach (string? name in names) {
                    if (name == "__class__") continue;

                    if (type.TryLookupSlot(context, name, out PythonTypeSlot value) &&
                        value.TryGetValue(context, null, type, out object val)) {
                        help(context, doced, doc, indent + 1, val);
                    }
                }
            } else if (obj is BuiltinMethodDescriptor methodDesc) {
                if (indent == 0) doc.AppendFormat("Help on method-descriptor {0}\n\n", methodDesc.__name__);
                AppendIndent(doc, indent);
                doc.Append(methodDesc.__name__);
                doc.Append("(...)\n");

                AppendMultiLine(doc, methodDesc.__doc__, indent + 1);
            } else if (obj is BuiltinFunction builtinFunction) {
                if (indent == 0) doc.AppendFormat("Help on built-in function {0}\n\n", builtinFunction.Name);
                AppendIndent(doc, indent);
                doc.Append(builtinFunction.Name);
                doc.Append("(...)\n");

                AppendMultiLine(doc, builtinFunction.__doc__, indent + 1);
            } else if (obj is PythonFunction function) {
                if (indent == 0) doc.AppendFormat("Help on function {0} in module {1}:\n\n", function.__name__, function.__module__);

                AppendIndent(doc, indent);
                doc.Append(function.GetSignatureString());
                string pfDoc = Converter.ConvertToString(function.__doc__);
                if (!string.IsNullOrEmpty(pfDoc)) {
                    AppendMultiLine(doc, pfDoc, indent);
                }
            } else if (obj is Method method && method.__func__ is PythonFunction func) {
                if (indent == 0) doc.AppendFormat("Help on method {0} in module {1}:\n\n", func.__name__, func.__module__);

                AppendIndent(doc, indent);
                doc.Append(func.GetSignatureString());
                doc.AppendFormat(" method of {0} instance\n", PythonOps.ToString(method.im_class));

                string pfDoc = Converter.ConvertToString(func.__doc__);
                if (!string.IsNullOrEmpty(pfDoc)) {
                    AppendMultiLine(doc, pfDoc, indent);
                }
            } else if (obj is PythonModule pyModule) {
                foreach (string name in pyModule.__dict__.Keys) {
                    if (name == "__class__" || name == "__builtins__") continue;

                    if (pyModule.__dict__.TryGetValue(name, out object value)) {
                        help(context, doced, doc, indent + 1, value);
                    }
                }
            }
        }

        private static void AppendMultiLine(StringBuilder doc, string multiline, int indent) {
            string[] docs = multiline.Split('\n');
            for (int i = 0; i < docs.Length; i++) {
                AppendIndent(doc, indent + 1);
                doc.Append(docs[i]);
                doc.Append('\n');
            }
        }

        private static void AppendIndent(StringBuilder doc, int indent) {
            doc.Append(" |  ");
            for (int i = 0; i < indent; i++) doc.Append("    ");
        }

        public static string hex(object? number) {
            object index = PythonOps.Index(number);
            if (index is int x) {
                if (x < 0) {
                    return "-0x" + Convert.ToString(-x, 16);
                } else {
                    return "0x" + Convert.ToString(x, 16);
                }
            } else if (index is BigInteger bi) {
                var b = bi;
                if (b == 0) {
                    return "0x0";
                } else if (b < 0) {
                    return "-0x" + ToHexString(-b);
                } else {
                    return "0x" + ToHexString(b);
                }
            } else {
                throw new InvalidOperationException();
            }

            static string ToHexString(BigInteger b) {
                var val = b.ToString("x");
                if (val[0] == '0') val = val.TrimStart('0'); // positive values with the most significant bit set are padded with a 0
                return val;
            }
        }

        public static object id(object? o) {
            long res = PythonOps.Id(o);
            if (PythonOps.Id(o) <= int.MaxValue) {
                return (int)res;
            }
            return (BigInteger)res;
        }

        public static PythonType @int => TypeCache.BigInteger;

        public static bool isinstance(object? o, [NotNone] PythonType typeinfo) {
            return PythonOps.IsInstance(o, typeinfo);
        }

        public static bool isinstance(CodeContext context, object? o, [NotNone] PythonTuple typeinfo) {
            return PythonOps.IsInstance(context, o, typeinfo);
        }

        public static bool isinstance(CodeContext context, object? o, object? typeinfo) {
            return PythonOps.IsInstance(context, o, typeinfo);
        }

        public static bool issubclass(CodeContext context, [NotNone] PythonType c, object? typeinfo) {
            return PythonOps.IsSubClass(context, c, typeinfo);
        }

        public static bool issubclass(CodeContext context, [NotNone] PythonType c, [NotNone] PythonType typeinfo) {
            return PythonOps.IsSubClass(c, typeinfo);
        }

        [LightThrowing]
        public static object issubclass(CodeContext/*!*/ context, object? o, object? typeinfo) {
            return IssubclassWorker(
                context,
                o,
                typeinfo,
                new HashSet<object>(
                    ReferenceEqualityComparer<object>.Instance));
        }

        private static object IssubclassWorker(
            CodeContext context,
            object? o,
            object? typeinfo,
            HashSet<object> active) {
            if (typeinfo is PythonTuple pt) {
                // Recursively inspect nested tuple(s)
                foreach (object? subTypeInfo in pt) {
                    try {
                        PythonOps.FunctionPushFrame(context.LanguageContext);
                        var res = IssubclassWorker(
                            context,
                            o,
                            subTypeInfo,
                            active);
                        if (res == ScriptingRuntimeHelpers.True) {
                            return ScriptingRuntimeHelpers.True;
                        } else if (LightExceptions.IsLightException(res)) {
                            return res;
                        }
                    } finally {
                        PythonOps.FunctionPopFrame();
                    }
                }
                return ScriptingRuntimeHelpers.False;
            }

            if (o is not PythonType
                && o is not IPythonObject
                && o is not Type) {
                return LightExceptions.Throw(
                    PythonOps.TypeError(
                        "issubclass() arg 1 must be a class"));
            }

            if (typeinfo is not PythonType
                && PythonOps.TryGetBoundAttr(
                    typeinfo,
                    "__subclasscheck__",
                    out object? subclassCheck)
                && PythonOps.IsCallable(context, subclassCheck)) {
                object? result = PythonCalls.Call(
                    context,
                    subclassCheck,
                    o);
                if (result is bool isSubclass) {
                    return isSubclass
                        ? ScriptingRuntimeHelpers.True
                        : ScriptingRuntimeHelpers.False;
                }
                if (result != NotImplementedType.Value) {
                    return LightExceptions.Throw(
                        PythonOps.TypeError(
                            "__subclasscheck__() must return a bool or NotImplemented"));
                }
            }

            if (!PythonOps.TryGetBoundAttr(o, "__bases__", out object? bases) || !(bases is PythonTuple tupleBases)) {
                return LightExceptions.Throw(PythonOps.TypeError("issubclass() arg 1 must be a class"));
            }

            if (o == typeinfo) {
                return ScriptingRuntimeHelpers.True;
            }
            if (o is not null && !active.Add(o)) {
                throw PythonOps.RecursionError(
                    "maximum recursion depth exceeded");
            }
            try {
                foreach (object? baseCls in tupleBases) {
                    if (baseCls == typeinfo) {
                        return ScriptingRuntimeHelpers.True;
                    } else if (baseCls is PythonType pyType) {
                        bool result;
                        try {
                            PythonOps.FunctionPushFrame(
                                context.LanguageContext);
                            result = issubclass(
                                context,
                                pyType,
                                typeinfo);
                        } finally {
                            PythonOps.FunctionPopFrame();
                        }
                        if (result) {
                            return ScriptingRuntimeHelpers.True;
                        }
                    } else if (hasattr(context, baseCls, "__bases__")) {
                        object? res;
                        try {
                            PythonOps.FunctionPushFrame(
                                context.LanguageContext);
                            res = IssubclassWorker(
                                context,
                                baseCls,
                                typeinfo,
                                active);
                        } finally {
                            PythonOps.FunctionPopFrame();
                        }
                        if (res == ScriptingRuntimeHelpers.True) {
                            return ScriptingRuntimeHelpers.True;
                        } else if (LightExceptions.IsLightException(res)) {
                            return res;
                        }
                    }
                }
            } finally {
                if (o is not null) {
                    active.Remove(o);
                }
            }

            return ScriptingRuntimeHelpers.False;
        }

        public static object iter(CodeContext/*!*/ context, object? o) {
            return PythonOps.GetEnumeratorObject(context, o);
        }

        public static object iter(CodeContext/*!*/ context, object? func, object? sentinel) {
            if (!PythonOps.IsCallable(context, func)) {
                throw PythonOps.TypeError("iter(v, w): v must be callable");
            }
            return new SentinelIterator(context, func, sentinel);
        }

        public static int len([NotNone] string/*!*/ str) {
            return str.Length;
        }

        public static int len([NotNone] ExtensibleString/*!*/ str) {
            return str.__len__();
        }

        public static int len([NotNone] PythonList/*!*/ list) {
            return list.__len__();
        }

        public static int len([NotNone] PythonTuple/*!*/ tuple) {
            return tuple.__len__();
        }

        public static int len([NotNone] PythonDictionary/*!*/ dict) {
            return dict.__len__();
        }

        public static int len([NotNone] ICollection/*!*/ collection) {
            return collection.Count;
        }

        public static object len(object? o) {
            return PythonOps.Length(o, out int res, out BigInteger bigRes) ? (object)res : bigRes;
        }

        public static PythonType set => TypeCache.Set;

        public static PythonType list => TypeCache.PythonList;

        public static object locals(CodeContext/*!*/ context) {
            PythonDictionary dict = context.Dict;
            if (dict._storage is ObjectAttributesAdapter adapter) {
                // we've wrapped Locals in an PythonDictionary, give the user back the
                // original object.
                return adapter.Backing;
            }

            if (dict._storage is RuntimeVariablesDictionaryStorage {
                    IsClassNamespace: false
                }) {
                return new PythonDictionary(dict);
            }
            return context.Dict;
        }

        public static PythonType memoryview => DynamicHelpers.GetPythonTypeFromType(typeof(MemoryView));

        public static PythonType map => DynamicHelpers.GetPythonTypeFromType(typeof(Map));

        private static readonly object UndefinedKeywordArgument = new object();

        private static object? MaxWithDefault(CodeContext/*!*/ context, object? x, object? def) {
            IEnumerator i = PythonOps.GetEnumerator(context, x);
            if (!i.MoveNext()) {
                if (def != UndefinedKeywordArgument) return def;
                throw PythonOps.ValueError("max() iterable argument is empty");
            }
            object? ret = i.Current;
            PythonContext pc = context.LanguageContext;
            while (i.MoveNext()) {
                if (pc.GreaterThan(i.Current, ret)) ret = i.Current;
            }
            return ret;
        }

        public static object? max(CodeContext/*!*/ context, object? x)
            => MaxWithDefault(context, x, UndefinedKeywordArgument);

        public static object? max(CodeContext/*!*/ context, object? x, object? y)
            => context.LanguageContext.GreaterThan(y, x) ? y : x;

        public static object? max(CodeContext/*!*/ context, [NotNone] params object?[] args) {
            if (args.Length > 0) {
                object? ret = args[0];
                if (args.Length == 1) {
                    return max(context, ret);
                }

                PythonContext pc = context.LanguageContext;
                for (int i = 1; i < args.Length; i++) {
                    if (pc.GreaterThan(args[i], ret)) {
                        ret = args[i];
                    }
                }
                return ret;
            } else {
                throw PythonOps.TypeError("max expected at least 1 argument, got 0");
            }

        }

        public static object? max(CodeContext/*!*/ context, object? x, [ParamDictionary] IDictionary<string, object?> dict) {
            VerifyKeys(nameof(max), dict, out object? method, out object? def);

            if (method == UndefinedKeywordArgument || method == null) { // null key is allowed since CPython 3.8
                return MaxWithDefault(context, x, def);
            }

            IEnumerator i = PythonOps.GetEnumerator(context, x);
            if (!i.MoveNext()) {
                if (def != UndefinedKeywordArgument) return def;
                throw PythonOps.ValueError("max() arg is an empty sequence");
            }

            object? ret = i.Current;
            object? retValue = PythonCalls.Call(context, method, i.Current);
            PythonContext pc = context.LanguageContext;
            while (i.MoveNext()) {
                object? tmpRetValue = PythonCalls.Call(context, method, i.Current);
                if (pc.GreaterThan(tmpRetValue, retValue)) {
                    ret = i.Current;
                    retValue = tmpRetValue;
                }
            }
            return ret;
        }

        public static object? max(CodeContext/*!*/ context, object? x, object? y, [ParamDictionary] IDictionary<string, object?> dict) {
            VerifyKeysNoDefault(nameof(max), dict, out object? method);

            if (method == null) return max(context, x, y); // null key is allowed since CPython 3.8

            PythonContext pc = context.LanguageContext;
            return pc.GreaterThan(PythonCalls.Call(context, method, y), PythonCalls.Call(context, method, x)) ? y : x;
        }

        public static object? max(CodeContext/*!*/ context, [ParamDictionary] IDictionary<string, object?> dict, [NotNone] params object?[] args) {
            if (args.Length == 0) throw PythonOps.TypeError("max expected at least 1 argument, got 0");

            VerifyKeysNoDefault(nameof(max), dict, out object? method);

            if (method == null) return max(context, args); // null key is allowed since CPython 3.8
            if (args.Length == 1) return max(context, args[0], dict);

            int retIndex = 0;
            object? retValue = PythonCalls.Call(context, method, args[retIndex]);
            PythonContext pc = context.LanguageContext;
            for (int i = 1; i < args.Length; i++) {
                object? tmpRetValue = PythonCalls.Call(context, method, args[i]);
                if (pc.GreaterThan(tmpRetValue, retValue)) {
                    retIndex = i;
                    retValue = tmpRetValue;
                }
            }
            return args[retIndex];
        }

        private static object? MinWithDefault(CodeContext/*!*/ context, object? x, object? def) {
            IEnumerator i = PythonOps.GetEnumerator(context, x);
            if (!i.MoveNext()) {
                if (def != UndefinedKeywordArgument) return def;
                throw PythonOps.ValueError("min() iterable argument is empty");
            }
            object? ret = i.Current;
            PythonContext pc = context.LanguageContext;
            while (i.MoveNext()) {
                if (pc.LessThan(i.Current, ret)) ret = i.Current;
            }
            return ret;
        }

        public static object? min(CodeContext/*!*/ context, object? x)
            => MinWithDefault(context, x, UndefinedKeywordArgument);

        public static object? min(CodeContext/*!*/ context, object? x, object? y)
            => context.LanguageContext.LessThan(y, x) ? y : x;

        public static object? min(CodeContext/*!*/ context, [NotNone] params object?[] args) {
            if (args.Length > 0) {
                object? ret = args[0];
                if (args.Length == 1) {
                    return min(context, ret);
                }

                PythonContext pc = context.LanguageContext;
                for (int i = 1; i < args.Length; i++) {
                    if (pc.LessThan(args[i], ret)) ret = args[i];
                }
                return ret;
            } else {
                throw PythonOps.TypeError("min expected at least 1 argument, got 0");
            }
        }

        public static object? min(CodeContext/*!*/ context, object? x, [ParamDictionary] IDictionary<string, object?> dict) {
            VerifyKeys(nameof(min), dict, out object? method, out object? def);

            if (method == UndefinedKeywordArgument || method == null) { // null key is allowed since CPython 3.8
                return MinWithDefault(context, x, def);
            }

            IEnumerator i = PythonOps.GetEnumerator(context, x);
            if (!i.MoveNext()) {
                if (def != UndefinedKeywordArgument) return def;
                throw PythonOps.ValueError("min() arg is an empty sequence");
            }

            object? ret = i.Current;
            object? retValue = PythonCalls.Call(context, method, i.Current);
            PythonContext pc = context.LanguageContext;
            while (i.MoveNext()) {
                object? tmpRetValue = PythonCalls.Call(context, method, i.Current);
                if (pc.LessThan(tmpRetValue, retValue)) {
                    ret = i.Current;
                    retValue = tmpRetValue;
                }
            }
            return ret;
        }

        public static object? min(CodeContext/*!*/ context, object? x, object? y, [ParamDictionary] IDictionary<string, object?> dict) {
            VerifyKeysNoDefault(nameof(min), dict, out object? method);

            if (method == null) return min(context, x, y); // null key is allowed since CPython 3.8

            return context.LanguageContext.LessThan(PythonCalls.Call(context, method, y), PythonCalls.Call(context, method, x)) ? y : x;
        }

        public static object? min(CodeContext/*!*/ context, [ParamDictionary] IDictionary<string, object?> dict, [NotNone] params object?[] args) {
            if (args.Length == 0) throw PythonOps.TypeError("min expected at least 1 argument, got 0");

            VerifyKeysNoDefault(nameof(min), dict, out object? method);

            if (method == null) return min(context, args); // null key is allowed since CPython 3.8
            if (args.Length == 1) return min(context, args[0], dict);

            int retIndex = 0;
            object? retValue = PythonCalls.Call(context, method, args[retIndex]);
            PythonContext pc = context.LanguageContext;
            for (int i = 1; i < args.Length; i++) {
                object? tmpRetValue = PythonCalls.Call(context, method, args[i]);
                if (pc.LessThan(tmpRetValue, retValue)) {
                    retIndex = i;
                    retValue = tmpRetValue;
                }
            }
            return args[retIndex];
        }

        private static void VerifyKeysNoDefault(string name, IDictionary<string, object?> dict, out object? method) {
            VerifyKeys(name, dict, out method, out object? def);
            if (def != UndefinedKeywordArgument)
                throw PythonOps.TypeError("Cannot specify a default for {0}() with multiple positional arguments", name);
        }

        private static void VerifyKeys(string name, IDictionary<string, object?> dict, out object? method, out object? def) {
            if (dict.Count > 2) {
                throw PythonOps.TypeError("{0}() takes at most 2 keyword arguments ({1} given)", name, dict.Count);
            }

            method = def = UndefinedKeywordArgument;

            foreach (var pair in dict) {
                switch (pair.Key) {
                    case "key":
                        method = pair.Value;
                        break;
                    case "default":
                        def = pair.Value;
                        break;
                    default:
                        throw PythonOps.TypeError("{1}() got an unexpected keyword argument '{0}'", pair.Key, name);
                }
            }
        }

        /// <summary>
        /// Calls the __next__ method of an iterable
        /// </summary>
        /// <param name="iter">Iterable instance</param>
        /// <returns>Next object or throws an StopIterator exception</returns>
        public static object? next([NotNone] IEnumerator iter) {
            if (iter.MoveNext()) {
                return iter.Current;
            } else {
                throw PythonOps.StopIteration();
            }
        }

        /// <summary>
        /// Calls the __next__ method of an iterable
        /// </summary>
        /// <param name="iter">Iterable instance</param>
        /// <param name="defaultVal">Default operation value</param>
        /// <returns>Next object or throws an StopIterator exception</returns>
        public static object? next([NotNone] IEnumerator iter, object? defaultVal) {
            if (iter.MoveNext()) {
                return iter.Current;
            } else {
                return defaultVal;
            }
        }

        [LightThrowing]
        public static object? next([NotNone] PythonGenerator gen) {
            return gen.__next__();
        }

        [LightThrowing]
        public static object? next([NotNone] PythonGenerator gen, object? defaultVal) {
            object? res = gen.__next__();
            Exception? exc = LightExceptions.GetLightException(res);

            if (exc != null && exc is StopIterationException) {
                return defaultVal;
            }

            return res;
        }

        public static object? next(CodeContext/*!*/ context, object? iter) {
            if (PythonTypeOps.TryInvokeUnaryOperator(context, iter, "__next__", out object? value))
                return value;

            throw PythonOps.TypeErrorForNotAnIterator(iter);
        }

        public static object? next(CodeContext/*!*/ context, object? iter, object? defaultVal) {
            try {
                return next(context, iter);
            } catch (StopIterationException) {
                return defaultVal;
            }
        }

        public static object aiter(CodeContext/*!*/ context, object? asyncIterable) {
            if (!PythonTypeOps.TryInvokeUnaryOperator(
                    context,
                    asyncIterable,
                    "__aiter__",
                    out object? iterator)
                || !PythonOps.TryGetBoundAttr(context, iterator, "__anext__", out _)) {
                throw PythonOps.TypeError(
                    "'{0}' object is not an async iterable",
                    PythonOps.GetPythonTypeName(asyncIterable));
            }

            return iterator;
        }

        public static object anext(CodeContext/*!*/ context, object? asyncIterator) {
            if (!PythonTypeOps.TryInvokeUnaryOperator(
                    context,
                    asyncIterator,
                    "__anext__",
                    out object? awaitable)) {
                throw PythonOps.TypeError(
                    "'{0}' object is not an async iterator",
                    PythonOps.GetPythonTypeName(asyncIterator));
            }

            return new AsyncNextAwaitable(awaitable, null, false);
        }

        public static object anext(
            CodeContext/*!*/ context,
            object? asyncIterator,
            object? defaultValue) {
            if (!PythonTypeOps.TryInvokeUnaryOperator(
                    context,
                    asyncIterator,
                    "__anext__",
                    out object? awaitable)) {
                throw PythonOps.TypeError(
                    "'{0}' object is not an async iterator",
                    PythonOps.GetPythonTypeName(asyncIterator));
            }

            return new AsyncNextAwaitable(awaitable, defaultValue, true);
        }

        public static PythonType @object => TypeCache.Object;

        public static string oct(object? number) {
            object index = PythonOps.Index(number);
            if (index is int) {
                int x = (int)index;
                if (x < 0) {
                    return "-0o" + Convert.ToString(-x, 8);
                } else {
                    return "0o" + Convert.ToString(x, 8);
                }
            } else if (index is BigInteger bi) {
                var b = bi;
                if (b < 0) {
                    return "-0o" + (-b).ToString(8);
                } else {
                    return "0o" + b.ToString(8);
                }
            } else {
                throw new InvalidOperationException();
            }
        }

        /// <summary>
        /// Open file and return a corresponding file object.
        /// </summary>
        public static PythonIOModule._IOBase open(CodeContext context, [NotNone] object file,
            [NotNone] string mode = "r",
            int buffering = -1,
            string? encoding = null,
            string? errors = null,
            string? newline = null,
            bool closefd = true,
            object? opener = null) {
            return PythonIOModule.open(context, file, mode, buffering, encoding, errors, newline, closefd, opener);
        }

        /// <summary>
        /// Creates a new Python file object from a .NET stream object.
        ///
        /// stream -> the stream to wrap in a file object.
        /// </summary>
        public static PythonIOModule.FileIO open(CodeContext context, [NotNone] Stream stream) {
            return new PythonIOModule.FileIO(context, stream);
        }

        public static int ord(object? value) {
            if (value is char) {
                return (char)value;
            }

            string? stringValue = value as string;
            if (stringValue == null) {
                if (value is ExtensibleString es) stringValue = es.Value;
            }

            if (stringValue != null) {
                if (stringValue.Length == 2 && char.IsSurrogatePair(stringValue, 0)) {
                    return char.ConvertToUtf32(stringValue, 0);
                }
                if (stringValue.Length != 1) {
                    throw PythonOps.TypeError("expected a character, but string of length {0} found", stringValue.Length);
                }
                return stringValue[0];
            }

            if (value is IList<byte> bytes) {
                if (bytes.Count != 1) {
                    throw PythonOps.TypeError("expected a character, but string of length {0} found", bytes.Count);
                }

                return bytes[0];
            }

            throw PythonOps.TypeError("expected a character, but {0} found", PythonOps.GetPythonTypeName(value));
        }

        public static object pow(CodeContext/*!*/ context, object? @base, object? exp) {
            return context.LanguageContext.Operation(PythonOperationKind.Power, @base, exp);
        }

        public static object pow(CodeContext/*!*/ context, object? @base, object? exp, object? mod) {
            try {
                return PythonOps.PowerMod(context, @base, exp, mod);
            } catch (DivideByZeroException) {
                throw PythonOps.ValueError("3rd argument cannot be 0");
            }
        }

        public static void print(CodeContext/*!*/ context, [NotNone] params object?[] args) {
            PrintHelper(context, " ", "\n", null, args, false);
        }

        public static void print(CodeContext/*!*/ context, [ParamDictionary] IDictionary<string, object?> kwargs, [NotNone] params object?[] args) {
            object? sep = AttrCollectionPop(kwargs, "sep", " ");
            if (sep != null && !(sep is string)) {
                throw PythonOps.TypeError("sep must be None or str, not {0}", PythonOps.GetPythonTypeName(sep));
            }

            object? end = AttrCollectionPop(kwargs, "end", "\n");
            if (end != null && !(end is string)) {
                throw PythonOps.TypeError("end must be None or str, not {0}", PythonOps.GetPythonTypeName(end));
            }

            object? file = AttrCollectionPop(kwargs, "file", null);

            bool flush = Converter.ConvertToBoolean(AttrCollectionPop(kwargs, "flush", false));

            if (kwargs.Count != 0) {
                throw PythonOps.TypeError(
                    "'{0}' is an invalid keyword argument for this function",
                    new List<object>(kwargs.Keys)[0]
                );
            }

            PrintHelper(context, (string?)sep ?? " ", (string?)end ?? "\n", file, args, flush);
        }

        private static object? AttrCollectionPop(IDictionary<string, object?> kwargs, string name, object? defaultValue) {
            object? res;
            if (kwargs.TryGetValue(name, out res)) {
                kwargs.Remove(name);
            } else {
                res = defaultValue;
            }
            return res;
        }

        private static void PrintHelper(CodeContext/*!*/ context, string/*!*/ sep, string/*!*/ end, object? file, object?[]/*!*/ args, bool flush) {
            PythonContext pc = context.LanguageContext;

            if (file == null) {
                file = pc.SystemStandardOut;
            }
            if (file == null) {
                throw PythonOps.RuntimeError("lost sys.std_out");
            }

            if (args == null) {
                // passing None to print passes a null object array
                args = new object[1];
            }

            var pf = file as PythonIOModule._IOBase;

            for (int i = 0; i < args.Length; i++) {
                string text = PythonOps.ToString(context, args[i]);

                if (pf != null) {
                    pf.write(context, text);
                } else {
                    pc.WriteCallSite.Target(
                        pc.WriteCallSite,
                        context,
                        PythonOps.GetBoundAttr(context, file, "write"),
                        text
                    );
                }

                if (i != args.Length - 1) {
                    if (pf != null) {
                        pf.write(context, sep);
                    } else {
                        pc.WriteCallSite.Target(
                            pc.WriteCallSite,
                            context,
                            PythonOps.GetBoundAttr(context, file, "write"),
                            sep
                        );
                    }
                }
            }

            if (pf != null) {
                pf.write(context, end);
            } else {
                pc.WriteCallSite.Target(
                    pc.WriteCallSite,
                    context,
                    PythonOps.GetBoundAttr(context, file, "write"),
                    end
                );
            }

            if (flush) {
                if (pf != null) {
                    pf.flush(context);
                } else {
                    PythonOps.Invoke(context, file, "flush");
                }
            }
        }

        public static PythonType property => DynamicHelpers.GetPythonTypeFromType(typeof(PythonProperty));

        public static PythonType range => DynamicHelpers.GetPythonTypeFromType(typeof(Runtime.PythonRange));

        public static string input(CodeContext/*!*/ context) {
            return input(context, null);
        }

        public static string input(CodeContext/*!*/ context, object? prompt) {
            var pc = context.LanguageContext;
            var readlineModule = pc.GetModuleByName("readline");
            string? line;
            if (readlineModule != null) {
                var rl = readlineModule.GetAttributeNoThrow(context, "rl");
                line = PythonOps.Invoke(context, rl, "readline", new[] { prompt }) as string;
            } else {
                if (prompt != null) {
                    PythonOps.PrintWithDestNoNewline(context, context.LanguageContext.SystemStandardOut, prompt, flush: true);
                }
                line = PythonOps.ReadLineFromSrc(context, context.LanguageContext.SystemStandardIn) as string;
            }
            if (line is null || line.Length == 0) throw PythonOps.EofError("EOF when reading a line");
            if (line.EndsWith('\n')) return line.Substring(0, line.Length - 1);
            return line;
        }

        public static object repr(CodeContext/*!*/ context, object? o)
            => PythonOps.GetReprObject(context, o);

        public static PythonType reversed => DynamicHelpers.GetPythonTypeFromType(typeof(ReversedEnumerator));

        public static object? round(CodeContext/*!*/ context, object? number) {
            // performance optimization for common cases
            if (number is double d) {
                return DoubleOps.__round__(d);
            }

            if (number is float f) {
                return SingleOps.__round__(f);
            }

            if (number is int i) {
                return Int32Ops.__round__(i);
            }

            if (number is BigInteger bi) {
                return BigIntegerOps.__round__(bi);
            }

            if (PythonTypeOps.TryInvokeUnaryOperator(context, number, "__round__", out object? val)) {
                return val;
            }

            throw PythonOps.TypeError("type {0} doesn't define __round__ method", PythonOps.GetPythonTypeName(number));
        }

        public static object? round(CodeContext/*!*/ context, object? number, object? ndigits) {
            if (ndigits is null) { // new in Python 3.5
                return round(context, number);
            }

            // performance optimization for common cases
            if (ndigits is int ndi) {
                if (number is double d) {
                    return DoubleOps.__round__(d, ndi);
                }
                if (number is float f) {
                    return SingleOps.__round__(f, ndi);
                }
                if (number is int i) {
                    return Int32Ops.__round__(i, ndi);
                }
                if (number is BigInteger bi) {
                    return BigIntegerOps.__round__(bi, ndi);
                }
            }

            if (ndigits is BigInteger ndbi) {
                if (number is double d) {
                    return DoubleOps.__round__(d, ndbi);
                }
                if (number is float f) {
                    return SingleOps.__round__(f, ndbi);
                }
                if (number is int i) {
                    return Int32Ops.__round__(i, ndbi);
                }
                if (number is BigInteger bi) {
                    return BigIntegerOps.__round__(bi, ndbi);
                }
            }

            if (PythonTypeOps.TryInvokeBinaryOperator(context, number, ndigits, "__round__", out object? val)) {
                return val;
            }

            throw PythonOps.TypeError("type {0} doesn't define __round__ method", PythonOps.GetPythonTypeName(number));
        }

        public static void setattr(CodeContext/*!*/ context, object? o, object? name, object? val) {
            PythonOps.SetAttr(context, o, GetAttributeName(name), val);
        }

        private static string GetAttributeName(object? name) {
            if (PythonOps.IsInstance(name, TypeCache.String)
                && Converter.TryConvertToString(name, out string? converted)) {
                return converted;
            }

            throw PythonOps.TypeError(
                "attribute name must be string, not '{0}'",
                PythonOps.GetPythonTypeName(name));
        }

        public static PythonType slice => DynamicHelpers.GetPythonTypeFromType(typeof(Slice));

        public static PythonList sorted(CodeContext/*!*/ context,
            object? iterable,
            [ParamDictionary] IDictionary<string, object> kwArgs) {

            IEnumerator iter = PythonOps.GetEnumerator(context, iterable);
            PythonList l = new PythonList(10);
            while (iter.MoveNext()) {
                l.AddNoLock(iter.Current);
            }
            l.sort(context, kwArgs);
            return l;
        }

        public static PythonType staticmethod => DynamicHelpers.GetPythonTypeFromType(typeof(staticmethod));

        public static object? sum(CodeContext/*!*/ context, object? sequence) {
            return sum(context, sequence, 0);
        }

        public static object? sum(CodeContext/*!*/ context, [NotNone] PythonList sequence) {
            return sum(context, sequence, 0);
        }

        public static object? sum(CodeContext/*!*/ context, [NotNone] PythonTuple sequence) {
            return sum(context, sequence, 0);
        }

        public static object? sum(CodeContext/*!*/ context, object? sequence, object? start) {
            IEnumerator i = PythonOps.GetEnumerator(context, sequence);

            ValidateSumStart(start);

            var sumState = new SumState(context.LanguageContext, start);
            while (i.MoveNext()) {
                SumOne(ref sumState, i.Current);
            }

            return sumState.CurrentValue;
        }

        public static object? sum(CodeContext/*!*/ context, [NotNone] PythonList sequence, object? start) {
            if (sequence.GetType() != typeof(PythonList)) return sum(context, (object)sequence, start);

            ValidateSumStart(start);

            var sumState = new SumState(context.LanguageContext, start);
            for (int i = 0; i < sequence._size; i++) {
                SumOne(ref sumState, sequence._data[i]);
            }

            return sumState.CurrentValue;
        }

        public static object? sum(CodeContext/*!*/ context, [NotNone] PythonTuple sequence, object? start) {
            if (sequence.GetType() != typeof(PythonTuple)) return sum(context, (object)sequence, start);

            ValidateSumStart(start);

            var sumState = new SumState(context.LanguageContext, start);
            var arr = sequence._data;
            for (int i = 0; i < arr.Length; i++) {
                SumOne(ref sumState, arr[i]);
            }

            return sumState.CurrentValue;
        }

        #region Optimized sum

        private static void ValidateSumStart(object? start) {
            if (start is string || start is Extensible<string>) {
                throw PythonOps.TypeError("sum() can't sum strings [use ''.join(seq) instead]");
            }
            if (start is Bytes) {
                throw PythonOps.TypeError("sum() can't sum bytes [use b''.join(seq) instead]");
            }
            if (start is ByteArray) {
                throw PythonOps.TypeError("sum() can't sum bytearray [use b''.join(seq) instead]");
            }
        }

        private static void SumOne(ref SumState state, object? current) {
            if (current != null) {
                if (state.CurType == SumVariantType.Int) {
                    if (current.GetType() == typeof(int)) {
                        try {
                            state.IntVal = checked(state.IntVal + ((int)current));
                        } catch (OverflowException) {
                            state.BigIntVal = (BigInteger)state.IntVal + (int)current;
                            state.CurType = SumVariantType.BigInt;
                        }
                    } else if (current.GetType() == typeof(double)) {
                        state.DoubleVal = state.IntVal + ((double)current);
                        state.CurType = SumVariantType.Double;
                    } else if (current.GetType() == typeof(BigInteger)) {
                        state.BigIntVal = (BigInteger)state.IntVal + (BigInteger)current;
                        state.CurType = SumVariantType.BigInt;
                    } else {
                        SumObject(ref state, state.IntVal, current);
                    }
                } else if (state.CurType == SumVariantType.Double) {
                    if (current.GetType() == typeof(double)) {
                        state.DoubleVal = state.DoubleVal + ((double)current);
                    } else if (current.GetType() == typeof(int)) {
                        state.DoubleVal = state.DoubleVal + ((int)current);
                    } else if (current.GetType() == typeof(BigInteger)) {
                        SumBigIntAndDouble(ref state, (BigInteger)current, state.DoubleVal);
                    } else {
                        SumObject(ref state, state.DoubleVal, current);
                    }
                } else if (state.CurType == SumVariantType.BigInt) {
                    if (current.GetType() == typeof(BigInteger)) {
                        state.BigIntVal = state.BigIntVal + ((BigInteger)current);
                    } else if (current.GetType() == typeof(int)) {
                        state.BigIntVal = state.BigIntVal + ((int)current);
                    } else if (current.GetType() == typeof(double)) {
                        SumBigIntAndDouble(ref state, state.BigIntVal, (double)current);
                    } else {
                        SumObject(ref state, state.BigIntVal, current);
                    }
                } else if (state.CurType == SumVariantType.Object) {
                    state.ObjectVal = state.AddSite.Target(state.AddSite, state.ObjectVal, current);
                }
            } else {
                SumObject(ref state, state.BigIntVal, current);
            }
        }

        private static readonly BigInteger MaxDouble = new BigInteger(double.MaxValue);
        private static readonly BigInteger MinDouble = new BigInteger(double.MinValue);

        private static void SumBigIntAndDouble(ref SumState state, BigInteger bigInt, double dbl) {
            if (bigInt <= MaxDouble && bigInt >= MinDouble) {
                state.DoubleVal = (double)bigInt + dbl;
                state.CurType = SumVariantType.Double;
            } else {
                // fallback to normal add to report error
                SumObject(ref state, dbl, bigInt);
            }
        }

        private static void SumObject(ref SumState state, object value, object? current) {
            state.ObjectVal = state.AddSite.Target(state.AddSite, value, current);
            state.CurType = SumVariantType.Object;
        }

        private enum SumVariantType {
            Double,
            Int,
            BigInt,
            Object
        }

        private struct SumState {
            public double DoubleVal;
            public int IntVal;
            public object? ObjectVal;
            public BigInteger BigIntVal;
            public SumVariantType CurType;
            public CallSite<Func<CallSite, object?, object?, object>> AddSite;

            public SumState(PythonContext context, object? start) {
                DoubleVal = 0;
                IntVal = 0;
                ObjectVal = start;
                BigIntVal = BigInteger.Zero;
                AddSite = context.EnsureAddSite();

                if (start != null) {
                    if (start.GetType() == typeof(int)) {
                        CurType = SumVariantType.Int;
                        IntVal = (int)start;
                    } else if (start.GetType() == typeof(double)) {
                        CurType = SumVariantType.Double;
                        DoubleVal = (double)start;
                    } else if (start.GetType() == typeof(BigInteger)) {
                        CurType = SumVariantType.BigInt;
                        BigIntVal = (BigInteger)start;
                    } else {
                        CurType = SumVariantType.Object;
                    }
                } else {
                    CurType = SumVariantType.Object;
                }
            }

            public object? CurrentValue {
                get {
                    switch (CurType) {
                        case SumVariantType.BigInt: return BigIntVal;
                        case SumVariantType.Double: return DoubleVal;
                        case SumVariantType.Int: return IntVal;
                        case SumVariantType.Object: return ObjectVal;
                        default: throw Assert.Unreachable;
                    }
                }
            }
        }

        #endregion

        public static PythonType super => TypeCache.Super;

        public static PythonType str => TypeCache.String;

        public static PythonType tuple => TypeCache.PythonTuple;

        public static PythonType type => TypeCache.PythonType;

        [Documentation("vars([object]) -> dictionary\n\nWithout arguments, equivalent to locals().\nWith an argument, equivalent to object.__dict__.")]
        public static object vars(CodeContext/*!*/ context) {
            return locals(context);
        }

        public static object? vars(CodeContext/*!*/ context, object? @object) {
            object? value;
            if (!PythonOps.TryGetBoundAttr(context, @object, "__dict__", out value)) {
                throw PythonOps.TypeError("vars() argument must have __dict__ attribute");
            }
            return value;
        }

        public static PythonType zip => DynamicHelpers.GetPythonTypeFromType(typeof(Zip));

        public static PythonType BaseException => TypeCache.BaseException;

        public static PythonType BaseExceptionGroup
            => PythonExceptions.BaseExceptionGroup;

        public static PythonType ExceptionGroup
            => PythonExceptions.ExceptionGroup;

        public static PythonType __lazy_import_type__ =>
            DynamicHelpers.GetPythonTypeFromType(typeof(LazyImport));
        public static PythonType frozendict => TypeCache.FrozenDict;
        public static PythonType sentinel => TypeCache.Sentinel;

        // OSError aliases
        public static PythonType EnvironmentError => PythonExceptions.OSError;
        public static PythonType IOError => PythonExceptions.OSError;
        public static PythonType WindowsError => PythonExceptions.OSError;

        /// <summary>
        /// Gets the appropriate LanguageContext to be used for code compiled with Python's compile, eval, execfile, etc...
        /// </summary>
        internal static PythonCompilerOptions GetRuntimeGeneratedCodeCompilerOptions(CodeContext/*!*/ context, bool inheritContext, CompileFlags cflags) {
            PythonCompilerOptions pco;
            if (inheritContext) {
                pco = new PythonCompilerOptions(context.ModuleContext.Features);
            } else {
                pco = DefaultContext.DefaultPythonContext.GetPythonCompilerOptions();
            }

            ModuleOptions langFeat = ModuleOptions.None;
            if ((cflags & CompileFlags.CO_FUTURE_DIVISION) != 0) {
                // Ignored since Python 3
            }
            if ((cflags & CompileFlags.CO_FUTURE_WITH_STATEMENT) != 0) {
                // Ignored since Python 2.7
            }
            if ((cflags & CompileFlags.CO_FUTURE_ABSOLUTE_IMPORT) != 0) {
                // Ignored since Python 3
            }
            if ((cflags & CompileFlags.CO_FUTURE_PRINT_FUNCTION) != 0) {
                // Ignored since Python 3
            }
            if ((cflags & CompileFlags.CO_FUTURE_UNICODE_LITERALS) != 0) {
                // Ignored since Python 3
            }
            if ((cflags & CompileFlags.CO_FUTURE_GENERATOR_STOP) != 0) {
                langFeat |= ModuleOptions.GeneratorStop;
            }
            if ((cflags & CompileFlags.CO_FUTURE_ANNOTATIONS) != 0) {
                langFeat |= ModuleOptions.FutureAnnotations;
            }
            pco.Module |= langFeat;

            // The options created this way never creates
            // optimized module (exec, compile)
            pco.Module &= ~(ModuleOptions.Optimized | ModuleOptions.Initialize);
            pco.Module |= ModuleOptions.Interpret | ModuleOptions.ExecOrEvalCode;
            pco.CompilationMode = CompilationMode.Lookup;
            return pco;
        }

        /// <summary> Returns true if we should inherit our callers context (true division, etc...), false otherwise </summary>
        private static bool GetCompilerInheritance(object? dontInherit) {
            return dontInherit == null || Converter.ConvertToInt32(dontInherit) == 0;
        }

        /// <summary> Returns the default compiler flags or the flags the user specified. </summary>
        private static CompileFlags GetCompilerFlags(int flags) {
            CompileFlags cflags = (CompileFlags)flags;
            CompileFlags astFlags = (CompileFlags)(
                _ast.PyCF_SOURCE_IS_UTF8
                | _ast.PyCF_IGNORE_COOKIE
                | _ast.PyCF_TYPE_COMMENTS
                | _ast.PyCF_ALLOW_TOP_LEVEL_AWAIT
                | _ast.PyCF_ALLOW_INCOMPLETE_INPUT);
            if ((cflags & ~(CompileFlags.CO_NESTED | CompileFlags.CO_GENERATOR_ALLOWED | CompileFlags.CO_FUTURE_DIVISION | CompileFlags.CO_DONT_IMPLY_DEDENT |
                CompileFlags.CO_FUTURE_ABSOLUTE_IMPORT | CompileFlags.CO_FUTURE_WITH_STATEMENT | CompileFlags.CO_FUTURE_PRINT_FUNCTION |
                CompileFlags.CO_FUTURE_UNICODE_LITERALS | CompileFlags.CO_FUTURE_BARRY_AS_BDFL | CompileFlags.CO_FUTURE_GENERATOR_STOP |
                CompileFlags.CO_FUTURE_ANNOTATIONS | astFlags)) != 0) {
                throw PythonOps.ValueError("unrecognized flags");
            }

            return cflags;
        }

        /// <summary>
        /// Gets a scope used for executing new code in optionally replacing the globals and locals dictionaries.
        /// </summary>
        private static CodeContext/*!*/ GetExecEvalScopeOptional(CodeContext/*!*/ context, PythonDictionary? globals, object? localsDict, bool copyModule) {
            Assert.NotNull(context);

            if (localsDict == null) localsDict = globals;
            if (globals == null) globals = Builtin.globals(context);
            if (localsDict == null) localsDict = locals(context);

            return GetExecEvalScope(context, globals, GetAttrLocals(context, localsDict), copyModule, true);
        }

        private static PythonDictionary GetGlobals(
            CodeContext context,
            object? globals) {
            if (globals is null) {
                return context.GlobalDict;
            }
            if (globals is PythonDictionary dictionary) {
                return dictionary;
            }
            if (PythonOps.IsMappingType(context, globals)) {
                return PythonDictionary.MakeDictFromIAC(context, globals);
            }
            throw PythonOps.TypeError(
                "globals must be a real dict; try eval(expr, {}, mapping, **kwargs)");
        }

        private static void PrepareGlobalsForCompilation(
            CodeContext context,
            object? globals) {
            if (globals is null) {
                return;
            }

            PythonDictionary dictionary = GetGlobals(context, globals);
            if (!dictionary.ContainsKey("__builtins__")) {
                GetExecEvalScope(
                    context,
                    dictionary,
                    null,
                    copyModule: false,
                    setBuiltinsToModule: false);
            }
        }

        internal static CodeContext/*!*/ GetExecEvalScope(CodeContext/*!*/ context, PythonDictionary/*!*/ globals,
            PythonDictionary? locals, bool copyModule, bool setBuiltinsToModule) {

            Assert.NotNull(context, globals);
            PythonContext python = context.LanguageContext;

            // TODO: Need to worry about propagating changes to MC out?
            var mc = new ModuleContext(PythonDictionary.FromIAC(context, globals), context.LanguageContext);
            CodeContext localContext;
            if (locals == null) {
                localContext = mc.GlobalContext;
            } else {
                localContext = new CodeContext(PythonDictionary.FromIAC(context, locals), mc);
            }

            if (!globals.ContainsKey("__builtins__")) {
                try {
                    if (setBuiltinsToModule) {
                        globals["__builtins__"] = python.SystemStateModules["builtins"];
                    } else {
                        globals["__builtins__"] = python.BuiltinModuleDict;
                    }
                } catch (Exception) when (
                    globals._storage is ObjectAttributesAdapter {
                        Backing: FrozenPythonDictionary
                    }) {
                    throw PythonOps.TypeError(
                        "cannot assign __builtins__ to frozendict globals");
                }
            }
            return localContext;
        }

        [SpecialName]
        public static void PerformModuleReload(PythonContext context, PythonDictionary dict) {
            dict["__debug__"] = ScriptingRuntimeHelpers.BooleanToObject(!context.PythonOptions.Optimize);
        }
    }
}
