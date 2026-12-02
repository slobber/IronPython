// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.InteropServices;

using IronPython.Runtime.Operations;
using Microsoft.Scripting.Utils;

namespace IronPython.Runtime {
    internal static class TypecodeOps {
        // TODO: integrate with PythonStruct

        public const string ValidByteorder = "@=<>!";
        public const string ValidCodes = "xcbB?uhHiIlLqQnNfedsFDpPrR";

        public static bool TryDecomposeTypecode(string format, out char byteorder, out char code) {
            if (format == "Zf") {
                byteorder = '@';
                code = 'F';
                return true;
            }
            if (format == "Zd") {
                byteorder = '@';
                code = 'D';
                return true;
            }
            if (format.Length == 0 || format.Length > 2) {
                byteorder = code = default;
                return false;
            }

            if (format.Length == 1) {
                byteorder = '@';
                code = format[0];
            } else {
                byteorder = format[0];
                code = format[1];
            }
            // TODO: add validation of combinations
            return ValidByteorder.Contains(byteorder) && ValidCodes.Contains(code);
        }

        public static void DecomposeTypecode(string format, out char byteorder, out char code) {
            if (!TryDecomposeTypecode(format, out byteorder, out code)) {
                throw PythonOps.ValueError("invalid typecode");
            }
        }

        public static bool IsByteCode(char typecode)
            => typecode == 'B' || typecode == 'b' || typecode == 'c';

        public static bool IsFloatCode(char typecode)
            => typecode is 'e' or 'f' or 'd' or 'F' or 'D';

        public static bool IsCLong32Bit { get; }
            = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || IntPtr.Size == 4;

        public static int GetTypecodeWidth(char typecode) {
            switch (typecode) {
                case '?': // bool
                case 'c': // bytechar
                case 'b': // signed byte
                case 'B': // unsigned byte
                    return 1;
                case 'u': // unicode char
                case 'h': // signed short
                case 'H': // unsigned short
                case 'e': // half float
                    return 2;
                case 'w': // wide unicode char
                    return 4;
                case 'i': // signed int
                case 'I': // unsigned int
                case 'f': // float
                    return 4;
                case 'n': // signed index
                case 'N': // unsigned index
                    return IntPtr.Size;
                case 'l': // signed long
                case 'L': // unsigned long
                    return IsCLong32Bit ? 4 : 8;
                case 'q': // signed long long
                case 'Q': // unsigned long long
                case 'd': // double
                    return 8;
                case 'F': // complex64
                    return 8;
                case 'D': // complex128
                    return 16;
                case 's': // char pointer (C-style string)
                case 'p': // char pointer (Pascal-style string)
                case 'P': // void pointer
                case 'r': // .NET signed pointer
                case 'R': // .NET unsigned pointer
                    return UIntPtr.Size;
                default:
                    throw new InvalidOperationException();
            }
        }

        public static bool TryGetFromBytes(char typecode, ReadOnlySpan<byte> bytes, [NotNullWhen(true)]out object? result) {
            switch (typecode) {
                case '?':
                    result = bytes[0] != 0;
                    return true;
                case 'c':
                    result = Bytes.FromByte(bytes[0]);
                    return true;
                case 'b':
                    result = (sbyte)bytes[0];
                    return true;
                case 'B':
                    result = bytes[0];
                    return true;
                case 'h':
                    result = MemoryMarshal.Read<short>(bytes);
                    return true;
                case 'H':
                    result = MemoryMarshal.Read<ushort>(bytes);
                    return true;
                case 'i':
                    result = MemoryMarshal.Read<int>(bytes);
                    return true;
                case 'I':
                    result = MemoryMarshal.Read<uint>(bytes);
                    return true;
                case 'n':
                    result = IntPtr.Size == 4
                        ? MemoryMarshal.Read<int>(bytes)
                        : MemoryMarshal.Read<long>(bytes);
                    return true;
                case 'N':
                    result = IntPtr.Size == 4
                        ? MemoryMarshal.Read<uint>(bytes)
                        : MemoryMarshal.Read<ulong>(bytes);
                    return true;
                case 'l':
                    if (IsCLong32Bit) goto case 'i';
                    else goto case 'q';
                case 'L':
                    if (IsCLong32Bit) goto case 'I';
                    else goto case 'Q';
                case 'q':
                    result = MemoryMarshal.Read<long>(bytes);
                    return true;
                case 'Q':
                    result = MemoryMarshal.Read<ulong>(bytes);
                    return true;
                case 'f':
                    result = MemoryMarshal.Read<float>(bytes);
                    return true;
                case 'e':
                    result = (double)BitConverter.UInt16BitsToHalf(
                        MemoryMarshal.Read<ushort>(bytes));
                    return true;
                case 'd':
                    result = MemoryMarshal.Read<double>(bytes);
                    return true;
                case 'F':
                    result = new System.Numerics.Complex(
                        MemoryMarshal.Read<float>(bytes),
                        MemoryMarshal.Read<float>(bytes.Slice(sizeof(float))));
                    return true;
                case 'D':
                    result = new System.Numerics.Complex(
                        MemoryMarshal.Read<double>(bytes),
                        MemoryMarshal.Read<double>(bytes.Slice(sizeof(double))));
                    return true;
                case 'P':
                    if (UIntPtr.Size == 4) goto case 'I';
                    else goto case 'Q';
                case 'r':
                    result = MemoryMarshal.Read<IntPtr>(bytes);
                    return true;
                case 'R':
                    result = MemoryMarshal.Read<UIntPtr>(bytes);
                    return true;
                default:
                    result = null;
                    return false;
            }
        }

#pragma warning disable CS9191 // The 'ref' modifier for an argument corresponding to 'in' parameter is equivalent to 'in'. Consider using 'in' instead.
        public static bool TryGetBytes(char typecode, object obj, Span<byte> dest) {
            switch (typecode) {
                case '?':
                    var boolVal = PythonOps.IsTrue(obj);
                    return MemoryMarshal.TryWrite(dest, ref boolVal);
                case 'c':
                    var bytecharVal = (byte)((Bytes)obj)[0];
                    return MemoryMarshal.TryWrite(dest, ref bytecharVal);
                case 'b':
                    var sbyteVal = (byte)Convert.ToSByte(obj);
                    return MemoryMarshal.TryWrite(dest, ref sbyteVal);
                case 'B':
                    var byteVal = Convert.ToByte(obj);
                    return MemoryMarshal.TryWrite(dest, ref byteVal);
                case 'h':
                    var shortVal = Convert.ToInt16(obj);
                    return MemoryMarshal.TryWrite(dest, ref shortVal);
                case 'H':
                    var ushortVal = Convert.ToUInt16(obj);
                    return MemoryMarshal.TryWrite(dest, ref ushortVal);
                case 'i':
                    var intVal = Convert.ToInt32(obj);
                    return MemoryMarshal.TryWrite(dest, ref intVal);
                case 'I':
                    var uintVal = Convert.ToUInt32(obj);
                    return MemoryMarshal.TryWrite(dest, ref uintVal);
                case 'n':
                    if (IntPtr.Size == 4) {
                        var iptr32Val = Convert.ToInt32(obj);
                        return MemoryMarshal.TryWrite(dest, ref iptr32Val);
                    }
                    var iptr64Val = Convert.ToInt64(obj);
                    return MemoryMarshal.TryWrite(dest, ref iptr64Val);
                case 'N':
                    if (IntPtr.Size == 4) {
                        var uptr32Val = Convert.ToUInt32(obj);
                        return MemoryMarshal.TryWrite(dest, ref uptr32Val);
                    }
                    var uptr64Val = Convert.ToUInt64(obj);
                    return MemoryMarshal.TryWrite(dest, ref uptr64Val);
                case 'l':
                    if (IsCLong32Bit) goto case 'i';
                    else goto case 'q';
                case 'L':
                    if (IsCLong32Bit) goto case 'I';
                    else goto case 'Q';
                case 'q':
                    var longVal = Convert.ToInt64(obj);
                    return MemoryMarshal.TryWrite(dest, ref longVal);
                case 'Q':
                    var ulongVal = Convert.ToUInt64(obj);
                    return MemoryMarshal.TryWrite(dest, ref ulongVal);
                case 'f':
                    var singleVal = Convert.ToSingle(obj);
                    return MemoryMarshal.TryWrite(dest, ref singleVal);
                case 'e':
                    ushort halfBits = BitConverter.HalfToUInt16Bits(
                        (Half)Convert.ToDouble(obj));
                    return MemoryMarshal.TryWrite(dest, ref halfBits);
                case 'd':
                    var doubleVal = Convert.ToDouble(obj);
                    return MemoryMarshal.TryWrite(dest, ref doubleVal);
                case 'F':
                    var complex64 = (System.Numerics.Complex)obj;
                    float real32 = (float)complex64.Real;
                    float imag32 = (float)complex64.Imaginary;
                    return MemoryMarshal.TryWrite(dest, ref real32)
                        && MemoryMarshal.TryWrite(
                            dest.Slice(sizeof(float)),
                            ref imag32);
                case 'D':
                    var complex128 = (System.Numerics.Complex)obj;
                    double real64 = complex128.Real;
                    double imag64 = complex128.Imaginary;
                    return MemoryMarshal.TryWrite(dest, ref real64)
                        && MemoryMarshal.TryWrite(
                            dest.Slice(sizeof(double)),
                            ref imag64);
                case 'P':
                    var bi = (BigInteger)obj;
                    if (UIntPtr.Size == 4) {
                        if (bi < 0) {
                            bi += new BigInteger(UInt32.MaxValue) + 1;
                        }
                        var ptrVal = (uint)bi;
                        return MemoryMarshal.TryWrite(dest, ref ptrVal);
                    } else {
                        if (bi < 0) {
                            bi += new BigInteger(UInt64.MaxValue) + 1;
                        }
                        var ptrVal = (ulong)bi;
                        return MemoryMarshal.TryWrite(dest, ref ptrVal);
                    }
                case 'r':
                    var iptrVal = (IntPtr)obj;
                    return MemoryMarshal.TryWrite(dest, ref iptrVal);
                case 'R':
                    var uptrVal = (UIntPtr)obj;
                    return MemoryMarshal.TryWrite(dest, ref uptrVal);
                default:
                    return false;
            }
        }
#pragma warning restore CS9191 // The 'ref' modifier for an argument corresponding to 'in' parameter is equivalent to 'in'. Consider using 'in' instead.

        /// <summary>
        /// Checks if the given value does overflow a single element field with the
        /// width/sign of the field as specified by the given format.
        /// </summary>
        /// <param name="value">The value to be checked.</param>
        /// <param name="typecode">Valid struct-style single element typecode.</param>
        public static bool CausesOverflow(object value, char typecode) {
            ulong maxValue;
            long minValue;

            switch (typecode) {
                case '?': // bool
                    return false; // bool never causes overflow but is coerced to 0/1
                case 'b': // signed byte
                    minValue = sbyte.MinValue;
                    maxValue = (ulong)sbyte.MaxValue;
                    break;
                case 'B': // unsigned byte
                    minValue = byte.MinValue;
                    maxValue = byte.MaxValue;
                    break;
                case 'h': // signed short
                    minValue = short.MinValue;
                    maxValue = (ulong)short.MaxValue;
                    break;
                case 'H': // unsigned short
                    minValue = ushort.MinValue;
                    maxValue = ushort.MaxValue;
                    break;
                case 'i': // signed int
                    minValue = int.MinValue;
                    maxValue = int.MaxValue;
                    break;
                case 'I': // unsigned int
                    minValue = uint.MinValue;
                    maxValue = uint.MaxValue;
                    break;
                case 'n': // signed index
                    if (IntPtr.Size == 4) goto case 'i';
                    goto case 'q';
                case 'N': // unsigned index
                    if (IntPtr.Size == 4) goto case 'I';
                    goto case 'Q';
                case 'l': // signed long
                    if (IsCLong32Bit) goto case 'i';
                    else goto case 'q';
                case 'L': // unsigned long
                    if (IsCLong32Bit) goto case 'I';
                    goto case 'Q';
                case 'q': // signed long long
                    minValue = long.MinValue;
                    maxValue = long.MaxValue;
                    break;
                case 'Q': // unsigned long long
                    minValue = (long)ulong.MinValue;
                    maxValue = ulong.MaxValue;
                    break;
                case 'P': // pointer
                    minValue = UIntPtr.Size == 4 ? Int32.MinValue : Int64.MinValue;
                    maxValue = UIntPtr.Size == 4 ? UInt32.MaxValue : UInt64.MaxValue;
                    break;
                default:
                    return false; // All non-numeric types will not cause overflow.
            }
            switch (value) {
                case int i:
                    return i < minValue || (maxValue < int.MaxValue && i > (int)maxValue);
                case BigInteger bi:
                    return bi < minValue || bi > maxValue;
                default:
                    BigInteger convertedValue = Converter.ConvertToBigInteger(value);
                    return convertedValue < minValue || convertedValue > maxValue;
            }
        }
    }
}
