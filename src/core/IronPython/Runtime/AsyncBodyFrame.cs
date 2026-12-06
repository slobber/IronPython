// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

#if FEATURE_NET_ASYNC

using System;
using System.Diagnostics;

using Microsoft.Scripting.Runtime;

using IronPython.Runtime.Exceptions;
using IronPython.Runtime.Operations;

namespace IronPython.Runtime {
    /// <summary>
    ///   Keeps the frame-stack entry of an async function or async generator body on the thread that runs the body.
    /// </summary>
    /// <remarks>
    ///   <para>An async body can suspend on one thread and resume on another, so it can't pop its entry itself: it would pop it from the
    ///   thread it started on. The body hands its entry over when it starts (<see cref="PushFrame"/>). From then on the entry is on the frame
    ///   stack of the thread running the body, and on no thread's stack while the body is suspended. It observes the body's driver
    ///   (<see cref="AsyncHelpers.DriveAsync"/> or <see cref="AsyncHelpers.DriveAsyncEnumerable"/>), which calls it on the thread running
    ///   the body at each suspension and resumption, and when the body ends.</para>
    ///
    ///   <para>It stays inert for a body that doesn't push its own entry: with frames disabled, or when the body was compiled for tracing,
    ///   where the DLR's tracing state machine pushes and pops an entry at each resumption. This is decided when the body is compiled, so
    ///   it doesn't change when tracing is switched on or off while the body is suspended.</para>
    /// </remarks>
    public sealed class AsyncBodyFrame : IObserver<AsyncBodyEvent> {
        // The body's entry, from the moment the body pushes it; stays null for a body that doesn't push one.
        private FunctionStack? _entry;

        // Whether the entry is on the frame stack of the thread running the body.
        private bool _onStack;
        private readonly AsyncFrameState _traceState = new();
        private readonly ExceptionState _exceptionState = new();
        private ExceptionState? _callerExceptionState;

        /// <summary>
        ///   Called by the body when it starts, to push its entry on the current thread's frame stack and hand the entry over.
        /// </summary>
        /// <remarks>
        ///   The body pushes the entry itself, rather than this frame at <see cref="AsyncBodyEventKind.Started"/>, because the entry needs the
        ///   body's own <see cref="CodeContext"/>, and whether the body pushes one at all is decided when it is compiled.
        /// </remarks>
        internal void PushFrame(CodeContext context, FunctionCode code) {
            Debug.Assert(_entry is null, "the body of an async function starts only once");

            AsyncFrameState.Register(context.Dict, _traceState);

            // The entry never keeps a frame object, since the frame's f_back changes whenever the body resumes.
            var frame = new TraceBackFrame(
                context,
                context.GlobalDict,
                context.Dict,
                code,
                _traceState);
            var entry = new FunctionStack(frame);
            var stack = PythonOps.GetFunctionStack();
            lock (stack) {
                PythonOps.AddFunctionStackEntry(stack, entry);
            }
            _entry = entry;
            _onStack = true;
            _traceState.IsActive = true;
        }

        void IObserver<AsyncBodyEvent>.OnNext(AsyncBodyEvent value) {
            switch (value.Kind) {
                case AsyncBodyEventKind.Started:
                    RestoreCallerExceptionState();
                    _callerExceptionState = PythonOps.CurrentExceptionState;
                    _exceptionState.Exception = _callerExceptionState?.Exception;
                    PythonOps.CurrentExceptionState = _exceptionState;
                    break;

                case AsyncBodyEventKind.Awaiting:
                case AsyncBodyEventKind.Yielding:
                    _traceState.IsActive = true;
                    ClearCachedBack();
                    RemoveEntry();
                    RestoreCallerExceptionState();
                    break;

                case AsyncBodyEventKind.Returning:
                    ClearCachedBack();
                    RemoveEntry();
                    _traceState.IsActive = false;
                    RestoreCallerExceptionState();
                    break;

                case AsyncBodyEventKind.Resumed:
                    _traceState.IsActive = true;
                    ClearCachedBack();
                    AddEntry();
                    ResumeExceptionState();
                    break;
            }
        }

        // The body has raised. Also called when the body fails before it starts, or when an interrupt pending at its end fails it,
        // and then the entry isn't on the stack.
        void IObserver<AsyncBodyEvent>.OnError(Exception error) {
            ClearCachedBack();
            RemoveEntry();
            _traceState.IsActive = false;
            RestoreCallerExceptionState();
        }

        // Comes after Returning, or after Yielding when the consumer abandons an async generator: the entry has been removed already.
        void IObserver<AsyncBodyEvent>.OnCompleted() {
            _traceState.IsActive = false;
            RestoreCallerExceptionState();
        }


        private void AddEntry() {
            if (_entry is { } entry && !_onStack) {
                var stack = PythonOps.GetFunctionStack();
                lock (stack) {
                    PythonOps.AddFunctionStackEntry(stack, entry);
                }
                _onStack = true;
            }
        }

        private void RemoveEntry() {
            if (_onStack) {
                _onStack = false;
                PythonOps.PopOwnFrame(_entry!.Value);
            }
        }

        private void ClearCachedBack() {
            _entry?.Frame?.ClearBack();
        }

        private void ResumeExceptionState() {
            if (_callerExceptionState is not null) {
                return;
            }

            _callerExceptionState = PythonOps.CurrentExceptionState;
            PythonOps.CurrentExceptionState = _exceptionState;
        }

        private void RestoreCallerExceptionState() {
            if (_callerExceptionState is null) {
                return;
            }

            PythonOps.CurrentExceptionState = _callerExceptionState;
            _callerExceptionState = null;
        }
    }
}

#endif
