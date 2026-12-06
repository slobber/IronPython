// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using IronPython.Compiler;
using IronPython.Runtime;
using IronPython.Runtime.Exceptions;
using IronPython.Runtime.Operations;
using IronPython.Runtime.Types;

using Microsoft.Scripting;
using Microsoft.Scripting.Runtime;

using CompilerToken = IronPython.Compiler.Token;
using TokenKind = IronPython.Compiler.TokenKind;

namespace IronPython.Modules {
    public sealed partial class TokenizerIter {
        private static string ReadSource(
            CodeContext context,
            object readline,
            string encoding,
            bool requireBytes) {
            StringBuilder source = new();
            bool firstLine = true;
            while (true) {
                object? line;
                try {
                    line = PythonCalls.Call(context, readline);
                } catch (StopIterationException) {
                    break;
                }

                if (line is null) {
                    break;
                }
                string text = line switch {
                    string value when !requireBytes => value,
                    Bytes bytes when requireBytes =>
                        GetEncoding(encoding).GetString(bytes.ToArray()),
                    _ => throw PythonOps.TypeError("readline must return str or bytes")
                };
                if (firstLine && text.Length > 0 && text[0] == '\uFEFF') {
                    text = text.Substring(1);
                }
                firstLine = false;
                if (text.Length == 0) {
                    break;
                }
                source.Append(text);
            }
            return source.ToString();
        }

        private static Encoding GetEncoding(string name) {
            string normalized = name.Replace('_', '-').ToLowerInvariant();
            return normalized switch {
                "latin-1" or "latin1" or "iso-8859-1" =>
                    Encoding.Latin1,
                "utf-8" or "utf8" =>
                    new UTF8Encoding(false, true),
                "utf-16" or "utf16" =>
                    new UnicodeEncoding(false, true, true),
                "utf-16-le" or "utf16-le" =>
                    new UnicodeEncoding(false, false, true),
                "utf-16-be" or "utf16-be" =>
                    new UnicodeEncoding(true, false, true),
                _ => Encoding.GetEncoding(
                    normalized,
                    EncoderFallback.ExceptionFallback,
                    DecoderFallback.ExceptionFallback),
            };
        }

        private static string[] SplitLines(string source) {
            if (source.Length == 0) {
                return Array.Empty<string>();
            }

            List<string> lines = new();
            int start = 0;
            for (int i = 0; i < source.Length; i++) {
                if (source[i] is not ('\n' or '\r')) {
                    continue;
                }

                int end = i + 1;
                if (source[i] == '\r'
                    && end < source.Length
                    && source[end] == '\n') {
                    end++;
                }
                lines.Add(source.Substring(start, end - start));
                start = end;
                i = end - 1;
            }
            if (start < source.Length) {
                lines.Add(source.Substring(start));
            }
            return lines.ToArray();
        }

    }
}
