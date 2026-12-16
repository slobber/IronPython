// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using IronPython.Hosting;

int batches = args.Length > 0 ? int.Parse(args[0]) : 20;
int size = args.Length > 1 ? int.Parse(args[1]) : 50000;
int workers = args.Length > 2 ? int.Parse(args[2]) : 8;
int errorPeriod = args.Length > 3 ? int.Parse(args[3]) : 10;
if (batches < 1 || size < 1 || workers < 1 || errorPeriod < 0) throw new ArgumentOutOfRangeException();
VerifyCacheIsolation();
var engines = new List<WeakReference>();
var stopwatch = Stopwatch.StartNew();
for (int i = 0; i < batches; ++i) {
    engines.Add(RunBatch(i, size, workers, errorPeriod));
    GC.Collect();
    GC.WaitForPendingFinalizers();
    long managed = GC.GetTotalMemory(true);
    using var process = Process.GetCurrentProcess();
    int retained = engines.Take(Math.Max(0, engines.Count - 32)).Count(r => r.IsAlive);
    Console.WriteLine($"batch={i+1} calls={(i+1L)*size} managed={managed} private={process.PrivateMemorySize64} threads={process.Threads.Count} enginesAlive={engines.Count(r => r.IsAlive)} olderThan32={retained} elapsed={stopwatch.Elapsed}");
}

// A background rule compilation can finish during the last batch's collection.
GC.Collect();
GC.WaitForPendingFinalizers();
GC.Collect();
Console.WriteLine($"afterFinalizers enginesAlive={engines.Count(r => r.IsAlive)} olderThan32={engines.Take(Math.Max(0, engines.Count - 32)).Count(r => r.IsAlive)}");

[MethodImpl(MethodImplOptions.NoInlining)]
static WeakReference RunBatch(int batch, int size, int workers, int errorPeriod) {
    var engine = Python.CreateEngine();
    try {
        string errorCondition = errorPeriod == 0 ? "False" : $"n % {errorPeriod} == 0";
        var code = engine.CreateScriptSourceFromString($$"""
            if 'result' in globals():
                raise AssertionError('scope reused')
            if {{errorCondition}}:
                raise ValueError('bad row')
            result = data[0] * 3 + n
            """).Compile() ?? throw new InvalidOperationException("Script compilation failed");
        int exceptions = 0;
        Parallel.For(0, size, new ParallelOptions { MaxDegreeOfParallelism = workers }, n => {
            bool expectError = errorPeriod != 0 && n % errorPeriod == 0;
            var scope = engine.CreateScope();
            scope.SetVariable("n", n);
            scope.SetVariable("data", new[] { n + batch });
            try {
                code.Execute(scope);
                if (expectError || scope.GetVariable<int>("result") != 4 * n + 3 * batch)
                    throw new InvalidOperationException($"Incorrect result for {batch}/{n}");
            } catch (Exception ex) when (expectError && ex.Message == "bad row") {
                Interlocked.Increment(ref exceptions);
            }
        });
        if (exceptions != (errorPeriod == 0 ? 0 : 1 + (size - 1) / errorPeriod)) throw new InvalidOperationException("Exception count mismatch");
        return new WeakReference(engine);
    } finally {
        engine.Runtime.Shutdown();
    }
}

[MethodImpl(MethodImplOptions.NoInlining)]
static void VerifyCacheIsolation() {
    var first = Python.CreateEngine();
    var second = Python.CreateEngine();
    try {
        const string compile = "re.compile('tenant-[0-9]+')";
        var a = first.CreateScope();
        var b = second.CreateScope();
        first.Execute("import re", a);
        second.Execute("import re", b);
        object cached = first.Execute<object>(compile, a)!;
        if (object.ReferenceEquals(cached, second.Execute<object>(compile, b))) throw new InvalidOperationException("Cross-engine regex cache");
        second.Execute("re.purge()", b);
        if (!object.ReferenceEquals(cached, first.Execute<object>(compile, a))) throw new InvalidOperationException("Cross-engine purge");
    } finally {
        first.Runtime.Shutdown();
        second.Runtime.Shutdown();
    }
}
