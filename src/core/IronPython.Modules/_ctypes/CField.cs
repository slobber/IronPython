// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#if FEATURE_CTYPES

using IronPython.Runtime;
using IronPython.Runtime.Operations;
using IronPython.Runtime.Types;

namespace IronPython.Modules {
    public static partial class CTypes {
        /// <summary>
        /// Metadata for a field calculated by ctypes._layout. This is internal
        /// API exposed by CPython 3.15 through _ctypes.
        /// </summary>
        [PythonType("CField")]
        public sealed class CField {
            public CField(
                [NotNone] string name,
                [NotNone] PythonType type,
                long byte_size,
                long byte_offset,
                int index,
                bool _internal_use,
                long? bit_size = null,
                long? bit_offset = null) {
                if (!_internal_use) {
                    throw PythonOps.TypeError(
                        "CField cannot be created directly");
                }

                if (type is INativeType nativeType
                    && nativeType.Size != byte_size) {
                    throw PythonOps.ValueError(
                        "byte size {0} does not match type size {1}",
                        byte_size,
                        nativeType.Size);
                }

                if (bit_size is not null) {
                    if (bit_offset is null
                        || bit_offset.Value < 0
                        || bit_size.Value < 0
                        || bit_offset.Value + bit_size.Value
                            > byte_size * 8) {
                        throw PythonOps.ValueError(
                            "bit field '{0}' overflows its type ({1} + {2} > {3})",
                            name,
                            bit_offset ?? 0,
                            bit_size,
                            byte_size * 8);
                    }
                }

                this.name = name;
                this.type = type;
                this.byte_size = byte_size;
                this.byte_offset = byte_offset;
                this.index = index;
                this.bit_size = bit_size;
                this.bit_offset = bit_offset;
            }

            public string name { get; }

            public PythonType type { get; }

            public long byte_size { get; }

            public long byte_offset { get; }

            public int index { get; }

            public long? bit_size { get; }

            public long? bit_offset { get; }
        }
    }
}

#endif
