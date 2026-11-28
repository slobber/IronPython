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
    public class Compress {
        private const int Z_OK = ZlibModule.Z_OK;
        private const int Z_BUF_ERROR = ZlibModule.Z_BUF_ERROR;
        private const int Z_STREAM_END = ZlibModule.Z_STREAM_END;

        private const int Z_NO_FLUSH = ZlibModule.Z_NO_FLUSH;
        private const int Z_FINISH = ZlibModule.Z_FINISH;

        private readonly CodeContext _context;
        private readonly bool _gzip;
        private readonly int _level;

        private ZStream _zst;
        private bool _headerPending;
        private bool _finished;
        private uint _crc;
        private uint _size;

        internal Compress(
            CodeContext context,
            int level,
            int method,
            int wbits,
            int memlevel,
            int strategy,
            Bytes zdict = null) {
            _context = context;
            _level = level;

            if (method != ZlibModule.DEFLATED) {
                throw PythonOps.ValueError("Invalid initialization option");
            }

            if (wbits >= 16) {
                if (wbits > 16 + ZlibModule.MAX_WBITS) {
                    throw PythonOps.ValueError("Invalid initialization option");
                }
                _gzip = true;
                wbits = -(wbits - 16);
            }

            int windowBits = Math.Abs(wbits);
            if (windowBits < 9
                || windowBits > ZlibModule.MAX_WBITS
                || memlevel < 1
                || memlevel > 9
                || strategy < (int)CompressionStrategy.Z_DEFAULT_STRATEGY
                || strategy > (int)CompressionStrategy.Z_HUFFMAN_ONLY) {
                throw PythonOps.ValueError("Invalid initialization option");
            }

            if (level < ZlibModule.Z_DEFAULT_COMPRESSION
                || level > ZlibModule.Z_BEST_COMPRESSION) {
                throw ZlibModule.MakeError(
                    context,
                    "Error -2 while initializing compressor: invalid compression level");
            }

            _zst = new ZStream();
            int err = _zst.DeflateInit(
                level,
                wbits,
                memlevel,
                (CompressionStrategy)strategy);
            if (err != Z_OK) {
                throw ZlibModule.zlib_error(
                    context,
                    _zst,
                    err,
                    "while creating compression object");
            }

            if (zdict is not null) {
                err = _zst.deflateSetDictionary(
                    zdict.UnsafeByteArray,
                    zdict.Count);
                if (err != Z_OK) {
                    throw ZlibModule.zlib_error(
                        context,
                        _zst,
                        err,
                        "while setting the compression dictionary");
                }
            }

            _headerPending = _gzip;
        }

        [Documentation(@"compress(data) -- Return a bytes object containing compressed data.

After calling this function, some of the input data may still
be stored in internal buffers for later processing.
Call the flush() method to clear these buffers.")]
        public Bytes compress([NotNone] IBufferProtocol source) {
            if (_finished) {
                throw ZlibModule.MakeError(_context, "compressor is already finished");
            }

            using var buffer = source.GetBuffer();
            ReadOnlySpan<byte> input = buffer.AsReadOnlySpan();
            if (_gzip) {
                _crc = Checksum.UpdateCrc32(_crc, input);
                _size = unchecked(_size + (uint)input.Length);
            }

            Bytes body = CompressInput(
                buffer.AsUnsafeArray() ?? input.ToArray());
            return AddGzipHeader(body);
        }

        [Documentation(@"flush( [mode] ) -- Return a bytes object containing any remaining compressed data.

mode can be one of the constants Z_SYNC_FLUSH, Z_FULL_FLUSH, Z_FINISH; the
default value used when mode is not specified is Z_FINISH.
If mode == Z_FINISH, the compressor object can no longer be used after
calling the flush() method.  Otherwise, more data can still be compressed.")]
        public Bytes flush(int mode = Z_FINISH) {
            if (_finished) {
                throw ZlibModule.MakeError(_context, "compressor is already finished");
            }
            if (mode == Z_NO_FLUSH) {
                return AddGzipHeader(Bytes.Empty);
            }

            Bytes body = FlushInput(mode);
            if (mode == Z_FINISH) {
                _finished = true;
                if (_gzip) {
                    body += MakeGzipTrailer();
                }
            }
            return AddGzipHeader(body);
        }

        private Bytes CompressInput(byte[] input) {
            byte[] output = new byte[ZlibModule.DEFAULTALLOC];

            long startTotalOut = _zst.total_out;
            _zst.next_in = input;
            _zst.next_in_index = 0;
            _zst.avail_in = input.Length;
            _zst.next_out = output;
            _zst.next_out_index = 0;
            _zst.avail_out = output.Length;

            int err = _zst.deflate(Z_NO_FLUSH);
            while (err == Z_OK && _zst.avail_out == 0) {
                int previousLength = output.Length;
                Array.Resize(ref output, output.Length * 2);
                _zst.next_out = output;
                _zst.next_out_index = previousLength;
                _zst.avail_out = output.Length - previousLength;
                err = _zst.deflate(Z_NO_FLUSH);
            }

            if (err != Z_OK && err != Z_BUF_ERROR) {
                throw ZlibModule.zlib_error(_context, _zst, err, "while compressing");
            }

            return GetBytes(output, (int)(_zst.total_out - startTotalOut));
        }

        private Bytes FlushInput(int mode) {
            byte[] output = new byte[ZlibModule.DEFAULTALLOC];

            long startTotalOut = _zst.total_out;
            _zst.avail_in = 0;
            _zst.next_out = output;
            _zst.next_out_index = 0;
            _zst.avail_out = output.Length;

            int err = _zst.deflate((FlushStrategy)mode);
            while ((err == Z_OK || err == Z_BUF_ERROR)
                && _zst.avail_out == 0) {
                int previousLength = output.Length;
                Array.Resize(ref output, output.Length * 2);
                _zst.next_out = output;
                _zst.next_out_index = previousLength;
                _zst.avail_out = output.Length - previousLength;
                err = _zst.deflate((FlushStrategy)mode);
            }

            if (err == Z_STREAM_END && mode == Z_FINISH) {
                int endError = _zst.deflateEnd();
                if (endError != Z_OK) {
                    throw ZlibModule.zlib_error(
                        _context,
                        _zst,
                        endError,
                        "from deflateEnd()");
                }
            } else if (err != Z_OK && err != Z_BUF_ERROR) {
                throw ZlibModule.zlib_error(_context, _zst, err, "while flushing");
            }

            return GetBytes(output, (int)(_zst.total_out - startTotalOut));
        }

        private Bytes AddGzipHeader(Bytes body) {
            if (!_headerPending) {
                return body;
            }

            _headerPending = false;
            byte xfl = _level == ZlibModule.Z_BEST_SPEED ? (byte)4
                : _level == ZlibModule.Z_BEST_COMPRESSION ? (byte)2
                : (byte)0;
            byte[] header = {
                0x1f, 0x8b, 0x08, 0x00,
                0x00, 0x00, 0x00, 0x00,
                xfl, 0xff
            };
            return Bytes.Make(header) + body;
        }

        private Bytes MakeGzipTrailer() {
            byte[] trailer = {
                (byte)_crc,
                (byte)(_crc >> 8),
                (byte)(_crc >> 16),
                (byte)(_crc >> 24),
                (byte)_size,
                (byte)(_size >> 8),
                (byte)(_size >> 16),
                (byte)(_size >> 24)
            };
            return Bytes.Make(trailer);
        }

        private static Bytes GetBytes(byte[] bytes, int count) {
            var result = new byte[count];
            Array.Copy(bytes, result, count);
            return Bytes.Make(result);
        }
    }
}
