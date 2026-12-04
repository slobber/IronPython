// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.ExceptionServices;
using System.Text.RegularExpressions;
using System.Threading;

using IronPython.Hosting;
using IronPython.Runtime;
using IronPython.Runtime.Exceptions;
using IronPython.Runtime.Types;

using Microsoft.Scripting;
using Microsoft.Scripting.Hosting;

using IronPythonTest.Util;

namespace IronPythonTest.Cases {
    internal class CaseExecuter {
        private static string Executable {
            get {
                var folder = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                string runner;
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) {
                    runner = Path.Combine(folder, "ipy.exe");
                    if (File.Exists(runner)) return runner;
                } else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux) || RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) {
                    runner = Path.Combine(folder, "ipy");
                    if (File.Exists(runner)) return runner;
                    runner = Path.Combine(folder, "ipy.sh");
                    if (File.Exists(runner)) return runner;
                }
                throw new FileNotFoundException();
            }
        }

        private static readonly string IRONPYTHONPATH = GetIronPythonPath();

        static CaseExecuter() {
            // Mono writes runtime warnings to stdout (e.g. "abort_threads: Failed aborting id" during shutdown),
            // which breaks tests that check the output of child processes
            if (ClrModule.IsMono && !RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MONO_LOG_DEST"))) {
                Environment.SetEnvironmentVariable("MONO_LOG_DEST", "/dev/null");
            }
        }

        private ScriptEngine defaultEngine;

        public static ScriptEngine CreateEngine(TestOptions options, bool utf8Mode = false) {
            var engine = Python.CreateEngine(new Dictionary<string, object> {
                {"Debug", options.Debug },
                {"Frames", options.Frames || options.FullFrames },
                {"FullFrames", options.FullFrames },
                {"RecursionLimit", options.MaxRecursion },
                {"Tracing", options.Tracing },
                {"Utf8Mode", utf8Mode }
            });

            engine.SetHostVariables(
                Path.GetDirectoryName(Executable),
                Executable,
                "");

            AddSearchPaths(engine);
            return engine;
        }

        internal static string FindRoot() {
            // we start at the current directory and look up until we find the "src" directory
            var current = System.Reflection.Assembly.GetExecutingAssembly().Location;
            var found = false;
            while (!found && !string.IsNullOrEmpty(current)) {
                var test = Path.Combine(current, "src", "core", "IronPython.StdLib", "lib");
                if (Directory.Exists(test)) {
                    return current;
                }

                current = Path.GetDirectoryName(current);
            }
            return string.Empty;
        }

        private static void AddSearchPaths(ScriptEngine engine) {
            var paths = new List<string>(engine.GetSearchPaths());
            if (!paths.Any(x => x.Contains("stdlib", StringComparison.OrdinalIgnoreCase))) {
                var root = FindRoot();
                if (!string.IsNullOrEmpty(root)) {
                    paths.Insert(0, Path.Combine(root, "src", "core", "IronPython.StdLib", "lib"));
                }
            }

            string cpythonLibraryRoot = CPythonTestEnvironment.LibraryRoot;
            if (cpythonLibraryRoot.Length > 0
                && !paths.Contains(cpythonLibraryRoot, StringComparer.OrdinalIgnoreCase)) {
                paths.Add(cpythonLibraryRoot);
            }
            engine.SetSearchPaths(paths);
        }

        public CaseExecuter() {
            SetTestSearchPathsInEnvironment();
            this.defaultEngine = Python.CreateEngine();

            this.defaultEngine.SetHostVariables(
                Path.GetDirectoryName(Executable),
                Executable,
                "");
            AddSearchPaths(this.defaultEngine);
        }

        private static void SetTestSearchPathsInEnvironment() {
            Environment.SetEnvironmentVariable("IRONPYTHONPATH", IRONPYTHONPATH);
            Environment.SetEnvironmentVariable(
                "PYTHONPATH",
                PrependSearchPath(
                    Environment.GetEnvironmentVariable("PYTHONPATH"),
                    IRONPYTHONPATH));
        }

        public int RunTest(TestInfo testcase) {
            int retryCount = testcase.Options.RetryCount;
            for (int i = 0; i < retryCount; i++) {
                try {
                    var res = RunTestImpl(testcase);
                    if (res == 0) return res;
                    NUnit.Framework.TestContext.Progress.WriteLine($"Test {testcase.Name} failed, retrying again. Retry #{i + 1}");
                } catch { }
            }

            return RunTestImpl(testcase);
        }

        private int RunTestImpl(TestInfo testcase) {
            var isolationLevel = testcase.Options.IsolationLevel;
            if (testcase.Options.Arguments is null
                && IsCPythonNestedTestPackage(testcase.Path)) {
                isolationLevel = TestIsolationLevel.PROCESS;
            }
            // when RUN_IGNORED is set, always isolate ignored tests
            if (testcase.Options.Ignore) {
                isolationLevel = TestIsolationLevel.PROCESS;
            }

            switch (isolationLevel) {
                case TestIsolationLevel.SCOPE:
                    return GetScopeTest(testcase);

                case TestIsolationLevel.ENGINE:
                    return GetEngineTest(testcase);

                case TestIsolationLevel.PROCESS:
                    return GetProcessTestWithRetry(testcase);

                default:
                    throw new ArgumentException($"IsolationLevel {testcase.Options.IsolationLevel} is not supported.", "testcase.IsolationLevel");
            }
        }

        private int GetProcessTestWithRetry(TestInfo testcase) {
            int exitCode = GetProcessTest(testcase);
            if (exitCode == 0 || testcase.Category != "CPython") {
                return exitCode;
            }

            NUnit.Framework.TestContext.Progress.WriteLine(
                $"Test {testcase.Name} failed in an isolated process; retrying once.");
            return GetProcessTest(testcase);
        }

        public string FormatException(Exception ex) {
            return this.defaultEngine.GetService<ExceptionOperations>().FormatException(ex);
        }

        private static string GetIronPythonPath() {
            var paths = new List<string>();

            string stdlibPath = Path.Combine(
                FindRoot(),
                "src",
                "core",
                "IronPython.StdLib",
                "lib");
            if (Directory.Exists(stdlibPath)) {
                paths.Add(stdlibPath);
            }

            string cpythonLibraryRoot = CPythonTestEnvironment.LibraryRoot;
            if (cpythonLibraryRoot.Length > 0) {
                paths.Add(cpythonLibraryRoot);
            }

            return string.Join(Path.PathSeparator, paths);
        }

        // the module name of a StdLib file, for packages with relative imports to run with -m
        private static string GetModuleName(string path) {
            return Path.GetRelativePath(
                    CPythonTestEnvironment.LibraryRoot,
                    Path.ChangeExtension(path, null))
                .Replace(Path.DirectorySeparatorChar, '.');
        }

        private string ReplaceVariables(string input, Dictionary<string, string> replacements) {
            Regex variableRegex = new Regex(@"\$\(([^}]+)\)", RegexOptions.Compiled);

            var result = input;
            var match = variableRegex.Match(input);
            while (match.Success) {
                var variable = match.Groups[1].Value;
                if (replacements.TryGetValue(variable, out var replacement)) {
                    result = result.Replace(match.Groups[0].Value, replacement);
                }
                match = match.NextMatch();
            }

            return result;
        }

        private int GetEngineTest(TestInfo testcase) {
            if (testcase.Options.Arguments != null) {
                throw new Exception("Arguments have no effect with IsolationLevel=SCOPE or ENGINE, use PROCESS instead.");
            }

            var engine = CreateEngine(
                testcase.Options,
                utf8Mode: testcase.Category == "CPython");
            var source = engine.CreateScriptSourceFromFile(
               testcase.Path, System.Text.Encoding.UTF8, SourceCodeKind.File);

            return GetResult(testcase, engine, source, testcase.Path, testcase.Options.WorkingDirectory);
        }

        private int GetProcessTest(TestInfo testcase) {
            int exitCode = -1;
            var argReplacements = new Dictionary<string, string>() {
                { "TEST_FILE", testcase.Path },
                { "TEST_FILE_DIR", Path.GetDirectoryName(testcase.Path) },
                { "TEST_MODULE", GetModuleName(testcase.Path) }
            };

            var wdReplacements = new Dictionary<string, string>() {
                { "ROOT", FindRoot() },
                { "TEST_FILE_DIR", Path.GetDirectoryName(testcase.Path) }
            };

            // add the arguments - in the normal case no arguments should be added
            var arguments = new List<string>();
            if (testcase.Category == "CPython")
                arguments.Add("-Xutf8");
            if (testcase.Options.Debug)
                arguments.Add("-X:Debug");
            if (!testcase.Options.Frames)
                arguments.Add("-X:NoFrames");
            if (testcase.Options.FullFrames)
                arguments.Add("-X:FullFrames");
            if (testcase.Options.MaxRecursion != int.MaxValue)
                arguments.Add($"-X:MaxRecursion {testcase.Options.MaxRecursion}");
            if (testcase.Options.Tracing)
                arguments.Add("-X:Tracing");
            arguments.Add(
                ReplaceVariables(
                    testcase.Options.Arguments
                        ?? GetDefaultArguments(testcase.Path),
                    argReplacements));

            using (Process proc = new Process()) {
                proc.StartInfo.FileName = Executable;
                proc.StartInfo.Arguments = string.Join(" ", arguments);

                if (!string.IsNullOrEmpty(IRONPYTHONPATH)) {
                    proc.StartInfo.EnvironmentVariables["IRONPYTHONPATH"] = IRONPYTHONPATH;
                    proc.StartInfo.EnvironmentVariables["PYTHONPATH"] =
                        PrependSearchPath(
                            proc.StartInfo.EnvironmentVariables["PYTHONPATH"],
                            IRONPYTHONPATH);
                }

                if (!string.IsNullOrEmpty(testcase.Options.WorkingDirectory)) {
                    proc.StartInfo.WorkingDirectory = ReplaceVariables(testcase.Options.WorkingDirectory, wdReplacements);
                }

                proc.StartInfo.UseShellExecute = false;
                proc.StartInfo.RedirectStandardError = proc.StartInfo.RedirectStandardOutput = testcase.Options.Redirect;
                proc.Start();

                if (testcase.Options.Redirect) {
                    AsyncStreamReader(proc.StandardOutput, data => NUnit.Framework.TestContext.Out.Write(data));
                    AsyncStreamReader(proc.StandardError, data => NUnit.Framework.TestContext.Error.Write(data));
                }

                if (!proc.WaitForExit(testcase.Options.Timeout)) {
                    proc.Kill();
                    NUnit.Framework.TestContext.Error.WriteLine($"{testcase.Name} timed out after {testcase.Options.Timeout / 1000.0} seconds.");
                }
                exitCode = proc.ExitCode;
            }
            return exitCode;

            void AsyncStreamReader(StreamReader reader, Action<string> handler) {
                byte[] buffer = new byte[4096];
                BeginReadAsync();

                void BeginReadAsync() {
                    reader.BaseStream.BeginRead(buffer, 0, buffer.Length, new AsyncCallback(ReadCallback), null);
                }

                void ReadCallback(IAsyncResult asyncResult) {
                    var bytesRead = reader.BaseStream.EndRead(asyncResult);

                    if (bytesRead > 0) {
                        var data = reader.CurrentEncoding.GetString(buffer, 0, bytesRead);
                        handler?.Invoke(data);
                        BeginReadAsync();
                    }
                }
            }
        }

        private static string GetDefaultArguments(string path) {
            if (IsCPythonNestedTestPackage(path)) {
                return "-m \"$(TEST_MODULE)\"";
            }
            return "\"$(TEST_FILE)\"";
        }

        private static bool IsCPythonNestedTestPackage(string path) {
            string testRoot = CPythonTestEnvironment.TestRoot;
            if (testRoot.Length == 0) {
                return false;
            }

            testRoot = Path.GetFullPath(testRoot);
            string parent = Path.GetDirectoryName(path) ?? string.Empty;
            string fullParent = Path.GetFullPath(parent);
            string testRootPrefix = Path.TrimEndingDirectorySeparator(testRoot)
                + Path.DirectorySeparatorChar;
            return fullParent.StartsWith(testRootPrefix, StringComparison.OrdinalIgnoreCase)
                && File.Exists(Path.Combine(parent, "__init__.py"));
        }

        private int GetScopeTest(TestInfo testcase) {
            if (testcase.Options.Debug
                    || !testcase.Options.Frames
                    || testcase.Options.FullFrames
                    || testcase.Options.MaxRecursion != int.MaxValue
                    || testcase.Options.Tracing) {
                throw new Exception("Options have no effect with IsolationLevel=SCOPE, use ENGINE or PROCESS instead.");
            }

            if (testcase.Options.Arguments != null) {
                throw new Exception("Arguments have no effect with IsolationLevel=SCOPE or ENGINE, use PROCESS instead.");
            }

            ScriptEngine engine = testcase.Category == "CPython"
                ? CreateEngine(testcase.Options, utf8Mode: true)
                : this.defaultEngine;
            var source = engine.CreateScriptSourceFromString(
                testcase.Text, testcase.Path, SourceCodeKind.File);

            return GetResult(testcase, engine, source, testcase.Path, testcase.Options.WorkingDirectory);
        }

        private int GetResult(TestInfo testcase, ScriptEngine engine, ScriptSource source, string testPath, string workingDir) {
            var path = Environment.GetEnvironmentVariable("IRONPYTHONPATH");
            if (string.IsNullOrEmpty(path)) {
                Environment.SetEnvironmentVariable("IRONPYTHONPATH", IRONPYTHONPATH);
            }
            Environment.SetEnvironmentVariable(
                "PYTHONPATH",
                PrependSearchPath(
                    Environment.GetEnvironmentVariable("PYTHONPATH"),
                    IRONPYTHONPATH));

            var cwd = Environment.CurrentDirectory;
            if (!string.IsNullOrWhiteSpace(workingDir)) {
                var replacements = new Dictionary<string, string>() {
                    { "ROOT", FindRoot() },
                    { "TEST_FILE_DIR", Path.GetDirectoryName(testPath) }
                };
                cwd = ReplaceVariables(workingDir, replacements);
                Environment.CurrentDirectory = cwd;

                var searchPaths = new List<string>(engine.GetSearchPaths());
                if (!searchPaths.Contains(cwd, StringComparer.OrdinalIgnoreCase)) {
                    searchPaths.Insert(0, cwd);
                    engine.SetSearchPaths(searchPaths);
                }
            }

            try {
                var scope = engine.CreateScope();
                engine.GetSysModule().SetVariable("argv", PythonList.FromArrayNoCopy(new object[] { source.Path }));
                var compiledCode = source.Compile(new IronPython.Compiler.PythonCompilerOptions() { ModuleName = "__main__" });

                ExceptionDispatchInfo exceptionInfo = null;

                int res = -1;
                int maxStackSize = 2 * 1024 * 1024; // 2 MiB
                var thread = new Thread(() => {
                    try {
                        res = engine.Operations.ConvertTo<int>(compiledCode.Execute(scope) ?? 0);
                    } catch (SystemExitException ex) {
                        res = ex.GetExitCode(out object otherCode);
                    } catch (ThreadAbortException) {
                        #pragma warning disable SYSLIB0006 // 'Thread.ResetAbort is not supported and throws PlatformNotSupportedException.' 
                        Thread.ResetAbort();
                        #pragma warning restore SYSLIB0006
                    } catch (Exception ex) {
                        PythonExceptions.BaseException exception =
                            ex.GetPythonException()
                            ?? PythonExceptions.ToPython(ex);
                        if (DynamicHelpers.GetPythonType(exception).Name
                                == "SkipTest"
                            || ex.GetType().Name.Contains(
                                "SkipTest",
                                StringComparison.Ordinal)) {
                            NUnit.Framework.TestContext.Progress.WriteLine($"Test {testcase.Name} skipped: {exception}");
                            res = 0;
                        } else {
                            exceptionInfo = ExceptionDispatchInfo.Capture(ex);
                        }
                    }
                }, maxStackSize) {
                    IsBackground = true
                };

                thread.Start();

                if (!thread.Join(testcase.Options.Timeout)) {
                    if(!ClrModule.IsNetCoreApp) {
                        #pragma warning disable SYSLIB0006 // 'Thread.Abort is not supported and throws PlatformNotSupportedException.' 
                        thread.Abort();
                        #pragma warning restore SYSLIB0006
                    }
                    NUnit.Framework.TestContext.Error.WriteLine($"{testcase.Name} timed out after {testcase.Options.Timeout / 1000.0} seconds.");
                    return -1;
                }

                exceptionInfo?.Throw();

                return res;
            } finally {
                Environment.CurrentDirectory = cwd;
            }
        }

        private static string PrependSearchPath(string existing, string path) {
            if (string.IsNullOrEmpty(existing)) {
                return path;
            }

            return IndexOfPathEntry(existing, path) >= 0
                ? existing
                : path + Path.PathSeparator + existing;
        }

        private static int IndexOfPathEntry(string paths, string entry) {
            int start = 0;
            while (start <= paths.Length) {
                int end = paths.IndexOf(Path.PathSeparator, start);
                if (end < 0) {
                    end = paths.Length;
                }
                if (paths.AsSpan(start, end - start).Equals(entry, StringComparison.OrdinalIgnoreCase)) {
                    return start;
                }
                start = end + 1;
            }
            return -1;
        }
    }

#if NETFRAMEWORK
    internal static class StringExtensions {
        public static bool Contains(this string s, string value, StringComparison comparisonType) {
            return s.IndexOf(value, comparisonType) >= 0;
        }
    }
#endif
}
