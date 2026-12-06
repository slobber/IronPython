// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.

using System;
using System.Numerics;
using Community.CsharpSqlite;
using IronPython.Runtime;
using IronPython.Runtime.Operations;
using IronPython.Runtime.Types;

namespace IronPython.SQLite
{
    public static partial class PythonSQLite
    {
        [PythonType]
        public sealed class Blob
        {
            private readonly Connection connection;
            private readonly bool readOnly;
            private Sqlite3.Blob blob;
            private long offset;

            public Blob()
            {
                throw PythonOps.TypeError(
                    "cannot create '_sqlite3.Blob' instances");
            }

            internal Blob(
                Connection connection,
                Sqlite3.Blob blob,
                bool readOnly)
            {
                this.connection = connection;
                this.blob = blob;
                this.readOnly = readOnly;
            }

            ~Blob()
            {
                CloseHandle();
            }

            public void close()
            {
                CheckOpen();
                CloseHandle();
            }

            public Blob __enter__()
            {
                CheckOpen();
                return this;
            }

            public bool __exit__(object excType, object excValue, object traceback)
            {
                CheckOpen();
                CloseHandle();
                return false;
            }

            public long tell()
            {
                CheckOpen();
                return offset;
            }

            public long seek(object offsetValue, int origin = 0)
            {
                CheckOpen();
                long requested = ToInt64(
                    offsetValue,
                    "seek offset results in overflow");
                long position;
                switch (origin)
                {
                    case 0:
                        position = requested;
                        break;
                    case 1:
                        try
                        {
                            position = checked(offset + requested);
                        }
                        catch (OverflowException)
                        {
                            throw PythonOps.OverflowError(
                                "seek offset results in overflow");
                        }
                        break;
                    case 2:
                        try
                        {
                            position = checked(
                                (long)GetLength() + requested);
                        }
                        catch (OverflowException)
                        {
                            throw PythonOps.OverflowError(
                                "seek offset results in overflow");
                        }
                        break;
                    default:
                        throw PythonOps.ValueError(
                            "'origin' should be os.SEEK_SET, os.SEEK_CUR, "
                            + "or os.SEEK_END");
                }

                if (position < 0 || position > GetLength())
                {
                    throw PythonOps.ValueError(
                        "offset out of blob range");
                }
                offset = position;
                return offset;
            }

            public Bytes read(object sizeValue = null)
            {
                CheckOpen();
                int length = GetLength();
                long requested = sizeValue is null
                    ? length - offset
                    : ToInt64(sizeValue, "size does not fit into a C int");
                int count = requested < 0
                    ? length - (int)offset
                    : (int)Math.Min(requested, length - offset);
                byte[] result = ReadBytes((int)offset, count);
                offset += result.Length;
                return new Bytes(result);
            }

            public int write(object dataValue)
            {
                CheckOpen();
                if (readOnly)
                {
                    throw MakeOperationalError("readonly blob");
                }
                byte[] data = GetBufferBytes(dataValue);
                if (offset + data.LongLength > GetLength())
                {
                    throw PythonOps.ValueError(
                        "data longer than blob");
                }
                WriteBytes((int)offset, data);
                offset += data.Length;
                return data.Length;
            }

            public int __len__()
            {
                CheckOpen();
                return GetLength();
            }

            public object __getitem__(object key)
            {
                CheckOpen();
                if (key is Slice slice)
                {
                    return GetSlice(slice);
                }

                long index = ToBlobIndex(key);
                int length = GetLength();
                if (index < 0)
                {
                    index += length;
                }
                if (index < 0 || index >= length)
                {
                    throw PythonOps.IndexError("index out of range");
                }
                return (int)ReadBytes((int)index, 1)[0];
            }

            public void __setitem__(object key, object value)
            {
                CheckOpen();
                if (readOnly)
                {
                    throw MakeOperationalError("readonly blob");
                }

                if (key is Slice slice)
                {
                    SetSlice(slice, GetBufferBytes(value));
                    return;
                }

                long index = ToBlobIndex(key);
                int length = GetLength();
                if (index < 0)
                {
                    index += length;
                }
                if (index < 0 || index >= length)
                {
                    throw PythonOps.IndexError(
                        "Blob index out of range");
                }

                object indexedValue;
                try
                {
                    indexedValue = PythonOps.Index(value);
                }
                catch (Exception)
                {
                    throw PythonOps.TypeError(
                        "'{0}' object cannot be interpreted as an integer",
                        PythonType.Get__name__(
                            DynamicHelpers.GetPythonType(value)));
                }

                long byteValue;
                try
                {
                    byteValue = indexedValue is int integer
                        ? integer
                        : (long)(BigInteger)indexedValue;
                }
                catch (OverflowException)
                {
                    throw PythonOps.ValueError(
                        "byte must be in range(0, 256)");
                }
                if (byteValue < 0 || byteValue > 255)
                {
                    throw PythonOps.ValueError(
                        "byte must be in range(0, 256)");
                }
                WriteBytes((int)index, new[] { (byte)byteValue });
            }

            public object __delitem__(object key)
            {
                throw PythonOps.TypeError(
                    "Blob doesn't support item deletion");
            }

            public object __add__(object other)
            {
                throw PythonOps.TypeError(
                    "unsupported operand type(s) for +: 'Blob' and 'Blob'");
            }

            public object __mul__(object other)
            {
                throw PythonOps.TypeError(
                    "unsupported operand type(s) for *: 'Blob' and 'int'");
            }

            public bool __contains__(object item)
            {
                throw PythonOps.TypeError(
                    "argument of type 'Blob' is not iterable");
            }

            private Bytes GetSlice(Slice slice)
            {
                int length = GetLength();
                slice.indices(
                    length,
                    out BigInteger startValue,
                    out BigInteger stopValue,
                    out BigInteger stepValue);
                int start = (int)startValue;
                int stop = (int)stopValue;
                int step = (int)stepValue;
                int count = SliceCount(start, stop, step);
                if (count == 0)
                {
                    return new Bytes(Array.Empty<byte>());
                }
                if (step < 0)
                {
                    throw PythonOps.ValueError(
                        "negative step not supported");
                }
                if (step == 1)
                {
                    return new Bytes(ReadBytes(start, count));
                }

                byte[] result = new byte[count];
                for (int i = 0, index = start; i < count; i++, index += step)
                {
                    result[i] = ReadBytes(index, 1)[0];
                }
                return new Bytes(result);
            }

            private void SetSlice(Slice slice, byte[] data)
            {
                int length = GetLength();
                slice.indices(
                    length,
                    out BigInteger startValue,
                    out BigInteger stopValue,
                    out BigInteger stepValue);
                int start = (int)startValue;
                int stop = (int)stopValue;
                int step = (int)stepValue;
                int count = SliceCount(start, stop, step);
                if (count == 0)
                {
                    if (data.Length != 0)
                    {
                        throw PythonOps.IndexError("wrong size");
                    }
                    return;
                }
                if (step < 0)
                {
                    throw PythonOps.ValueError(
                        "negative step not supported");
                }
                if (count != data.Length)
                {
                    throw PythonOps.IndexError("wrong size");
                }
                if (step == 1)
                {
                    WriteBytes(start, data);
                    return;
                }

                for (int i = 0, index = start; i < count; i++, index += step)
                {
                    WriteBytes(index, new[] { data[i] });
                }
            }

            private static int SliceCount(int start, int stop, int step)
            {
                if (step > 0)
                {
                    return start >= stop
                        ? 0
                        : 1 + (stop - start - 1) / step;
                }
                return start <= stop
                    ? 0
                    : 1 + (start - stop - 1) / -step;
            }

            private int GetLength()
            {
                CheckOpen();
                return Sqlite3.sqlite3_blob_bytes(blob);
            }

            private byte[] ReadBytes(int start, int count)
            {
                if (count == 0)
                {
                    return Array.Empty<byte>();
                }
                byte[] result = new byte[count];
                int rc = Sqlite3.sqlite3_blob_read(
                    blob,
                    result,
                    start);
                if (rc != Sqlite3.SQLITE_OK)
                {
                    throw GetSqliteError(connection.db, null);
                }
                return result;
            }

            private void WriteBytes(int start, byte[] data)
            {
                if (data.Length == 0)
                {
                    return;
                }
                int rc = Sqlite3.sqlite3_blob_write(
                    blob,
                    data,
                    start);
                if (rc != Sqlite3.SQLITE_OK)
                {
                    throw GetSqliteError(connection.db, null);
                }
            }

            private void CheckOpen()
            {
                if (blob is null)
                {
                    throw MakeProgrammingError(
                        "Cannot operate on a closed blob");
                }
                connection.checkThread();
                connection.checkConnection();
            }

            private void CloseHandle()
            {
                if (blob is not null)
                {
                    Sqlite3.sqlite3_blob_close(blob);
                    blob = null;
                }
            }

            private static long ToBlobIndex(object value)
            {
                object index;
                try
                {
                    index = PythonOps.Index(value);
                }
                catch (Exception)
                {
                    throw PythonOps.TypeError(
                        "Blob indices must be integers");
                }
                if (index is int integer)
                {
                    return integer;
                }
                BigInteger big = (BigInteger)index;
                if (big < long.MinValue || big > long.MaxValue)
                {
                    throw PythonOps.IndexError(
                        "cannot fit 'int' into an index-sized integer");
                }
                return (long)big;
            }

            private static long ToInt64(object value, string overflowMessage)
            {
                object index;
                try
                {
                    index = PythonOps.Index(value);
                }
                catch (Exception)
                {
                    throw PythonOps.TypeError(
                        "'{0}' object cannot be interpreted as an integer",
                        PythonType.Get__name__(
                            DynamicHelpers.GetPythonType(value)));
                }
                if (index is int integer)
                {
                    return integer;
                }
                BigInteger big = (BigInteger)index;
                if (big < long.MinValue || big > long.MaxValue)
                {
                    throw PythonOps.OverflowError(overflowMessage);
                }
                return (long)big;
            }

            private static byte[] GetBufferBytes(object value)
            {
                if (value is not IBufferProtocol provider)
                {
                    throw PythonOps.TypeError(
                        "a bytes-like object is required");
                }
                using IPythonBuffer buffer = provider.GetBuffer();
                if (!buffer.IsCContiguous())
                {
                    throw PythonOps.BufferError(
                        "memoryview: underlying buffer is not contiguous");
                }
                return buffer.ToArray();
            }
        }
    }
}
