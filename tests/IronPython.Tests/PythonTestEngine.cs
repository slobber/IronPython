// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using IronPython.Hosting;
using Microsoft.Scripting.Hosting;

namespace IronPython.Tests {
    internal static class PythonTestEngine {
        private static readonly string s_stdLib = FindStdLib();

        public static ScriptEngine Create() {
            ScriptEngine engine = Python.CreateEngine();
            if (s_stdLib.Length > 0) {
                string[] paths = engine.GetSearchPaths().ToArray();
                if (!paths.Contains(s_stdLib, StringComparer.OrdinalIgnoreCase)) {
                    engine.SetSearchPaths(new List<string>(new[] { s_stdLib }.Concat(paths)));
                }
            }
            return engine;
        }

        private static string FindStdLib() {
            DirectoryInfo directory = new(AppContext.BaseDirectory);
            while (directory is not null) {
                string path = Path.Combine(directory.FullName, "src", "core", "IronPython.StdLib", "lib");
                if (Directory.Exists(path)) {
                    return path;
                }
                directory = directory.Parent;
            }
            return string.Empty;
        }
    }
}
