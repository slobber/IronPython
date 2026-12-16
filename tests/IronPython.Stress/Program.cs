// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using IronPython.Hosting;

int batches = args.Length > 0 ? int.Parse(args[0]) : 20;
int size = args.Length > 1 ? int.Parse(args[1]) : 50000;
int workers = args.Length > 2 ? int.Parse(args[2]) : 8;
int errorPeriod = args.Length > 3 ? int.Parse(args[3]) : 10;
if (batches < 1 || size < 1 || workers < 1 || errorPeriod < 0) throw new ArgumentOutOfRangeException();
string workload = args.Length > 4 ? args[4] : "interop";
var (imports, body) = workload switch {
    "interop" => ("", "result = data[0] * 3 + n"),
    "json" => ("import json", """
        row = json.loads(json.dumps({"sensor": "测点", "reading": data[0], "offset": n}).encode())
        if row["sensor"] != "测点":
            raise AssertionError("JSON label changed")
        result = row["reading"] * 3 + row["offset"]
        """),
    "records" => ("import csv, datetime, re", """
        row = next(csv.reader([f'"unit,{n}",2024-02-29,{data[0]}']))
        if datetime.date.fromisoformat(row[1]).day != 29:
            raise AssertionError("invalid date")
        result = int(row[2]) * 3 + int(re.fullmatch(r"unit,([0-9]+)", row[0])[1])
        """),
    _ => throw new ArgumentException("Expected interop, json or records")
};
VerifyCacheIsolation();
var engines = new List<WeakReference>();
var stopwatch = Stopwatch.StartNew();
long peakManaged = 0, peakPrivate = 0;
int peakOld = 0;
for (int i = 0; i < batches; ++i) {
    engines.Add(RunBatch(i, size, workers, errorPeriod, imports, body));
    GC.Collect();
    GC.WaitForPendingFinalizers();
    long managed = GC.GetTotalMemory(true);
    using var process = Process.GetCurrentProcess();
    int retained = engines.Take(Math.Max(0, engines.Count - 32)).Count(r => r.IsAlive);
    peakManaged = Math.Max(peakManaged, managed);
    peakPrivate = Math.Max(peakPrivate, process.PrivateMemorySize64);
    peakOld = Math.Max(peakOld, retained);
    Console.WriteLine($"batch={i+1} calls={(i+1L)*size} managed={managed} private={process.PrivateMemorySize64} threads={process.Threads.Count} enginesAlive={engines.Count(r => r.IsAlive)} olderThan32={retained} elapsed={stopwatch.Elapsed}");
}

// A background rule compilation can finish during the last batch's collection.
GC.Collect();
GC.WaitForPendingFinalizers();
GC.Collect();
int[] survivingBatches = Enumerable.Range(1, batches).Where(i => engines[i - 1].IsAlive).ToArray();
int alive = survivingBatches.Length;
int old = survivingBatches.Count(i => i <= batches - 32);
Console.WriteLine($"afterFinalizers enginesAlive={alive} olderThan32={old}");
Console.WriteLine(JsonSerializer.Serialize(new {
    workload, batches, workers, errorPeriod, calls = (long)batches * size,
    peakManaged, peakPrivate, peakOld, alive, old, survivingBatches, elapsed = stopwatch.Elapsed
}));

[MethodImpl(MethodImplOptions.NoInlining)]
static WeakReference RunBatch(int batch, int size, int workers, int errorPeriod, string imports, string body) {
    var engine = Python.CreateEngine();
    try {
        // Initialize modules once per engine, then race the first script execution.
        if (imports.Length != 0) engine.Execute(imports);
        string errorCondition = errorPeriod == 0 ? "False" : $"n % {errorPeriod} == 0";
        var code = engine.CreateScriptSourceFromString($$"""
            if 'result' in globals():
                raise AssertionError('scope reused')
            if {{errorCondition}}:
                raise ValueError('bad row')
            {{imports}}
            {{body}}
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
