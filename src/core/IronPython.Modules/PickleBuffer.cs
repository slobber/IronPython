// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache License, Version 2.0.

#nullable enable

using IronPython.Runtime;
using IronPython.Runtime.Operations;
using IronPython.Runtime.Types;

using Microsoft.Scripting.Runtime;

[assembly: PythonModule("_pickle", typeof(IronPython.Modules.PythonPickleBuffer))]

namespace IronPython.Modules {
    public static class PythonPickleBuffer {
        public const string __doc__ = "The public PickleBuffer wrapper.";

        public static PythonType PickleBuffer
            => DynamicHelpers.GetPythonTypeFromType(typeof(PickleBufferType));

        [PythonType("PickleBuffer")]
        public sealed class PickleBufferType : IBufferProtocol, IWeakReferenceable {
            private readonly IBufferProtocol _source;
            private WeakRefTracker? _weakref;
            private bool _released;

            public PickleBufferType([NotNone] object source) {
                if (source is not IBufferProtocol bufferProtocol) {
                    throw PythonOps.TypeErrorForBytesLikeTypeMismatch(source);
                }
                _source = bufferProtocol;
                using IPythonBuffer _ = _source.GetBuffer(BufferFlags.FullRO);
            }

            public Bytes __bytes__() {
                CheckReleased();
                return new Bytes(this);
            }

            public void release() {
                _released = true;
            }

            public MemoryView raw(CodeContext context) {
                CheckReleased();
                return new MemoryView(this);
            }

            public MemoryView __buffer__(CodeContext context, int flags) {
                CheckReleased();
                return new MemoryView(this, (BufferFlags)flags);
            }

            public void __release_buffer__(
                CodeContext context,
                [NotNone] MemoryView buffer) {
                if (!ReferenceEquals(buffer.obj, this)) {
                    throw PythonOps.ValueError(
                        "memoryview does not match its exporting object");
                }
                buffer.release(context);
            }

            IPythonBuffer IBufferProtocol.GetBuffer(
                BufferFlags flags,
                bool throwOnError) {
                if (_released) {
                    if (throwOnError) {
                        throw PythonOps.ValueError(
                            "operation forbidden on released PickleBuffer object");
                    }
                    return null!;
                }
                return _source.GetBuffer(flags, throwOnError)!;
            }

            private void CheckReleased() {
                if (_released) {
                    throw PythonOps.ValueError(
                        "operation forbidden on released PickleBuffer object");
                }
            }

            WeakRefTracker IWeakReferenceable.GetWeakRef() => _weakref!;

            bool IWeakReferenceable.SetWeakRef(WeakRefTracker value) {
                _weakref = value;
                return true;
            }

            void IWeakReferenceable.SetFinalizer(WeakRefTracker value)
                => ((IWeakReferenceable)this).SetWeakRef(value);
        }
    }
}
