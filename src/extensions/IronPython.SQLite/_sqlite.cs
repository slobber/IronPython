// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.
//
// Copyright (c) Jeff Hardy 2010-2012.
//

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Community.CsharpSqlite;
using IronPython.Modules;
using IronPython.Runtime;
using IronPython.Runtime.Operations;
using IronPython.Runtime.Types;
using Microsoft.Scripting;
using Microsoft.Scripting.Runtime;
using Microsoft.Scripting.Utils;

[assembly: PythonModule("_sqlite3", typeof(IronPython.SQLite.PythonSQLite))]

namespace IronPython.SQLite
{
    public static partial class PythonSQLite
    {
        public static readonly string version = typeof(PythonSQLite).Assembly.GetName().Version.ToString(3);
        public static readonly string sqlite_version = Sqlite3.sqlite3_version.Replace("(C#)", "");
        public const int threadsafety = 3;
        public static bool callback_tracebacks;

        public static void set_callback_tracebacks(bool enable)
        {
            callback_tracebacks = enable;
        }

        public static void enable_callback_tracebacks(bool enable)
        {
            callback_tracebacks = enable;
        }

        public const int LEGACY_TRANSACTION_CONTROL = Connection.LEGACY_TRANSACTION_CONTROL;

        public const int SQLITE_DBCONFIG_ENABLE_FKEY =
            Sqlite3.SQLITE_DBCONFIG_ENABLE_FKEY;
        public const int SQLITE_DBCONFIG_ENABLE_TRIGGER =
            Sqlite3.SQLITE_DBCONFIG_ENABLE_TRIGGER;

        public const int SQLITE_LIMIT_LENGTH = 0;
        public const int SQLITE_LIMIT_SQL_LENGTH = 1;
        public const int SQLITE_LIMIT_COLUMN = 2;
        public const int SQLITE_LIMIT_EXPR_DEPTH = 3;
        public const int SQLITE_LIMIT_COMPOUND_SELECT = 4;
        public const int SQLITE_LIMIT_VDBE_OP = 5;
        public const int SQLITE_LIMIT_FUNCTION_ARG = 6;
        public const int SQLITE_LIMIT_ATTACHED = 7;
        public const int SQLITE_LIMIT_LIKE_PATTERN_LENGTH = 8;
        public const int SQLITE_LIMIT_VARIABLE_NUMBER = 9;
        public const int SQLITE_LIMIT_TRIGGER_DEPTH = 10;
        public const int SQLITE_LIMIT_WORKER_THREADS = 11;

        public static PythonDictionary converters = new PythonDictionary();
        public static PythonDictionary adapters = new PythonDictionary();
        internal static readonly Dictionary<int, string> SQLiteErrorNames = new();
        public static readonly Type OptimizedUnicode = typeof(string);

        internal static Encoding Latin1 = Encoding.GetEncoding("iso-8859-1");

        internal static void ReportUnraisable(
            CodeContext context,
            Exception exception,
            object obj = null,
            string errMsg = null)
        {
            if (callback_tracebacks)
            {
                SysModule.ReportUnraisable(
                    context,
                    exception,
                    obj,
                    errMsg);
            }
        }

        [SpecialName]
        public static void PerformModuleReload(PythonContext context, PythonDictionary dict)
        {
            InitModuleExceptions(context, dict);
            AddSQLiteConstants(dict);
        }

        private static void AddSQLiteConstants(PythonDictionary dict)
        {
            Add("SQLITE_OK", 0);
            Add("SQLITE_ERROR", 1);
            Add("SQLITE_INTERNAL", 2);
            Add("SQLITE_PERM", 3);
            Add("SQLITE_ABORT", 4);
            Add("SQLITE_BUSY", 5);
            Add("SQLITE_LOCKED", 6);
            Add("SQLITE_NOMEM", 7);
            Add("SQLITE_READONLY", 8);
            Add("SQLITE_INTERRUPT", 9);
            Add("SQLITE_IOERR", 10);
            Add("SQLITE_CORRUPT", 11);
            Add("SQLITE_NOTFOUND", 12);
            Add("SQLITE_FULL", 13);
            Add("SQLITE_CANTOPEN", 14);
            Add("SQLITE_PROTOCOL", 15);
            Add("SQLITE_EMPTY", 16);
            Add("SQLITE_SCHEMA", 17);
            Add("SQLITE_TOOBIG", 18);
            Add("SQLITE_CONSTRAINT", 19);
            Add("SQLITE_MISMATCH", 20);
            Add("SQLITE_MISUSE", 21);
            Add("SQLITE_NOLFS", 22);
            Add("SQLITE_AUTH", 23);
            Add("SQLITE_FORMAT", 24);
            Add("SQLITE_RANGE", 25);
            Add("SQLITE_NOTADB", 26);
            Add("SQLITE_NOTICE", 27);
            Add("SQLITE_WARNING", 28);
            Add("SQLITE_ROW", 100);
            Add("SQLITE_DONE", 101);
            Add("SQLITE_RECURSIVE", 33);
            Add("SQLITE_CREATE_VTABLE", 29);
            Add("SQLITE_DROP_VTABLE", 30);
            Add("SQLITE_FUNCTION", 31);
            Add("SQLITE_SAVEPOINT", 32);
            Add("SQLITE_CANTOPEN_NOTEMPDIR", 270);
            Add("SQLITE_CANTOPEN_ISDIR", 526);
            Add("SQLITE_CANTOPEN_FULLPATH", 782);
            Add("SQLITE_CANTOPEN_CONVPATH", 1038);
            Add("SQLITE_CANTOPEN_DIRTYWAL", 1294);
            Add("SQLITE_CANTOPEN_SYMLINK", 1550);
            Add("SQLITE_CONSTRAINT_CHECK", 275);
            Add("SQLITE_CONSTRAINT_COMMITHOOK", 531);
            Add("SQLITE_CONSTRAINT_FOREIGNKEY", 787);
            Add("SQLITE_CONSTRAINT_FUNCTION", 1043);
            Add("SQLITE_CONSTRAINT_NOTNULL", 1299);
            Add("SQLITE_CONSTRAINT_PRIMARYKEY", 1555);
            Add("SQLITE_CONSTRAINT_TRIGGER", 1811);
            Add("SQLITE_CONSTRAINT_UNIQUE", 2067);
            Add("SQLITE_CONSTRAINT_VTAB", 2323);
            Add("SQLITE_CONSTRAINT_ROWID", 2579);
            Add("SQLITE_CONSTRAINT_PINNED", 2835);
            Add("SQLITE_ABORT_ROLLBACK", 516);
            Add("SQLITE_AUTH_USER", 23);
            Add("SQLITE_BUSY_RECOVERY", 261);
            Add("SQLITE_BUSY_SNAPSHOT", 517);
            Add("SQLITE_BUSY_TIMEOUT", 773);
            Add("SQLITE_CORRUPT_VTAB", 267);
            Add("SQLITE_CORRUPT_SEQUENCE", 523);
            Add("SQLITE_CORRUPT_INDEX", 779);
            Add("SQLITE_LOCKED_SHAREDCACHE", 262);
            Add("SQLITE_LOCKED_VTAB", 518);
            Add("SQLITE_NOTICE_RECOVER_ROLLBACK", 513);
            Add("SQLITE_NOTICE_RECOVER_WAL", 257);
            Add("SQLITE_OK_LOAD_PERMANENTLY", 256);
            Add("SQLITE_OK_SYMLINK", 512);
            Add("SQLITE_READONLY_RECOVERY", 264);
            Add("SQLITE_READONLY_CANTLOCK", 520);
            Add("SQLITE_READONLY_ROLLBACK", 776);
            Add("SQLITE_READONLY_DBMOVED", 1032);
            Add("SQLITE_READONLY_CANTINIT", 1288);
            Add("SQLITE_READONLY_DIRECTORY", 1544);
            Add("SQLITE_WARNING_AUTOINDEX", 284);
            Add("SQLITE_ERROR_MISSING_COLLSEQ", 257);
            Add("SQLITE_ERROR_RETRY", 513);
            Add("SQLITE_ERROR_SNAPSHOT", 769);

            string[] ioerrNames =
            {
                "READ", "SHORT_READ", "WRITE", "FSYNC", "DIR_FSYNC",
                "TRUNCATE", "FSTAT", "UNLOCK", "RDLOCK", "DELETE", "BLOCKED",
                "NOMEM", "ACCESS", "CHECKRESERVEDLOCK", "LOCK", "CLOSE",
                "DIR_CLOSE", "SHMLOCK", "SHMOPEN", "SHMMAP", "SHMSIZE",
                "SEEK", "DELETE_NOENT", "MMAP", "GETTEMPPATH", "CONVPATH",
                "VNODE", "AUTH", "BEGIN_ATOMIC", "COMMIT_ATOMIC",
                "ROLLBACK_ATOMIC", "DATA", "CORRUPTFS",
            };
            for (int index = 0; index < ioerrNames.Length; index++)
            {
                Add("SQLITE_IOERR_" + ioerrNames[index], 10 | ((index + 1) << 8));
            }

            void Add(string name, int value)
            {
                dict[name] = value;
                SQLiteErrorNames[value] = name;
            }
        }

        public static object connect(
            CodeContext context,
            [ParamDictionary] IDictionary<object, object> kwargs,
            params object[] positional)
        {
            if (positional.Length > 1)
            {
                throw PythonOps.TypeError(
                    "connect() takes at most 1 positional arguments");
            }

            bool hasDatabaseKeyword = kwargs is not null
                && kwargs.ContainsKey("database");
            if (positional.Length == 1 && hasDatabaseKeyword)
            {
                throw PythonOps.TypeError(
                    "connect() got multiple values for argument 'database'");
            }
            if (positional.Length == 0 && !hasDatabaseKeyword)
            {
                throw PythonOps.TypeError(
                    "connect() missing required argument: 'database'");
            }
            object database = positional.Length == 1
                ? positional[0]
                : kwargs["database"];

            double timeout = 5.0;
            int detectTypes = 0;
            object isolationLevel = "";
            bool checkSameThread = true;
            object factory = null;
            int cachedStatements = 128;
            bool uri = false;
            object autocommit = Connection.LEGACY_TRANSACTION_CONTROL;
            bool autocommitSpecified = false;
            var forwarded = new Dictionary<object, object>();

            if (kwargs is not null)
            {
                foreach (object keyObject in kwargs.Keys)
                {
                    string key = keyObject as string;
                    object value = kwargs[keyObject];
                    switch (key)
                    {
                        case "database":
                            continue;
                        case "timeout":
                            timeout = Convert.ToDouble(value);
                            break;
                        case "detect_types":
                            detectTypes = Convert.ToInt32(value);
                            break;
                        case "isolation_level":
                            isolationLevel = value;
                            break;
                        case "check_same_thread":
                            checkSameThread = PythonOps.IsTrue(value);
                            break;
                        case "factory":
                            factory = value;
                            break;
                        case "cached_statements":
                            cachedStatements = Convert.ToInt32(value);
                            break;
                        case "uri":
                            uri = PythonOps.IsTrue(value);
                            break;
                        case "autocommit":
                            autocommit = value;
                            autocommitSpecified = true;
                            break;
                        default:
                            throw PythonOps.TypeError(
                                "connect() got an unexpected keyword argument "
                                + "'{0}'",
                                key);
                    }
                    forwarded[keyObject] = value;
                }
            }

            if (factory is not null)
            {
                forwarded["factory"] = factory;
                object result = PythonCalls.CallWithKeywordArgs(
                    context,
                    factory,
                    new[] { database },
                    forwarded);
                if (result is not Connection createdConnection
                    || !createdConnection.IsInitialized)
                {
                    throw MakeProgrammingError(
                        "Base Connection.__init__ not called.");
                }
                return result;
            }

            string isolationLevelText;
            if (isolationLevel is null)
            {
                isolationLevelText = null;
            }
            else if (isolationLevel is string text)
            {
                isolationLevelText = text;
            }
            else
            {
                throw PythonOps.TypeError(
                    "isolation_level must be str or None");
            }
            if (autocommitSpecified && autocommit is null)
            {
                throw PythonOps.ValueError(
                    "autocommit must be True, False, or "
                    + "sqlite3.LEGACY_TRANSACTION_CONTROL");
            }

            var connection = new Connection();
            connection.__init__(
                database,
                timeout,
                detectTypes,
                isolationLevelText,
                checkSameThread,
                null,
                cachedStatements,
                uri,
                autocommit);
            return connection;
        }

        public static bool complete_statement([NotNone] string sql) {
            bool singleQuote = false;
            bool doubleQuote = false;
            bool bracket = false;
            bool backtick = false;
            bool lineComment = false;
            bool blockComment = false;
            bool terminated = false;

            for (int i = 0; i < sql.Length; i++) {
                char current = sql[i];
                char next = i + 1 < sql.Length ? sql[i + 1] : '\0';

                if (lineComment) {
                    if (current is '\n' or '\r') {
                        lineComment = false;
                    }
                    continue;
                }
                if (blockComment) {
                    if (current == '*' && next == '/') {
                        blockComment = false;
                        i++;
                    }
                    continue;
                }
                if (singleQuote) {
                    if (current == '\'' && next == '\'') {
                        i++;
                    } else if (current == '\'') {
                        singleQuote = false;
                    }
                    continue;
                }
                if (doubleQuote) {
                    if (current == '"' && next == '"') {
                        i++;
                    } else if (current == '"') {
                        doubleQuote = false;
                    }
                    continue;
                }
                if (bracket) {
                    bracket = current != ']';
                    continue;
                }
                if (backtick) {
                    backtick = current != '`';
                    continue;
                }

                if (current == '-' && next == '-') {
                    lineComment = true;
                    i++;
                } else if (current == '/' && next == '*') {
                    blockComment = true;
                    i++;
                } else if (current == '\'') {
                    singleQuote = true;
                } else if (current == '"') {
                    doubleQuote = true;
                } else if (current == '[') {
                    bracket = true;
                } else if (current == '`') {
                    backtick = true;
                } else if (current == ';') {
                    terminated = true;
                } else if (!char.IsWhiteSpace(current)) {
                    terminated = false;
                }
            }

            return terminated
                && !singleQuote
                && !doubleQuote
                && !bracket
                && !backtick
                && !blockComment;
        }

        public static object adapt(CodeContext context, object value)
            => adapt(
                context,
                value,
                DynamicHelpers.GetPythonTypeFromType(typeof(PrepareProtocol)));

        public static object adapt(
            CodeContext context,
            object value,
            object proto) {
            object adapted = Adapt(context, value, proto);
            if (adapted != null) {
                return adapted;
            }
            throw MakeProgrammingError(
                $"can't adapt type '{value.GetType().Name}'");
        }

        public static object adapt(
            CodeContext context,
            object value,
            object proto,
            object alternative) {
            return Adapt(context, value, proto) ?? alternative;
        }

        private static object Adapt(
            CodeContext context,
            object value,
            object proto) {
            if (proto is null) {
                return null;
            }

            PythonType valueType = GetAdapterType(context, value);
            object key = new PythonTuple(
                DefaultContext.Default,
                new[] { valueType, proto });
            if (adapters.TryGetValue(key, out object adapter)) {
                return PythonCalls.Call(context, adapter, value);
            }
            if (TryGetAdapter(valueType, out adapter)) {
                return PythonCalls.Call(context, adapter, value);
            }
            if (adapters.TryGetValue(valueType, out adapter)) {
                return PythonCalls.Call(context, adapter, value);
            }

            if (PythonOps.TryGetBoundAttr(
                    context,
                    value,
                    "__conform__",
                    out object conform)) {
                return PythonCalls.Call(context, conform, proto);
            }

            if (PythonOps.TryGetBoundAttr(
                    context,
                    proto,
                    "__adapt__",
                    out object adaptMethod)) {
                return PythonCalls.Call(context, adaptMethod, value);
            }

            return null;
        }

        internal static PythonType GetAdapterType(
            CodeContext context,
            object value) {
            string builtinName = value switch {
                bool => "bool",
                int => "int",
                System.Numerics.BigInteger => "int",
                double => "float",
                string => "str",
                Bytes => "bytes",
                _ => null
            };
            if (builtinName is not null) {
                object builtins = Importer.ImportModule(
                    context,
                    null,
                    "builtins",
                    false,
                    0);
                if (PythonOps.TryGetBoundAttr(
                        context,
                        builtins,
                        builtinName,
                        out object type)
                    && type is PythonType pythonType) {
                    return pythonType;
                }
            }
            return DynamicHelpers.GetPythonType(value);
        }

        [Documentation(@"register_adapter(type, callable)

Registers an adapter with pysqlite's adapter registry. Non-standard.")]
        public static void register_adapter(CodeContext context, PythonType type, object adapter)
        {
            object proto = DynamicHelpers.GetPythonTypeFromType(typeof(PrepareProtocol));
            object key = new PythonTuple(DefaultContext.Default, new object[] { type, proto });
            adapters[key] = adapter;
        }

        internal static bool TryGetAdapter(
            PythonType type,
            out object adapter)
        {
            foreach (var pair in adapters)
            {
                if (pair.Key is PythonType adapterType
                    && (ReferenceEquals(adapterType, type)
                        || adapterType.Equals(type)))
                {
                    adapter = pair.Value;
                    return true;
                }
            }
            adapter = null;
            return false;
        }

        [Documentation(@"register_converter(typename, callable)

Registers a converter with pysqlite. Non-standard.")]
        public static void register_converter(CodeContext context, string type, object converter)
        {
            converters[type.ToUpperInvariant()] = converter;
        }

        public class PrepareProtocol { }
    }
}
