// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.
//
// Copyright 2008-2010 Jeff Hardy
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;

using ComponentAce.Compression.Libs.ZLib;

using IronPython.Runtime;
using IronPython.Runtime.Exceptions;
using IronPython.Runtime.Operations;
using IronPython.Runtime.Types;

using Microsoft.Scripting.Runtime;
using Microsoft.Scripting.Utils;

[assembly: PythonModule("zlib", typeof(IronPython.Zlib.ZlibModule))]

namespace IronPython.Zlib {
    public static class ZlibModule {
        public const string __doc__ = @"The functions in this module allow compression and decompression using the
zlib library, which is based on GNU zip.

adler32(data[, value]) -- Compute an Adler-32 checksum.
compress(data[, level]) -- Compress data, with compression level 1-9.
compressobj([level]) -- Return a compressor object.
crc32(data[, value]) -- Compute a CRC-32 checksum.
decompress(data,[wbits],[bufsize]) -- Decompresses compressed data.
decompressobj([wbits]) -- Return a decompressor object.

'wbits' is window buffer size.
Compressor objects support compress() and flush() methods; decompressor
objects support decompress() and flush().";

        public const string ZLIB_VERSION = "1.2.3";     // just match the zlib version in Python 2.6
        public const string ZLIB_RUNTIME_VERSION = ZLIB_VERSION;

        internal const int Z_OK = (int)ZLibResultCode.Z_OK;
        internal const int Z_STREAM_END = (int)ZLibResultCode.Z_STREAM_END;
        internal const int Z_NEED_DICT = (int)ZLibResultCode.Z_NEED_DICT;
        internal const int Z_ERRNO = (int)ZLibResultCode.Z_ERRNO;
        internal const int Z_STREAM_ERROR = (int)ZLibResultCode.Z_STREAM_ERROR;
        internal const int Z_DATA_ERROR = (int)ZLibResultCode.Z_DATA_ERROR;
        internal const int Z_MEM_ERROR = (int)ZLibResultCode.Z_MEM_ERROR;
        internal const int Z_BUF_ERROR = (int)ZLibResultCode.Z_BUF_ERROR;
        internal const int Z_VERSION_ERROR = (int)ZLibResultCode.Z_VERSION_ERROR;

        public const int Z_NO_FLUSH = (int)FlushStrategy.Z_NO_FLUSH;
        public const int Z_SYNC_FLUSH = (int)FlushStrategy.Z_SYNC_FLUSH;
        public const int Z_FULL_FLUSH = (int)FlushStrategy.Z_FULL_FLUSH;
        public const int Z_FINISH = (int)FlushStrategy.Z_FINISH;

        public const int Z_BEST_SPEED = ZLibCompressionLevel.Z_BEST_SPEED;
        public const int Z_BEST_COMPRESSION = ZLibCompressionLevel.Z_BEST_COMPRESSION;
        public const int Z_DEFAULT_COMPRESSION = ZLibCompressionLevel.Z_DEFAULT_COMPRESSION;

        public const int Z_FILTERED = (int)CompressionStrategy.Z_FILTERED;
        public const int Z_HUFFMAN_ONLY = (int)CompressionStrategy.Z_HUFFMAN_ONLY;
        public const int Z_DEFAULT_STRATEGY = (int)CompressionStrategy.Z_DEFAULT_STRATEGY;

        public const int DEFLATED = 8;
        public const int DEF_MEM_LEVEL = 8;
        public const int MAX_WBITS = ZLibUtil.MAX_WBITS;

        internal const int DEFAULTALLOC = 16 * 1024;
        public const int DEF_BUF_SIZE = DEFAULTALLOC;

        [Documentation(@"adler32(data[, value]) -- Compute an Adler-32 checksum of data.

An optional starting value can be specified.  The returned checksum is an integer.")]
        public static object adler32([NotNone] IBufferProtocol data, long value = 1L) {
            using var buffer = data.GetBuffer();
            var res = (uint)Adler32.GetAdler32Checksum(value, buffer.AsUnsafeArray() ?? buffer.ToArray(), 0, buffer.NumBytes());
            if (res <= int.MaxValue) return (int)res;
            return (BigInteger)res;
        }

        [Documentation(@"crc32(data[, value]) -- Compute a CRC-32 checksum of data.

An optional starting value can be specified.  The returned checksum is an integer.")]
        public static object crc32([NotNone] IBufferProtocol data, uint value = 0)
            // TODO: [PythonIndex(overflow=mask)] uint value = 0
            => IronPython.Modules.PythonBinaryAscii.crc32(data, value);

        [Documentation(@"compress(data[, level]) -- Returns a bytes object containing compressed data.

Optional arg level is the compression level, in 1-9.")]
        public static Bytes compress(CodeContext context, [NotNone] IBufferProtocol data,
            int level = Z_DEFAULT_COMPRESSION,
            int wbits = MAX_WBITS) {
            if (wbits == 16 + MAX_WBITS) {
                var gzipCompressor = new Compress(
                    context,
                    level,
                    DEFLATED,
                    -MAX_WBITS,
                    DEF_MEM_LEVEL,
                    Z_DEFAULT_STRATEGY);
                using var inputBuffer = data.GetBuffer();
                Bytes body = gzipCompressor.compress(data) + gzipCompressor.flush();
                uint crc = Converter.ConvertToUInt32(crc32(data));
                uint size = unchecked((uint)inputBuffer.NumBytes());
                byte[] result = new byte[10 + body.Count + 8];
                byte[] header = {
                    0x1F, 0x8B, 0x08, 0x00,
                    0x00, 0x00, 0x00, 0x00,
                    level == Z_BEST_SPEED ? (byte)4
                        : level == Z_BEST_COMPRESSION ? (byte)2
                        : (byte)0,
                    0xFF
                };
                Array.Copy(header, result, header.Length);
                Array.Copy(body.UnsafeByteArray, 0, result, 10, body.Count);
                int offset = 10 + body.Count;
                result[offset++] = (byte)crc;
                result[offset++] = (byte)(crc >> 8);
                result[offset++] = (byte)(crc >> 16);
                result[offset++] = (byte)(crc >> 24);
                result[offset++] = (byte)size;
                result[offset++] = (byte)(size >> 8);
                result[offset++] = (byte)(size >> 16);
                result[offset] = (byte)(size >> 24);
                return Bytes.Make(result);
            }
            var compressor = new Compress(
                context,
                level,
                DEFLATED,
                wbits,
                DEF_MEM_LEVEL,
                Z_DEFAULT_STRATEGY);
            return compressor.compress(data) + compressor.flush();
        }

        public static PythonType _ZlibDecompressor
            => DynamicHelpers.GetPythonTypeFromType(
                typeof(IronPython.Zlib._ZlibDecompressor));

        [Documentation(@"compressobj([level]) -- Return a compressor object.

Optional arg level is the compression level, in 1-9.")]
        public static Compress compressobj(CodeContext context,
            int level = Z_DEFAULT_COMPRESSION,
            int method = DEFLATED,
            int wbits = MAX_WBITS,
            int memlevel = DEF_MEM_LEVEL,
            int strategy = Z_DEFAULT_STRATEGY) {
            return new Compress(context, level, method, wbits, memlevel, strategy);
        }

        [Documentation(@"decompress(data[, wbits[, bufsize]]) -- Returns a bytes object containing the uncompressed data.

Optional arg wbits is the window buffer size.  Optional arg bufsize is
the initial output buffer size.")]
        public static Bytes decompress(CodeContext context, [NotNone] IBufferProtocol data,
            int wbits = MAX_WBITS,
            int bufsize = DEFAULTALLOC) {
            using var buffer = data.GetBuffer();
            var bytes = Decompress(context, buffer.AsUnsafeArray() ?? buffer.ToArray(), wbits, bufsize);
            return Bytes.Make(bytes);
        }

        [Documentation(@"decompressobj([wbits]) -- Return a decompressor object.

Optional arg wbits is the window buffer size.")]
        public static Decompress decompressobj(CodeContext context, int wbits = MAX_WBITS) {
            return new Decompress(context, wbits);
        }

        private static readonly object _errorKey = new object();

        [SpecialName]
        public static void PerformModuleReload(PythonContext context, PythonDictionary dict) {
            dict["error"] = GetErrorType(context);
        }

        // zipimport raises zlib.error without importing zlib, so PerformModuleReload may not have run yet
        private static PythonType GetErrorType(PythonContext context)
            => context.GetOrCreateModuleState(_errorKey,
                () => PythonExceptions.CreateSubType(context, PythonExceptions.Exception, "error", "zlib", null, PythonType.DefaultMakeException));

        internal static Exception MakeError(CodeContext context, string message)
            => PythonOps.CreateThrowable(GetErrorType(context.LanguageContext), message);

        internal static Exception zlib_error(CodeContext context, ZStream zst, int err, string msg) {
            string zmsg = zst.msg;
            if (zmsg == null) {
                switch (err) {
                    case Z_BUF_ERROR:
                        zmsg = "incomplete or truncated stream";
                        break;
                    case Z_STREAM_ERROR:
                        zmsg = "inconsistent stream state";
                        break;
                    case Z_DATA_ERROR:
                        zmsg = "invalid input data";
                        break;
                }
            }

            if (zmsg == null)
                return MakeError(context, string.Format("Error {0} {1}", err, msg));
            else
                return MakeError(context, string.Format("Error {0} {1}: {2}", err, msg, zmsg));
        }

        [PythonHidden]
        internal static byte[] Decompress(CodeContext context, byte[] input, int wbits = MAX_WBITS, int bufsize = DEFAULTALLOC) {
            byte[] outputBuffer = new byte[bufsize];
            byte[] output = new byte[bufsize];
            int outputOffset = 0;

            ZStream zst = new ZStream();
            zst.next_in = input;
            zst.avail_in = input.Length;
            zst.next_out = outputBuffer;
            zst.avail_out = outputBuffer.Length;

            int err = zst.inflateInit(wbits);
            if (err != Z_OK) {
                zst.inflateEnd();
                throw zlib_error(context, zst, err, "while preparing to decompress data");
            }

            do {
                err = zst.inflate(FlushStrategy.Z_FINISH);
                if (err != Z_STREAM_END) {
                    if (err == Z_BUF_ERROR && zst.avail_out > 0) {
                        zst.inflateEnd();
                        throw zlib_error(context, zst, err, "while decompressing data");
                    } else if (err == Z_OK || (err == Z_BUF_ERROR && zst.avail_out == 0)) {
                        // copy to the output and reset the buffer
                        if (outputOffset + outputBuffer.Length > output.Length)
                            Array.Resize(ref output, output.Length * 2);

                        Array.Copy(outputBuffer, 0, output, outputOffset, outputBuffer.Length);
                        outputOffset += outputBuffer.Length;

                        zst.next_out = outputBuffer;
                        zst.avail_out = outputBuffer.Length;
                        zst.next_out_index = 0;
                    } else {
                        zst.inflateEnd();
                        throw zlib_error(context, zst, err, "while decompressing data");
                    }
                }

            } while (err != Z_STREAM_END);

            err = zst.inflateEnd();
            if (err != Z_OK) {
                throw zlib_error(context, zst, err, "while finishing data decompression");
            }

            if (outputOffset + outputBuffer.Length - zst.avail_out > output.Length)
                Array.Resize(ref output, output.Length * 2);

            Array.Copy(outputBuffer, 0, output, outputOffset, outputBuffer.Length - zst.avail_out);
            outputOffset += outputBuffer.Length - zst.avail_out;

            return output.Take(outputOffset).ToArray();
        }
    }
}
