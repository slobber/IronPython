// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using System.Text.Json;

using IronPython.Runtime;
using IronPython.Runtime.Operations;
using IronPython.Runtime.Types;
using Microsoft.Scripting.Runtime;

[assembly: PythonModule("_json", typeof(IronPython.Modules.PythonJson))]

namespace IronPython.Modules {
    public static class PythonJson {
        private static readonly UTF8Encoding StrictUtf8 = new(false, true);

        // Only arrays and objects can succeed here, so None unambiguously asks
        // json.loads to retry its encoding detection and Python diagnostics.
        public static object? _loads_utf8([NotNone] Bytes input) {
            using var buffer = ((IBufferProtocol)input).GetBuffer();
            ReadOnlySpan<byte> data = buffer.AsReadOnlySpan();
            if (data.StartsWith("\uFEFF"u8)) data = data[3..];
            try {
                var reader = new Utf8JsonReader(data);
                if (reader.Read() && reader.TokenType is JsonTokenType.StartArray or JsonTokenType.StartObject
                    && ReadValue(ref reader, new PropertyNames(), out object? result)
                    && !reader.Read()) {
                    return result;
                }
            } catch (Exception error) when (error is JsonException or InvalidOperationException) {
                // The Python fallback distinguishes invalid bytes from invalid JSON.
            }
            return null;
        }

        public static object make_scanner(CodeContext context, [NotNone] object decoder) {
            object scanner = Importer.ImportModule(context, null, "json.scanner", true, 0);
            object fallback = PythonCalls.Call(context, PythonOps.GetBoundAttr(context, scanner, "py_make_scanner"), decoder)!;
            object? Option(string name) => PythonOps.GetBoundAttr(context, decoder, name);

            // Never replay a user hook if the fast path has to abandon a document.
            bool strict = PythonOps.IsTrue(Option("strict"));
            if (Option("object_hook") is not null || Option("object_pairs_hook") is not null
                || Option("array_hook") is not null || !strict
                || !ReferenceEquals(Option("parse_int"), TypeCache.BigInteger)
                || !ReferenceEquals(Option("parse_float"), TypeCache.Double)) {
                return fallback;
            }

            object Scan(object input, object index) {
                if (input is string text && index is int start && (uint)start < (uint)text.Length
                    && text[start] is '[' or '{' && TryRead(text, start, out object? value, out int end)) {
                    return PythonTuple.MakeTuple(value, end);
                }
                return PythonCalls.Call(context, fallback, input, index)!;
            }
            return (Func<object, object, object>)Scan;
        }

        private static bool TryRead(string text, int start, out object? value, out int end) {
            value = null;
            end = start;
            try {
                byte[] bytes = StrictUtf8.GetBytes(text, start, text.Length - start);
                var reader = new Utf8JsonReader(bytes);
                if (!reader.Read() || !ReadValue(ref reader, new PropertyNames(), out value)) return false;
                // raw_decode reports a string offset, not a byte offset.
                end = reader.BytesConsumed == bytes.Length ? text.Length
                    : start + StrictUtf8.GetCharCount(bytes, 0, (int)reader.BytesConsumed);
                return true;
            } catch (Exception error) when (error is JsonException or EncoderFallbackException or InvalidOperationException) {
                // Preserve Python's diagnostics, NaN/Infinity, lone surrogates and deep nesting.
                return false;
            }
        }

        // Repeated rows usually have the same columns. Compare their UTF-8
        // names in place, keeping the ordinary key memo for arbitrary layouts.
        private sealed class PropertyNames {
            private readonly HashSet<string> _names = new(StringComparer.Ordinal);
            private readonly (byte[] Utf8, string Key)[] _columns = new (byte[], string)[8];

            public string Read(ref Utf8JsonReader reader, int column) {
                if (column < _columns.Length && _columns[column].Utf8 is byte[] bytes
                    && reader.ValueTextEquals(bytes)) {
                    return _columns[column].Key;
                }
                string name = reader.GetString()!;
                if (_names.TryGetValue(name, out string? previous)) return previous;
                _names.Add(name);
                if (column < _columns.Length && _columns[column].Utf8 is null && name.Length <= 64) {
                    _columns[column] = (StrictUtf8.GetBytes(name), name);
                }
                return name;
            }
        }

        private static bool ReadValue(ref Utf8JsonReader reader, PropertyNames keys, out object? value) {
            value = null;
            switch (reader.TokenType) {
                case JsonTokenType.StartArray:
                    PythonList list = new();
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndArray) {
                        if (!ReadValue(ref reader, keys, out object? element)) return false;
                        list.append(element);
                    }
                    value = list;
                    return reader.TokenType == JsonTokenType.EndArray;
                case JsonTokenType.StartObject:
                    PythonDictionary dict = new();
                    int column = 0;
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndObject) {
                        string key = keys.Read(ref reader, column++);
                        if (!reader.Read() || !ReadValue(ref reader, keys, out object? member)) return false;
                        dict[key] = member;
                    }
                    value = dict;
                    return reader.TokenType == JsonTokenType.EndObject;
                case JsonTokenType.String:
                    value = reader.GetString();
                    return true;
                case JsonTokenType.Number:
                    if (reader.TryGetInt32(out int integer)) {
                        value = integer;
                        return true;
                    }
                    if (reader.TryGetInt64(out long wide)) {
                        value = new BigInteger(wide);
                        return true;
                    }
                    // Let Python enforce its integer digit limit and arbitrary precision.
                    if (reader.ValueSpan.IndexOfAny((byte)'.', (byte)'e', (byte)'E') < 0) return false;
                    value = reader.GetDouble();
                    return true;
                case JsonTokenType.True:
                case JsonTokenType.False:
                    value = reader.GetBoolean();
                    return true;
                case JsonTokenType.Null:
                    return true;
                default:
                    return false;
            }
        }

        public static object scanstring(CodeContext context, [NotNone] string s, int end, bool strict = true) {
            // A plain string can be returned without transcoding the rest of the document.
            for (int i = end; i >= 0 && i < s.Length; i++) {
                if (s[i] == '"') return PythonTuple.MakeTuple(s.Substring(end, i - end), i + 1);
                if (s[i] == '\\' || s[i] < ' ') break;
            }
            object module = Importer.ImportModule(context, null, "json.decoder", true, 0);
            return PythonCalls.Call(context, PythonOps.GetBoundAttr(context, module, "py_scanstring"), s, end, strict)!;
        }

        public static object make_encoder(CodeContext context, object? markers, [NotNone] object @default,
            [NotNone] object encoder, object? indent, [NotNone] string key_separator, [NotNone] string item_separator,
            bool sort_keys, bool skipkeys, bool allow_nan) {
            if (markers is not null and not PythonDictionary) {
                throw PythonOps.TypeError("make_encoder() argument 1 must be dict or None, not {0}", PythonOps.GetPythonTypeName(markers));
            }
            string FormatFloat(double number) {
                string repr = DoubleOps.__repr__(context, number);
                if (double.IsFinite(number)) return repr;
                if (!allow_nan) throw PythonOps.ValueError("Out of range float values are not JSON compliant: " + repr);
                return double.IsNaN(number) ? "NaN" : number < 0 ? "-Infinity" : "Infinity";
            }

            object Encode(object? input, int level) {
                if (level == 0 && indent is null && !sort_keys
                    && encoder is BuiltinFunction fn && fn.DeclaringType == typeof(PythonJson)
                    && fn.__name__ is nameof(encode_basestring_ascii) or nameof(encode_basestring)) {
                    StringBuilder output = new();
                    if (Write(input, output, fn.__name__ == nameof(encode_basestring_ascii), key_separator, item_separator, context, 0)) {
                        return PythonTuple.MakeTuple(output.ToString());
                    }
                }

                // No user methods were called during the trial, so fallback cannot duplicate effects.
                object module = Importer.ImportModule(context, null, "json.encoder", true, 0);
                object factory = PythonOps.GetBoundAttr(context, module, "_make_iterencode");
                object slow = PythonCalls.Call(context, factory, markers, @default, encoder, indent,
                    (Func<double, string>)FormatFloat, key_separator, item_separator, sort_keys, skipkeys, true)!;
                object chunks = PythonCalls.Call(context, slow, input, Math.Max(level, 0))!;
                return PythonTuple.MakeTuple(StringOps.join("", chunks));
            }
            return (Func<object?, int, object>)Encode;
        }

        private static bool Write(object? value, StringBuilder output, bool ascii, string key_separator,
            string item_separator, CodeContext context, int depth) {
            // Bounded recursion also routes cycles to Python's circular-reference diagnostics.
            if (depth >= 64) return false;
            switch (value) {
                case null: output.Append("null"); return true;
                case bool flag: output.Append(flag ? "true" : "false"); return true;
                case int n: output.Append(System.Globalization.CultureInfo.InvariantCulture, $"{n}"); return true;
                case BigInteger big when big >= long.MinValue && big <= long.MaxValue:
                    output.Append(System.Globalization.CultureInfo.InvariantCulture, $"{(long)big}");
                    return true;
                case double d when double.IsFinite(d): output.Append(DoubleOps.__repr__(context, d)); return true;
                case string s: AppendQuoted(output, s, ascii); return true;
                case PythonDictionary dict when dict.GetType() == typeof(PythonDictionary):
                    output.Append('{');
                    bool first = true;
                    foreach (var entry in dict) {
                        if (entry.Key is not string key) return false;
                        if (!first) output.Append(item_separator);
                        first = false;
                        AppendQuoted(output, key, ascii);
                        output.Append(key_separator);
                        if (!Write(entry.Value, output, ascii, key_separator, item_separator, context, depth + 1)) return false;
                    }
                    output.Append('}');
                    return true;
                case PythonList list when list.GetType() == typeof(PythonList):
                case PythonTuple tuple when tuple.GetType() == typeof(PythonTuple):
                    output.Append('[');
                    bool empty = true;
                    foreach (object? item in (System.Collections.IEnumerable)value) {
                        if (!empty) output.Append(item_separator);
                        empty = false;
                        if (!Write(item, output, ascii, key_separator, item_separator, context, depth + 1)) return false;
                    }
                    output.Append(']');
                    return true;
                default:
                    return false;
            }
        }

        // Python's escaping (including lowercase hex and lone surrogates) differs
        // from Utf8JsonWriter, so preserve its spelling even for the accelerated path.
        public static string encode_basestring([NotNone] string s) => Quote(s, false);
        public static string encode_basestring_ascii([NotNone] string s) => Quote(s, true);

        private static string Quote(string s, bool ascii) {
            int first = FindEscape(s, 0, ascii);
            if (first == s.Length) return "\"" + s + "\"";
            var output = new StringBuilder(s.Length + 2);
            AppendQuoted(output, s, ascii, first);
            return output.ToString();
        }

        private static int FindEscape(string s, int start, bool ascii) {
            for (int i = start; i < s.Length; i++) {
                char c = s[i];
                if (c < ' ' || c == '"' || c == '\\' || (ascii && c > '~')) return i;
            }
            return s.Length;
        }

        private static void AppendQuoted(StringBuilder output, string s, bool ascii, int? first = null) {
            const string Hex = "0123456789abcdef";
            output.Append('"');
            int start = 0;
            for (int i = first ?? FindEscape(s, 0, ascii); i < s.Length; i = FindEscape(s, start, ascii)) {
                output.Append(s, start, i - start).Append('\\');
                char c = s[i];
                switch (c) {
                    case '"': case '\\': output.Append(c); break;
                    case '\b': output.Append('b'); break;
                    case '\f': output.Append('f'); break;
                    case '\n': output.Append('n'); break;
                    case '\r': output.Append('r'); break;
                    case '\t': output.Append('t'); break;
                    default:
                        output.Append('u').Append(Hex[c >> 12]).Append(Hex[(c >> 8) & 15])
                            .Append(Hex[(c >> 4) & 15]).Append(Hex[c & 15]);
                        break;
                }
                start = i + 1;
            }
            output.Append(s, start, s.Length - start).Append('"');
        }
    }
}
