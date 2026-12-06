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
        private Bytes _storedInput = Bytes.Empty;

        public _ZlibDecompressor(
            CodeContext context,
            int wbits = ZlibModule.MAX_WBITS,
            Bytes? zdict = null) {
            _decompressor = new Decompress(context, wbits, zdict);
        }

        public void __init__(
            CodeContext context,
            int wbits = ZlibModule.MAX_WBITS,
            Bytes? zdict = null) {
            _decompressor = new Decompress(context, wbits, zdict);
            _storedInput = Bytes.Empty;
        }

        public Bytes decompress(
            [NotNone] IBufferProtocol source,
            object? max_length = null) {
            if (eof) {
                throw PythonOps.EofError("Already at end of stream");
            }

            Bytes queued = _storedInput;
            using (var buffer = source.GetBuffer()) {
                if (buffer.NumBytes() > 0) {
                    queued = Bytes.Concat(
                        new[] { queued, Bytes.Make(buffer.AsReadOnlySpan().ToArray()) },
                        queued.Count + buffer.NumBytes());
                }
            }
            if (_decompressor.unconsumed_tail.Count > 0) {
                queued = Bytes.Concat(
                    new[] { _decompressor.unconsumed_tail, queued },
                    _decompressor.unconsumed_tail.Count + queued.Count);
            }
            _storedInput = Bytes.Empty;

            if (max_length is null) {
                return _decompressor.decompress(queued);
            }

            int limit = ZlibModule.ToMaxLength(max_length);
            if (limit == 0) {
                _storedInput = queued;
                return Bytes.Empty;
            }
            return _decompressor.decompress(queued, limit);
        }

        public bool eof
            => _decompressor.eof
                && _decompressor.unconsumed_tail.Count == 0
                && _storedInput.Count == 0;

        public bool needs_input
            => _decompressor.unconsumed_tail.Count == 0
                && _storedInput.Count == 0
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
