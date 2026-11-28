// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

using System;

namespace IronPython.Zlib {
    internal static class Checksum {
        private const uint Crc32Polynomial = 0xedb88320;
        private const uint Adler32Base = 65521;

        internal static uint UpdateCrc32(uint crc, ReadOnlySpan<byte> data) {
            crc = ~crc;
            foreach (byte value in data) {
                crc ^= value;
                for (int bit = 0; bit < 8; bit++) {
                    crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0 : Crc32Polynomial);
                }
            }
            return ~crc;
        }

        internal static uint CombineCrc32(uint first, uint second, ulong length) {
            uint[] result = CreateIdentityMatrix();
            uint[] power = CreateZeroByteMatrix();

            while (length != 0) {
                if ((length & 1) != 0) {
                    result = Multiply(power, result);
                }
                length >>= 1;
                if (length != 0) {
                    power = Multiply(power, power);
                }
            }

            return Apply(result, first) ^ second;
        }

        internal static uint CombineAdler32(uint first, uint second, ulong length) {
            uint remainder = (uint)(length % Adler32Base);
            uint sum1 = first & 0xffff;
            uint sum2 = unchecked(remainder * sum1) % Adler32Base;

            sum1 += (second & 0xffff) + Adler32Base - 1;
            sum2 += ((first >> 16) & 0xffff)
                + ((second >> 16) & 0xffff)
                + Adler32Base
                - remainder;

            if (sum1 >= Adler32Base) sum1 -= Adler32Base;
            if (sum1 >= Adler32Base) sum1 -= Adler32Base;
            if (sum2 >= (Adler32Base << 1)) sum2 -= Adler32Base << 1;
            if (sum2 >= Adler32Base) sum2 -= Adler32Base;

            return sum1 | (sum2 << 16);
        }

        private static uint[] CreateIdentityMatrix() {
            var matrix = new uint[32];
            for (int bit = 0; bit < matrix.Length; bit++) {
                matrix[bit] = 1u << bit;
            }
            return matrix;
        }

        private static uint[] CreateZeroByteMatrix() {
            ReadOnlySpan<byte> zero = stackalloc byte[1];
            uint offset = UpdateCrc32(0, zero);
            var matrix = new uint[32];
            for (int bit = 0; bit < matrix.Length; bit++) {
                matrix[bit] = UpdateCrc32(1u << bit, zero) ^ offset;
            }
            return matrix;
        }

        private static uint[] Multiply(uint[] left, uint[] right) {
            var result = new uint[32];
            for (int bit = 0; bit < result.Length; bit++) {
                result[bit] = Apply(left, right[bit]);
            }
            return result;
        }

        private static uint Apply(uint[] matrix, uint value) {
            uint result = 0;
            for (int bit = 0; value != 0; bit++, value >>= 1) {
                if ((value & 1) != 0) {
                    result ^= matrix[bit];
                }
            }
            return result;
        }
    }
}
