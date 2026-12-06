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
    [PythonType("TokenizerIter")]
    public sealed partial class TokenizerIter : IEnumerable, IEnumerator {
        private const int MaximumBracketDepth = 200;

        private readonly PythonTuple[] _tokens;
        private readonly SyntaxErrorException? _error;
        private int _position;

        private TokenizerIter(
            PythonTuple[] tokens,
            SyntaxErrorException? error = null) {
            _tokens = tokens;
            _error = error;
        }

        public static TokenizerIter __new__(
            CodeContext context,
            [NotNone] PythonType cls,
            [NotNone] object readline) {
            return Create(
                context,
                cls,
                readline,
                false,
                "utf-8",
                requireBytes: false);
        }

        public static TokenizerIter __new__(
            CodeContext context,
            [NotNone] PythonType cls,
            [NotNone] object readline,
            [ParamDictionary] IDictionary<object, object> keywordArguments) {
            bool extraTokens =
                keywordArguments.TryGetValue("extra_tokens", out object? rawExtra)
                && PythonOps.IsTrue(rawExtra);
            bool hasEncoding =
                keywordArguments.TryGetValue("encoding", out object? rawEncoding);
            string encoding =
                hasEncoding && rawEncoding is string encodingName
                    ? encodingName
                    : "utf-8";
            return Create(
                context,
                cls,
                readline,
                extraTokens,
                encoding,
                hasEncoding);
        }

        public TokenizerIter __iter__() => this;

        public object __next__() {
            ThrowPendingError();
            if (_position >= _tokens.Length) {
                throw PythonOps.StopIteration();
            }
            return _tokens[_position++];
        }

        object IEnumerator.Current => _tokens[_position - 1];

        bool IEnumerator.MoveNext() {
            ThrowPendingError();
            if (_position >= _tokens.Length) {
                return false;
            }
            _position++;
            return true;
        }

        void IEnumerator.Reset() => throw new NotSupportedException();

        IEnumerator IEnumerable.GetEnumerator() => this;

        private void ThrowPendingError() {
            if (_error is not null) {
                throw _error;
            }
        }

        private static TokenizerIter Create(
            CodeContext context,
            PythonType cls,
            object readline,
            bool extraTokens,
            string encoding,
            bool requireBytes) {
            if (cls != PythonTokenize.TokenizerIter) {
                throw PythonOps.TypeError("TokenizerIter cannot be subclassed");
            }

            string source = ReadSource(
                context,
                readline,
                encoding,
                requireBytes);
            try {
                return CreateCore(
                    context,
                    source,
                    extraTokens);
            } catch (SyntaxErrorException error) {
                return new TokenizerIter(Array.Empty<PythonTuple>(), error);
            }
        }

        internal static int GetTokenType(CompilerToken token) {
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

        internal static int GetTokenType(
            CompilerToken token,
            bool extraTokens) {
            int type = GetTokenType(token);
            return extraTokens
                && (IsOperator(token.Kind)
                    || token.Value == PythonOps.Ellipsis)
                ? 55
                : type;
        }

        internal static bool IsOperator(TokenKind kind)
            => kind == TokenKind.Dot
                || kind is >= TokenKind.Add and <= TokenKind.Walrus;

        private static int GetConstantTokenType(CompilerToken token) {
            return token.Value switch {
                string or Bytes => 3,
                bool or null => 1,
                _ => 2
            };
        }
    }
}
