// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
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
    [PythonType("TokenizerIter")]
    public sealed class TokenizerIter {
        private readonly PythonTuple[] _tokens;
        private int _position;

        private TokenizerIter(PythonTuple[] tokens) {
            _tokens = tokens;
        }

        public static TokenizerIter __new__(
            CodeContext context,
            [NotNone] PythonType cls,
            [NotNone] object readline) {
            return Create(context, cls, readline, false, "utf-8");
        }

        public static TokenizerIter __new__(
            CodeContext context,
            [NotNone] PythonType cls,
            [NotNone] object readline,
            [ParamDictionary] IDictionary<object, object> keywordArguments) {
            bool extraTokens =
                keywordArguments.TryGetValue("extra_tokens", out object? rawExtra)
                && PythonOps.IsTrue(rawExtra);
            string encoding =
                keywordArguments.TryGetValue("encoding", out object? rawEncoding)
                    && rawEncoding is string encodingName
                    ? encodingName
                    : "utf-8";
            return Create(context, cls, readline, extraTokens, encoding);
        }

        public TokenizerIter __iter__() => this;

        public object __next__() {
            if (_position >= _tokens.Length) {
                throw PythonOps.StopIteration();
            }
            return _tokens[_position++];
        }

        private static TokenizerIter Create(
            CodeContext context,
            PythonType cls,
            object readline,
            bool extraTokens,
            string encoding) {
            if (cls != PythonTokenize.TokenizerIter) {
                throw PythonOps.TypeError("TokenizerIter cannot be subclassed");
            }

            string source = ReadSource(context, readline, encoding);
            SourceUnit sourceUnit = context.LanguageContext.CreateSnippet(
                source,
                "<tokenize>",
                SourceCodeKind.Statements);
            Tokenizer tokenizer = new();
            tokenizer.Initialize(sourceUnit);

            string[] lines = SplitLines(source);
            List<PythonTuple> tokens = new();
            while (true) {
                CompilerToken token = tokenizer.GetNextToken();
                int tokenType = GetTokenType(token);
                if (!extraTokens && tokenType == 66) {
                    if (token.Kind == TokenKind.EndOfFile) {
                        break;
                    }
                    continue;
                }
                if (!extraTokens && tokenType == 65) {
                    continue;
                }

                IndexSpan span = tokenizer.TokenSpan;
                string image = span.Length > 0
                    && span.Start >= 0
                    && span.End <= source.Length
                    ? source.Substring(span.Start, span.Length)
                    : token.Image;
                SourceLocation start = tokenizer.IndexToLocation(span.Start);
                SourceLocation end = tokenizer.IndexToLocation(span.End);
                string line = start.Line > 0 && start.Line <= lines.Length
                    ? lines[start.Line - 1]
                    : string.Empty;
                tokens.Add(
                    PythonTuple.MakeTuple(
                        tokenType,
                        image,
                        PythonTuple.MakeTuple(start.Line, Math.Max(0, start.Column - 1)),
                        PythonTuple.MakeTuple(end.Line, Math.Max(0, end.Column - 1)),
                        line));

                if (token.Kind == TokenKind.EndOfFile) {
                    break;
                }
            }

            return new TokenizerIter(tokens.ToArray());
        }

        private static string ReadSource(
            CodeContext context,
            object readline,
            string encoding) {
            StringBuilder source = new();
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
                    string value => value,
                    Bytes bytes => Encoding.GetEncoding(encoding).GetString(bytes.ToArray()),
                    _ => throw PythonOps.TypeError("readline must return str or bytes")
                };
                if (text.Length == 0) {
                    break;
                }
                source.Append(text);
            }
            return source.ToString();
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

        private static int GetTokenType(CompilerToken token) {
            return token.Kind switch {
                TokenKind.EndOfFile => 0,
                TokenKind.Name => 1,
                TokenKind.Constant => token.Value == PythonOps.Ellipsis ? 52 : GetConstantTokenType(token),
                TokenKind.NewLine => 4,
                TokenKind.Indent => 5,
                TokenKind.Dedent => 6,
                TokenKind.Comment => 65,
                TokenKind.NLToken => 66,
                TokenKind.Error => 67,
                TokenKind.LeftParenthesis => 7,
                TokenKind.RightParenthesis => 8,
                TokenKind.LeftBracket => 9,
                TokenKind.RightBracket => 10,
                TokenKind.Colon => 11,
                TokenKind.Comma => 12,
                TokenKind.Semicolon => 13,
                TokenKind.Add => 14,
                TokenKind.Subtract => 15,
                TokenKind.Multiply => 16,
                TokenKind.TrueDivide => 17,
                TokenKind.BitwiseOr => 18,
                TokenKind.BitwiseAnd => 19,
                TokenKind.LessThan => 20,
                TokenKind.GreaterThan => 21,
                TokenKind.Assign => 22,
                TokenKind.Dot => 23,
                TokenKind.Mod => 24,
                TokenKind.LeftBrace => 25,
                TokenKind.RightBrace => 26,
                TokenKind.Equals => 27,
                TokenKind.NotEquals => 28,
                TokenKind.LessThanOrEqual => 29,
                TokenKind.GreaterThanOrEqual => 30,
                TokenKind.Twiddle => 31,
                TokenKind.ExclusiveOr => 32,
                TokenKind.LeftShift => 33,
                TokenKind.RightShift => 34,
                TokenKind.Power => 35,
                TokenKind.AddEqual => 36,
                TokenKind.SubtractEqual => 37,
                TokenKind.MultiplyEqual => 38,
                TokenKind.TrueDivideEqual => 39,
                TokenKind.ModEqual => 40,
                TokenKind.BitwiseAndEqual => 41,
                TokenKind.BitwiseOrEqual => 42,
                TokenKind.ExclusiveOrEqual => 43,
                TokenKind.LeftShiftEqual => 44,
                TokenKind.RightShiftEqual => 45,
                TokenKind.PowerEqual => 46,
                TokenKind.FloorDivide => 47,
                TokenKind.FloorDivideEqual => 48,
                TokenKind.MatMult => 49,
                TokenKind.MatMultEqual => 50,
                TokenKind.RightArrow or TokenKind.ReturnAnnotation => 51,
                TokenKind.Walrus => 53,
                _ when token.Kind is >= TokenKind.FirstKeyword and <= TokenKind.LastKeyword => 1,
                _ => 55
            };
        }

        private static int GetConstantTokenType(CompilerToken token) {
            return token.Value switch {
                string or Bytes => 3,
                _ => 2
            };
        }
    }
}
