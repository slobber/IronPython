// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;

using NUnit.Framework;

namespace IronPythonTest.Cases {
    internal static class CPythonTestEnvironment {
        internal const string TestRootParameter = "CPYTHON_TEST_ROOT";

        internal static string TestRoot => LocateTestRoot();

        internal static string LibraryRoot {
            get {
                string testRoot = TestRoot;
                return testRoot.Length == 0
                    ? string.Empty
                    : Path.GetDirectoryName(testRoot);
            }
        }

        private static string LocateTestRoot() {
            string configured = TestContext.Parameters[TestRootParameter];
            if (string.IsNullOrWhiteSpace(configured)) {
                configured = Environment.GetEnvironmentVariable(
                    TestRootParameter);
            }

            if (TryFindTestRoot(configured, out string testRoot)) {
                return testRoot;
            }

            string repositoryRoot = CaseExecuter.FindRoot();
            if (repositoryRoot.Length == 0) {
                return string.Empty;
            }

            string[] candidates = {
                Path.Combine(
                    repositoryRoot,
                    "..",
                    "cpython-3.15.2",
                    "Lib",
                    "test"),
                Path.Combine(
                    repositoryRoot,
                    "..",
                    "cpython",
                    "Lib",
                    "test"),
                Path.Combine(
                    repositoryRoot,
                    "external",
                    "cpython",
                    "Lib",
                    "test"),
                Path.Combine(
                    repositoryRoot,
                    "src",
                    "core",
                    "IronPython.StdLib",
                    "lib",
                    "test"),
            };

            foreach (string candidate in candidates) {
                if (TryFindTestRoot(candidate, out testRoot)) {
                    return testRoot;
                }
            }

            return string.Empty;
        }

        private static bool TryFindTestRoot(
            string candidate,
            out string testRoot) {
            testRoot = string.Empty;
            if (string.IsNullOrWhiteSpace(candidate)) {
                return false;
            }

            string fullPath = Path.GetFullPath(candidate);
            if (!Directory.Exists(fullPath)) {
                return false;
            }

            testRoot = fullPath;
            return true;
        }
    }
}
