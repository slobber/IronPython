// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.
//
// Copyright 2008-2010 Jeff Hardy

using System;

using ComponentAce.Compression.Libs.ZLib;

using IronPython.Runtime;
using IronPython.Runtime.Operations;

using Microsoft.Scripting.Runtime;

namespace IronPython.Zlib {
    [PythonType]
    public class Decompress {
        private const int Z_OK = ZlibModule.Z_OK;
        private const int Z_STREAM_END = ZlibModule.Z_STREAM_END;
        private const int Z_NEED_DICT = ZlibModule.Z_NEED_DICT;
        private const int Z_BUF_ERROR = ZlibModule.Z_BUF_ERROR;

        private readonly CodeContext _context;
        private readonly Bytes _zdict;

        private ZStream _zst;
        private Bytes _pendingInput = Bytes.Empty;
        private bool _ended;

        internal Decompress(CodeContext context, int wbits, Bytes zdict = null) {
            _context = context;
            _zdict = zdict;
            _zst = new ZStream();

            int normalizedWbits = wbits == 0 ? ZlibModule.MAX_WBITS : wbits;
            int err = _zst.inflateInit(normalizedWbits);
            switch (err) {
                case ZlibModule.Z_OK:
                    break;

                case ZlibModule.Z_STREAM_ERROR:
                    throw PythonOps.ValueError("Invalid initialization option");

                default:
                    throw ZlibModule.zlib_error(
                        context,
                        _zst,
                        err,
                        "while creating decompression object");
            }

            if (zdict is not null && normalizedWbits < 0) {
                SetDictionary();
            }
        }

        public Bytes unused_data { get; private set; } = Bytes.Empty;
        public Bytes unconsumed_tail { get; private set; } = Bytes.Empty;
        public bool eof { get; private set; }

        [Documentation(@"decompress(data, max_length) -- Return a bytes object containing the decompressed
version of the data.

After calling this function, some of the input data may still be stored in
internal buffers for later processing.
Call the flush() method to clear these buffers.
If the max_length parameter is specified then the return value will be
no longer than max_length.  Unconsumed input data will be stored in
the unconsumed_tail attribute.")]
        public Bytes decompress(
            [NotNone] IBufferProtocol source,
            object max_length = null) {
            using var buffer = source.GetBuffer();
            byte[] input = buffer.AsUnsafeArray() ?? buffer.ToArray();

            if (eof) {
                unused_data += Bytes.Make(input);
                unconsumed_tail = Bytes.Empty;
                _pendingInput = Bytes.Empty;
                return Bytes.Empty;
            }

            int limit = max_length is null
                ? 0
                : ZlibModule.ToMaxLength(max_length);
            int outputLength = limit > 0
                ? Math.Min(ZlibModule.DEFAULTALLOC, Math.Max(limit, 1))
                : ZlibModule.DEFAULTALLOC;
            byte[] output = new byte[outputLength];

            _pendingInput = Bytes.Empty;
            unconsumed_tail = Bytes.Empty;
            _zst.next_in = input;
            _zst.next_in_index = 0;
            _zst.avail_in = input.Length;

            int written = 0;
            while (true) {
                long previousTotalIn = _zst.total_in;
                long previousTotalOut = _zst.total_out;
                _zst.next_out = output;
                _zst.next_out_index = written;
                _zst.avail_out = output.Length - written;

                int err = _zst.inflate(FlushStrategy.Z_SYNC_FLUSH);
                written = output.Length - _zst.avail_out;

                if (err == Z_NEED_DICT) {
                    if (_zdict is null) {
                        throw ZlibModule.zlib_error(
                            _context,
                            _zst,
                            err,
                            "while decompressing");
                    }
                    SetDictionary();
                    continue;
                }

                if (err == Z_STREAM_END) {
                    eof = true;
                    break;
                }

                if (err != Z_OK && err != Z_BUF_ERROR) {
                    throw ZlibModule.zlib_error(
                        _context,
                        _zst,
                        err,
                        "while decompressing");
                }

                if (limit > 0 && written >= limit) {
                    break;
                }

                bool madeProgress = previousTotalIn != _zst.total_in
                    || previousTotalOut != _zst.total_out;
                if (_zst.avail_out == 0) {
                    int previousLength = output.Length;
                    int nextLength = limit > 0
                        ? Math.Min(limit, output.Length * 2)
                        : output.Length * 2;
                    if (nextLength <= previousLength) {
                        break;
                    }
                    Array.Resize(ref output, nextLength);
                } else if (!madeProgress) {
                    break;
                }
            }

            Bytes remaining = RemainingInput();
            if (eof) {
                unused_data += remaining;
            } else {
                unconsumed_tail = remaining;
                _pendingInput = remaining;
            }

            return Bytes.Make(output.AsSpan(0, written).ToArray());
        }

        public bool needs_input
            => _pendingInput.Count == 0;

        [Documentation(@"flush( [length] ) -- Return a bytes object  containing any remaining
decompressed data. length, if given, is the initial size of the
output buffer.

The decompressor object can no longer be used after this call.")]
        public Bytes flush(object length = null) {
            if (_ended) {
                return Bytes.Empty;
            }
            if (eof) {
                EndStream();
                return Bytes.Empty;
            }

            int outputLength = length is null
                ? ZlibModule.DEFAULTALLOC
                : ZlibModule.ToPositiveBufferSize(length, "length");
            byte[] output = new byte[outputLength];
            byte[] input = _pendingInput.Count == 0
                ? Array.Empty<byte>()
                : _pendingInput.UnsafeByteArray;
            _pendingInput = Bytes.Empty;
            unconsumed_tail = Bytes.Empty;

            _zst.next_in = input;
            _zst.next_in_index = 0;
            _zst.avail_in = input.Length;

            int written = 0;
            while (true) {
                _zst.next_out = output;
                _zst.next_out_index = written;
                _zst.avail_out = output.Length - written;

                int err = _zst.inflate(FlushStrategy.Z_FINISH);
                written = output.Length - _zst.avail_out;

                if (err == Z_NEED_DICT) {
                    if (_zdict is null) {
                        throw ZlibModule.zlib_error(
                            _context,
                            _zst,
                            err,
                            "while finishing data decompression");
                    }
                    SetDictionary();
                    continue;
                }

                if (err == Z_STREAM_END) {
                    eof = true;
                    EndStream();
                    break;
                }

                if (err != Z_OK && err != Z_BUF_ERROR) {
                    throw ZlibModule.zlib_error(
                        _context,
                        _zst,
                        err,
                        "while finishing data decompression");
                }

                if (_zst.avail_in == 0 || _zst.avail_out > 0) {
                    break;
                }

                int previousLength = output.Length;
                Array.Resize(ref output, output.Length * 2);
                written = previousLength;
            }

            return Bytes.Make(output.AsSpan(0, written).ToArray());
        }

        private void SetDictionary() {
            int err = _zst.inflateSetDictionary(
                _zdict.UnsafeByteArray,
                _zdict.Count);
            if (err != Z_OK) {
                throw ZlibModule.zlib_error(
                    _context,
                    _zst,
                    err,
                    "while setting the decompression dictionary");
            }
        }

        private Bytes RemainingInput()
            => _zst.avail_in == 0
                ? Bytes.Empty
                : Bytes.Make(
                    _zst.next_in.AsSpan(
                        _zst.next_in_index,
                        _zst.avail_in).ToArray());

        private void EndStream() {
            if (_ended) {
                return;
            }

            int err = _zst.inflateEnd();
            if (err != Z_OK) {
                throw ZlibModule.zlib_error(
                    _context,
                    _zst,
                    err,
                    "from inflateEnd()");
            }
            _ended = true;
        }
    }
}
