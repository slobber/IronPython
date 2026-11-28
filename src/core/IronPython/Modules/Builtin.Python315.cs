// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

using IronPython.Runtime.Exceptions;
using IronPython.Runtime.Types;

namespace IronPython.Modules {
    public static partial class Builtin {
        public static PythonType ImportCycleError
            => PythonExceptions._ImportError.ImportCycleError;

        public static PythonType PythonFinalizationError
            => PythonExceptions.PythonFinalizationError;

        public static PythonType EncodingWarning
            => PythonExceptions.EncodingWarning;
    }
}
