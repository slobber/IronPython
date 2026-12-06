// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Threading.Tasks;

using Microsoft.Scripting.Runtime;

using IronPython.Runtime.Exceptions;
using IronPython.Runtime.Operations;

namespace IronPython.Runtime {
    /// <summary>
    /// Coroutine-like awaitable returned by the built-in <c>anext()</c>.
    /// </summary>
    /// <remarks>
    /// Invocation of the iterator's <c>__anext__</c> method is delayed until
    /// the object is first driven, matching CPython's coroutine semantics.
    /// </remarks>
    [PythonType("async_next_awaitable")]
    public sealed class AsyncNextAwaitable {
        private readonly object? _awaitable;
        private readonly object? _defaultValue;
        private readonly bool _hasDefault;
        private Task<object?>? _task;
        private bool _completed;

        internal AsyncNextAwaitable(object? awaitable, object? defaultValue, bool hasDefault) {
            _awaitable = awaitable;
            _defaultValue = defaultValue;
            _hasDefault = hasDefault;
        }

        public AsyncNextAwaitable __await__() => this;

        public AsyncNextAwaitable __iter__() => this;

        public void close() => _completed = true;

        [LightThrowing]
        public object? send(object? value) => MoveNext();

        [LightThrowing]
        public object? __next__() => MoveNext();

        [LightThrowing]
        public object? @throw(object? type) => @throw(type, null, null);

        [LightThrowing]
        public object? @throw(object? type, object? value) => @throw(type, value, null);

        [LightThrowing]
        public object? @throw(object? type, object? value, object? traceback) {
            if (PythonOps.ValidateThrowArguments(type, value, traceback) is Exception error) {
                return LightExceptions.Throw(error);
            }

            _completed = true;
            return LightExceptions.Throw(
                PythonOps.MakeExceptionForGenerator(
                    DefaultContext.Default,
                    type,
                    value,
                    traceback));
        }

        [LightThrowing]
        private object? MoveNext() {
            if (_completed) {
                return LightExceptions.Throw(
                    new PythonExceptions._StopIteration().InitAndGetClrException());
            }

            _task ??= PythonOps.AsTaskForAwait(_awaitable);
            if (!_task.IsCompleted) {
                return _task;
            }

            _completed = true;
            try {
                object? result = _task.GetAwaiter().GetResult();
                return LightExceptions.Throw(
                    result is null
                        ? new PythonExceptions._StopIteration().InitAndGetClrException()
                        : new PythonExceptions._StopIteration().InitAndGetClrException(result));
            } catch (StopAsyncIterationException) when (_hasDefault) {
                return LightExceptions.Throw(
                    _defaultValue is null
                        ? new PythonExceptions._StopIteration().InitAndGetClrException()
                        : new PythonExceptions._StopIteration().InitAndGetClrException(_defaultValue));
            }
        }
    }
}
