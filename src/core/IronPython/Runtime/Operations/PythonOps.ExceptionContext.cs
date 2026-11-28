// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

using System;

using IronPython.Runtime.Exceptions;

namespace IronPython.Runtime.Operations {
    public static partial class PythonOps {
        internal static void CaptureExceptionContext(Exception exception) {
            PythonExceptions.BaseException pythonException =
                PythonExceptions.ToPython(exception);
            if (pythonException.Traceback is null) {
                pythonException.Traceback = CreateTraceBack(exception);
            }
            pythonException.MarkContextSet();
        }
    }
}
