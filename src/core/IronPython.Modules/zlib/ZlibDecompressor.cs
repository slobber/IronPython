// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;

using IronPython.Runtime;
using IronPython.Runtime.Operations;
using Microsoft.Scripting.Runtime;

namespace IronPython.Zlib {
    [PythonType]
    public sealed class _ZlibDecompressor {
        private Decompress _decompressor;
        private Bytes _pending = Bytes.Empty;
        private Bytes _queuedInput = Bytes.Empty;

        public _ZlibDecompressor(
            CodeContext context,
            int wbits = ZlibModule.MAX_WBITS,
            Bytes? zdict = null) {
            _decompressor = new Decompress(context, wbits);
            _pending = Bytes.Empty;
            _queuedInput = Bytes.Empty;
        }

        public void __init__(
            CodeContext context,
            int wbits = ZlibModule.MAX_WBITS,
            Bytes? zdict = null) {
            _decompressor = new Decompress(context, wbits);
            _pending = Bytes.Empty;
            _queuedInput = Bytes.Empty;
        }

        public Bytes decompress(
            [NotNone] IBufferProtocol data,
            object? max_length = null) {
            if (eof) {
                throw PythonOps.EofError(
                    "Already at end of stream");
            }

            Bytes input;
            using (var buffer = data.GetBuffer()) {
                input = Bytes.Make(buffer.AsReadOnlySpan().ToArray());
            }
            if (input.Count > 0) {
                _queuedInput = Bytes.Concat(
                    new[] { _queuedInput, input },
                    _queuedInput.Count + input.Count);
            }

            if (_pending.Count == 0 && _queuedInput.Count > 0) {
                Bytes queued = _queuedInput;
                _queuedInput = Bytes.Empty;
                _pending = _decompressor.decompress(queued, 0);
            } else if (_pending.Count == 0
                && _queuedInput.Count == 0
                && input.Count == 0
                && !_decompressor.eof) {
                _pending = _decompressor.decompress(Bytes.Empty, 0);
            }

            if (max_length is null) {
                while (!_decompressor.eof) {
                    Bytes produced = _decompressor.decompress(
                        Bytes.Empty,
                        0);
                    if (produced.Count == 0) {
                        break;
                    }
                    _pending = Bytes.Concat(
                        new[] { _pending, produced },
                        _pending.Count + produced.Count);
                }
                Bytes result = _pending;
                _pending = Bytes.Empty;
                return result;
            }

            int limit = Converter.ConvertToInt32(max_length);
            if (limit < 0) {
                throw PythonOps.ValueError(
                    "max_length must be greater than or equal to zero");
            }
            if (limit == 0) {
                return Bytes.Empty;
            }
            int count = System.Math.Min(limit, _pending.Count);
            Bytes resultBytes = Bytes.Make(
                _pending.UnsafeByteArray.AsSpan(0, count).ToArray());
            _pending = count == _pending.Count
                ? Bytes.Empty
                : Bytes.Make(
                    _pending.UnsafeByteArray
                        .AsSpan(count, _pending.Count - count)
                        .ToArray());
            return resultBytes;
        }

        public bool eof
            => _decompressor.eof
                && _pending.Count == 0
                && _queuedInput.Count == 0;

        public bool needs_input
            => _pending.Count == 0
                && _queuedInput.Count == 0
                && _decompressor.needs_input;

        public Bytes unused_data => _decompressor.unused_data;

        public object __reduce__()
            => throw PythonOps.TypeError(
                "cannot pickle '_ZlibDecompressor' object");

        public object __reduce_ex__(int protocol)
            => throw PythonOps.TypeError(
                "cannot pickle '_ZlibDecompressor' object");
    }
}
