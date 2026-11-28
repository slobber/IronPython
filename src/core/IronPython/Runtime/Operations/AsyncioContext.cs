// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Threading;

using Microsoft.Scripting.Runtime;

namespace IronPython.Runtime.Operations {
    /// <summary>
    /// Preserves the asyncio Task that owns a DLR async state machine.
    /// </summary>
    /// <remarks>
    /// A DLR continuation can run after the asyncio Task step that caused it
    /// has returned. During that continuation, asyncio's current-task slot is
    /// otherwise empty or belongs to a nested Task. Restoring the owning Task
    /// keeps APIs such as TaskGroup able to observe the correct parent.
    /// </remarks>
    internal static class AsyncioContext {
        private const string TasksModule = "asyncio.tasks";

        public static bool TryCapture(
            CodeContext context,
            out object? task,
            out object? loop) {
            task = null;
            loop = null;

            try {
                if (!context.LanguageContext.SystemStateModules.TryGetValue(TasksModule, out object? tasks)) {
                    return false;
                }
                if (!PythonOps.TryGetBoundAttr(context, tasks, "current_task", out object? currentTask)
                    || !PythonOps.TryGetBoundAttr(context, tasks, "get_running_loop", out object? getRunningLoop)) {
                    return false;
                }

                object? runningLoop = PythonCalls.Call(context, getRunningLoop);
                if (runningLoop is null) {
                    return false;
                }

                object? current = PythonCalls.Call(context, currentTask, runningLoop);
                if (current is null) {
                    return false;
                }

                task = current;
                loop = runningLoop;
                return true;
            } catch (Exception) {
                task = null;
                loop = null;
                return false;
            }
        }

        public static IDisposable? Enter(
            CodeContext context,
            object? task,
            object? loop) {
            if (task is null || loop is null) {
                return null;
            }

            try {
                if (!context.LanguageContext.SystemStateModules.TryGetValue(TasksModule, out object? tasks)) {
                    return null;
                }
                if (!PythonOps.TryGetBoundAttr(context, tasks, "_py_swap_current_task", out object? swapCurrentTask)) {
                    return null;
                }

                object? previous = PythonCalls.Call(context, swapCurrentTask, loop, task);
                return new Scope(context, swapCurrentTask!, loop, previous);
            } catch (Exception) {
                return null;
            }
        }

        private sealed class Scope : IDisposable {
            private readonly CodeContext _context;
            private readonly object _swapCurrentTask;
            private readonly object _loop;
            private object? _previous;
            private int _disposed;

            public Scope(
                CodeContext context,
                object swapCurrentTask,
                object loop,
                object? previous) {
                _context = context;
                _swapCurrentTask = swapCurrentTask;
                _loop = loop;
                _previous = previous;
            }

            public void Dispose() {
                if (Interlocked.Exchange(ref _disposed, 1) != 0) {
                    return;
                }

                object? previous = _previous;
                _previous = null;
                if (previous is null) {
                    PythonCalls.Call(_context, _swapCurrentTask, _loop, null);
                } else {
                    PythonCalls.Call(_context, _swapCurrentTask, _loop, previous);
                }
            }
        }
    }
}
