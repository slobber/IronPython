// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using NUnit.Framework;

namespace IronPythonTest.Cases {
    [TestFixture(Category = "CPython")]
    public class CPythonCases : CommonCases {
        [Test, TestCaseSource(typeof(CPythonCaseGenerator))]
        public override int Test(TestInfo testcase) {
            return TestImpl(testcase);
        }
    }

    internal class CPythonCaseGenerator : CommonCaseGenerator<CPythonCases> {
        protected override IEnumerable<TestInfo> GetTests() {
            var testRoot = CPythonTestEnvironment.TestRoot;
            if (testRoot.Length == 0) {
                throw new InvalidOperationException(
                    "CPython 3.15.2 tests were not found. Run " +
                    "`./make.ps1 fetch-cpython-tests` or set " +
                    "CPYTHON_TEST_ROOT to the directory containing " +
                    "`Lib/test`.");
            }

            var suiteFolder = Path.Combine("tests", "suite", "stdlib");

            var tests = GetTestInfo(category)
                .OrderBy(testcase => testcase.Name, System.StringComparer.Ordinal);
            return TryGetShard(out var shardCount, out var shardIndex)
                ? tests.Where((testcase, index) => index % shardCount == shardIndex)
                : tests;

            IEnumerable<TestInfo> GetTestInfo(string testCategory) {
                var root = CaseExecuter.FindRoot();
                var suitePath = Path.GetFullPath(
                    Path.Combine(root, suiteFolder));
                foreach (var filename in Directory.EnumerateFiles(
                    testRoot,
                    "test_*.py",
                    SearchOption.AllDirectories)) {
                    var relativePath = Path.GetRelativePath(
                        testRoot,
                        filename);
                    var suiteFilename = Path.GetFullPath(
                        Path.Combine(suitePath, relativePath));
                    if (File.Exists(suiteFilename)) {
                        yield return new TestInfo(
                            suiteFilename,
                            testCategory,
                            suitePath,
                            manifest);
                    } else {
                        yield return new TestInfo(
                            filename,
                            testCategory,
                            testRoot,
                            manifest);
                    }
                }
            }
        }

        private static bool TryGetShard(out int shardCount, out int shardIndex) {
            var countText = Environment.GetEnvironmentVariable("IRONPYTHON_TEST_SHARD_COUNT");
            var indexText = Environment.GetEnvironmentVariable("IRONPYTHON_TEST_SHARD_INDEX");
            if (string.IsNullOrWhiteSpace(countText) && string.IsNullOrWhiteSpace(indexText)) {
                shardCount = 1;
                shardIndex = 0;
                return false;
            }

            if (!int.TryParse(countText, out shardCount) || shardCount <= 0) {
                throw new ArgumentException(
                    "IRONPYTHON_TEST_SHARD_COUNT must be a positive integer.");
            }

            if (!int.TryParse(indexText, out shardIndex)
                || shardIndex < 0
                || shardIndex >= shardCount) {
                throw new ArgumentException(
                    "IRONPYTHON_TEST_SHARD_INDEX must be between 0 and shard count - 1.");
            }

            return true;
        }
    }
}
