// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using IronPython.Runtime;
using IronPython.Runtime.Types;

[assembly: PythonModule("_tokenize", typeof(IronPython.Modules.PythonTokenize))]

namespace IronPython.Modules {
    public static class PythonTokenize {
        public static PythonType TokenizerIter =>
            DynamicHelpers.GetPythonTypeFromType(typeof(TokenizerIter));
    }
}
