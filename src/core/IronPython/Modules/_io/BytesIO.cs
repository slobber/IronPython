// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Dynamic;
using System.Linq.Expressions;
using System.Numerics;
using System.Runtime.InteropServices;

using IronPython.Runtime;
using IronPython.Runtime.Binding;
using IronPython.Runtime.Exceptions;
using IronPython.Runtime.Operations;
using IronPython.Runtime.Types;

using Microsoft.Scripting;
using Microsoft.Scripting.Runtime;

namespace IronPython.Modules {
    public static partial class PythonIOModule {
        /// <summary>
        /// BytesIO([initializer]) -> object
        ///
        /// Create a buffered I/O implementation using an in-memory bytes
        /// buffer, ready for reading and writing.
        /// </summary>
        [PythonType, DontMapIDisposableToContextManager]
        public class BytesIO : _BufferedIOBase, IEnumerator, IDisposable, IDynamicMetaObjectProvider {
            #region Fields and constructors

            private ArrayData<byte> _data;
            private long _pos;

            internal BytesIO(CodeContext/*!*/ context)
                : base(context) {
                _data = new ArrayData<byte>();
            }

            public BytesIO(CodeContext/*!*/ context, [ParamDictionary] IDictionary<object, object> kwArgs, [NotNone] params object[] args)
                : this(context) {
            }

            public void __init__(IBufferProtocol initial_bytes = null) {
                if (initial_bytes is null) {
                    _data?.Clear();
                } else {
                    _checkClosed();
                    _data.CheckBuffer();
                    // allocate exactly what is needed rather than growing the buffer
                    using var buffer = initial_bytes.GetBuffer();
                    _data = new ArrayData<byte>(buffer.AsReadOnlySpan());
                }
                _pos = 0;
            }

            #endregion

            #region Public API

            /// <summary>
            /// close() -> None.  Disable all I/O operations.
            /// </summary>
            public override void close(CodeContext/*!*/ context) {
                if (_data is not null) {
                    try {
                        _data.CheckBuffer();
                    } catch (BufferException) {
                        // Slices keep their exporter alive rather than relying on
                        // prompt refcount finalization. Give dead intermediate
                        // memoryviews a chance to release before rejecting close.
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                        _data.CheckBuffer();
                    }
                }
                _data = null;
            }

            /// <summary>
            /// True if the file is closed.
            /// </summary>
            public override bool closed {
                get {
                    return _data == null;
                }
            }

            /// <summary>
            /// getvalue() -> bytes.
            ///
            /// Retrieve the entire contents of the BytesIO object.
            /// </summary>
            public Bytes getvalue() {
                _checkClosed();

                if (_data.Count == 0) {
                    return Bytes.Empty;
                }

                return Bytes.Make(_data.ToArray(0, _data.Count));
            }

            public MemoryView getbuffer() {
                _checkClosed();
                return new MemoryView(new _BytesIOBuffer(_data));
            }

            [Documentation("isatty() -> False\n\n"
                + "Always returns False since BytesIO objects are not connected\n"
                + "to a TTY-like device."
                )]
            public override bool isatty(CodeContext/*!*/ context) {
                _checkClosed();

                return false;
            }

            [Documentation("read([size]) -> read at most size bytes, returned as a bytes object.\n\n"
                + "If the size argument is negative, read until EOF is reached.\n"
                + "Return an empty string at EOF."
                )]
            public override object read(CodeContext/*!*/ context, object size = null) {
                return ReadCore(context, GetInt(size, -1));
            }

            private Bytes ReadCore(CodeContext/*!*/ context, int sz) {
                _checkClosed();

                int len = _pos >= _data.Count ? 0 : _data.Count - (int)_pos;
                if (sz >= 0) {
                    len = Math.Min(len, sz);
                }
                if (len == 0) {
                    return Bytes.Empty;
                }

                byte[] arr = _data.ToArray((int)_pos, len);
                _pos += len;

                return Bytes.Make(arr);
            }

            [Documentation("read1(size) -> read at most size bytes, returned as a bytes object.\n\n"
                + "If the size argument is negative or omitted, read until EOF is reached.\n"
                + "Return an empty string at EOF."
                )]
            public override Bytes read1(CodeContext/*!*/ context, int size = -1) {
                return ReadCore(context, size);
            }

            public override bool readable(CodeContext/*!*/ context) {
                _checkClosed();
                return true;
            }

            [Documentation("readinto(array_or_bytearray) -> int.  Read up to len(b) bytes into b.\n\n"
                + "Returns number of bytes read (0 for EOF)."
                )]
            private BigInteger ReadIntoBuffer([NotNone] IBufferProtocol buffer) {
                using var pythonBuffer = buffer.GetBufferNoThrow(BufferFlags.Writable)
                    ?? throw PythonOps.TypeError("readinto() argument must be read-write bytes-like object, not {0}", PythonOps.GetPythonTypeName(buffer));

                _checkClosed();

                if (_pos >= _data.Count) return 0;
                var span = pythonBuffer.AsSpan();
                int position = (int)_pos;
                int len = Math.Min(_data.Count - position, span.Length);
                _data.Data.AsSpan(position, len).CopyTo(span);
                _pos += len;
                return len;
            }

            public override BigInteger readinto(CodeContext/*!*/ context, object buf) {
                var bufferProtocol = Converter.Convert<IBufferProtocol>(buf);
                return ReadIntoBuffer(bufferProtocol);
            }

            [Documentation("readline([size]) -> next line from the file, as bytes.\n\n"
                + "Retain newline.  A non-negative size argument limits the maximum\n"
                + "number of bytes to return (an incomplete line may be returned then).\n"
                + "Return an empty string at EOF."
                )]
            public override object readline(CodeContext/*!*/ context, int limit = -1) {
                return readline(limit);
            }

            private Bytes readline(int size = -1) {
                _checkClosed();
                if (_pos >= _data.Count || size == 0) {
                    return Bytes.Empty;
                }

                int position = (int)_pos;
                int count = _data.Count - position;
                if (size > 0 && size < count) {
                    count = size;
                }

                int idx = Array.IndexOf(_data.Data, (byte)'\n', position, count);
                int len = idx < 0 ? count : idx - position + 1;
                byte[] arr = _data.ToArray(position, len);
                _pos += len;

                return Bytes.Make(arr);
            }

            public Bytes readline(object size) {
                _checkClosed();
                if (size is null) {
                    return readline(-1);
                }
                if (Converter.TryConvertToIndex(size, out int index, throwOverflowError: true)) {
                    return readline(index);
                }

                throw PythonOps.TypeError("argument should be integer or None, not '{0}'", PythonOps.GetPythonTypeName(size));
            }

            [Documentation("readlines([size]) -> list of bytes objects, each a line from the file.\n\n"
                + "Call readline() repeatedly and return a list of the lines so read.\n"
                + "The optional size argument, if given, is an approximate bound on the\n"
                + "total number of bytes in the lines returned."
                )]
            public override PythonList readlines(object hint = null) {
                _checkClosed();
                int size = GetInt(hint, -1);

                PythonList lines = new PythonList();
                for (Bytes line = readline(-1); line.Count > 0; line = readline(-1)) {
                    lines.append(line);
                    if (size > 0) {
                        size -= line.Count;
                        if (size <= 0) {
                            break;
                        }
                    }
                }

                return lines;
            }

            private BigInteger seek(BigInteger pos, int whence) {
                _checkClosed();

                BigInteger newPosition;
                try {
                    newPosition = whence switch {
                        0 => pos,
                        1 => _pos + pos,
                        2 => _data.Count + pos,
                        _ => throw PythonOps.ValueError(
                            "invalid whence ({0}, should be 0, 1 or 2)",
                            whence),
                    };
                } catch (OverflowException) {
                    throw PythonOps.OverflowError("seek position is too large");
                }

                if (newPosition < 0) {
                    if (whence == 0) {
                        throw PythonOps.ValueError("negative seek value {0}", pos);
                    }
                    newPosition = BigInteger.Zero;
                }
                if (newPosition > long.MaxValue) {
                    throw PythonOps.OverflowError("seek position is too large");
                }

                _pos = (long)newPosition;
                return newPosition;
            }

            public BigInteger seek(double pos, [Optional] object whence) => throw PythonOps.TypeError("integer argument expected, got float");

            [Documentation("seek(pos, whence=0) -> int.  Change stream position.\n\n"
                + "Seek to byte offset pos relative to position indicated by whence:\n"
                + "     0  Start of stream (the default).  pos should be >= 0;\n"
                + "     1  Current position - pos may be negative;\n"
                + "     2  End of stream - pos usually negative.\n"
                + "Returns the new absolute position."
                )]
            public override BigInteger seek(CodeContext/*!*/ context, BigInteger pos, [Optional] object whence) {
                _checkClosed();

                switch (whence) {
                    case int v:
                        return seek(pos, v);
                    case BigInteger v:
                        return seek(pos, (int)v);
                    case Extensible<BigInteger> v:
                        return seek(pos, (int)v.Value);
                    case double _:
                    case Extensible<double> _:
                        throw PythonOps.TypeError("integer argument expected, got float");
                    default:
                        return seek(pos, GetInt(whence));
                }
            }

            public override bool seekable(CodeContext/*!*/ context) {
                _checkClosed();
                return true;
            }

            [Documentation("tell() -> current file position, an integer")]
            public override BigInteger tell(CodeContext/*!*/ context) {
                _checkClosed();

                return (BigInteger)_pos;
            }

            [Documentation("truncate([size]) -> int.  Truncate the file to at most size bytes.\n\n"
                + "Size defaults to the current file position, as returned by tell().\n"
                + "Returns the new size.  Imply an absolute seek to the position size."
                )]
            public BigInteger truncate() {
                if (_pos > int.MaxValue) {
                    throw PythonOps.MemoryError();
                }
                return truncate((int)_pos);
            }

            public BigInteger truncate(int size) {
                _checkClosed();
                if (size < 0) {
                    throw PythonOps.ValueError("negative size value {0}", size);
                }

                _data.CheckBuffer();
                if (size < _data.Count) {
                    _data.ResizeNoLock(size);
                    if (size < _data.Capacity / 2) {
                        // release memory on a major downsize, like CPython
                        _data.TrimExcess();
                    }
                }
                return (BigInteger)size;
            }

            public override BigInteger truncate(CodeContext/*!*/ context, object size = null) {
                if (size == null) {
                    return truncate();
                }

                int sizeInt;
                if (TryGetInt(size, out sizeInt)) {
                    return truncate(sizeInt);
                }

                _checkClosed();

                throw PythonOps.TypeError("integer argument expected, got '{0}'", PythonOps.GetPythonTypeName(size));
            }

            public override bool writable(CodeContext/*!*/ context) {
                _checkClosed();
                return true;
            }

            [Documentation("write(bytes) -> int.  Write bytes to file.\n\n"
                + "Return the number of bytes written."
                )]
            public override BigInteger write(CodeContext/*!*/ context, [NotNone] object bytes) {
                _checkClosed();
                if (bytes is IBufferProtocol bufferProtocol) return DoWrite(bufferProtocol);
                throw PythonOps.TypeError("a bytes-like object is required, not '{0}'", PythonOps.GetPythonTypeName(bytes));
            }

            // TODO: get rid of virtual? see https://github.com/IronLanguages/ironpython3/issues/1070
            public virtual BigInteger write(CodeContext/*!*/ context, [NotNone] IBufferProtocol bytes) {
                _checkClosed();
                return DoWrite(bytes);
            }

            [Documentation("writelines(sequence_of_strings) -> None.  Write strings to the file.\n\n"
                + "Note that newlines are not added.  The sequence can be any iterable\n"
                + "object producing strings. This is equivalent to calling write() for\n"
                + "each string."
                )]
            public void writelines([NotNone] IEnumerable lines) {
                _checkClosed();

                IEnumerator en = lines.GetEnumerator();
                while (en.MoveNext()) {
                    DoWrite(en.Current);
                }
            }

            #endregion

            #region Pickling

            public PythonTuple __getstate__(CodeContext context) {
                PythonDictionary state = DynamicHelpers.GetPythonType(this).IsSystemType
                    ? new PythonDictionary(__dict__)
                    : new PythonDictionary(UserTypeOps.GetDictionary((IPythonObject)this));
                return PythonTuple.MakeTuple(getvalue(), tell(context), state);
            }

            public void __setstate__(CodeContext context, PythonTuple tuple) {
                _checkClosed();

                if (tuple.__len__() != 3) {
                    throw PythonOps.TypeError("_io.BytesIO.__setstate__ argument should be 3-tuple, got tuple");
                }

                var initial_bytes = tuple[0] as IBufferProtocol;
                if (!(tuple[0] is IBufferProtocol)) {
                    throw PythonOps.TypeError($"'{PythonOps.GetPythonTypeName(tuple[0])}' does not support the buffer interface");
                }

                BigInteger position;
                if (!TryGetBigInt(tuple[1], out position)) {
                    throw PythonOps.TypeError($"second item of state must be an integer, not {PythonOps.GetPythonTypeName(tuple[1])}");
                }
                if (position < 0) {
                    throw PythonOps.ValueError("position value cannot be negative");
                }
                if (position > long.MaxValue) {
                    throw PythonOps.OverflowError("position value is too large");
                }

                var dict = tuple[2] as PythonDictionary;
                if (!(tuple[2] is PythonDictionary || tuple[2] is null)) {
                    throw PythonOps.TypeError($"third item of state should be a dict, got a {PythonOps.GetPythonTypeName(tuple[2])}");
                }

                __init__(initial_bytes);
                _pos = (long)position;

                if (dict is not null) {
                    foreach (KeyValuePair<object, object> item in dict) {
                        if (item.Key is string name) {
                            PythonOps.SetAttr(context, this, name, item.Value);
                        }
                    }
                }
            }

            #endregion

            #region IDisposable methods

            void IDisposable.Dispose() { }

            #endregion

            #region IEnumerator methods

            private object _current = null;

            object IEnumerator.Current {
                get {
                    _checkClosed();
                    return _current;
                }
            }

            bool IEnumerator.MoveNext() {
                Bytes line = readline(-1);
                if (line.Count == 0) {
                    return false;
                }
                _current = line;
                return true;
            }

            void IEnumerator.Reset() {
                seek(0, 0);
                _current = null;
            }

            #endregion

            #region IDynamicMetaObjectProvider Members

            DynamicMetaObject IDynamicMetaObjectProvider.GetMetaObject(Expression parameter) {
                return new MetaExpandable<BytesIO>(parameter, this);
            }

            #endregion

            #region Private implementation details

            private int DoWrite(IBufferProtocol bufferProtocol) {
                _data.CheckBuffer();

                using var buffer = bufferProtocol.GetBuffer();
                _checkClosed();
                _data.CheckBuffer();
                var bytes = buffer.AsReadOnlySpan();

                if (bytes.Length == 0) {
                    return 0;
                }

                if (_pos > int.MaxValue) {
                    throw PythonOps.MemoryError();
                }
                int position = (int)_pos;
                long end = (long)position + bytes.Length;
                if (end > int.MaxValue) throw PythonOps.MemoryError();
                if (end > _data.Count) {
                    // zero-fill the gap when writing past the end, the rest is overwritten below
                    if (position > _data.Count) {
                        _data.ResizeNoLock(position);
                    }
                    _data.ResizeNoLock((int)end, clear: false);
                }
                bytes.CopyTo(_data.Data.AsSpan(position));

                _pos += bytes.Length;
                return bytes.Length;
            }

            private int DoWrite(object bytes) {
                if (bytes is IBufferProtocol bufferProtocol) return DoWrite(bufferProtocol);
                return DoWrite(Converter.Convert<IBufferProtocol>(bytes));
            }

            #endregion
        }

        /// <summary>
        /// Exporter for the memoryview returned by getbuffer.
        /// </summary>
        [PythonType]
        public sealed class _BytesIOBuffer : IBufferProtocol {
            private readonly ArrayData<byte> _data;

            internal _BytesIOBuffer(ArrayData<byte> data) {
                _data = data;
            }

            IPythonBuffer IBufferProtocol.GetBuffer(BufferFlags flags, bool throwOnError)
                => _data.GetBuffer(this, "B", flags);
        }
    }
}
