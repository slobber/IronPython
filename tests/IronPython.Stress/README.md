# Embedded runtime stress test

Run from the IronPython checkout after initializing both submodules.

```powershell
dotnet build tests/IronPython.Stress -c Release -f net10.0
dotnet tests/IronPython.Stress/bin/Release/net10.0/IronPython.Stress.dll 100 256 16
dotnet tests/IronPython.Stress/bin/Release/net10.0/IronPython.Stress.dll 900 50000 8
```

The positional arguments set engine count, calls per engine and maximum parallelism.
An optional fourth argument sets the interval between expected exceptions.
Use 0 for a run without Python exceptions or 10 for the default workload.
The default is 20 engines with 50,000 calls each and up to 8 workers.
The fifth argument selects the workload. `interop` uses a .NET array, `json`
round-trips UTF-8 sensor readings, and `records` parses quoted CSV fields,
an ISO date and a regular expression. The latter two import their modules
before the first parallel invocation.

Run the same profiles as GitHub Actions from the checkout root after building
the stress host. The script selects the checked-out standard library.

```powershell
./eng/scripts/test-engine-load.ps1 -Framework net10.0
./eng/scripts/test-engine-load.ps1 -Framework net10.0 -Long
```

The short profile exercises all three workloads. Only interop runs more than
32 batches in that profile. The long profile runs each workload with expected
exceptions on eight workers and without exceptions on sixteen workers.
Each row runs in a fresh process. The Engine retention workflow runs weekly
on Sunday at 02:17 UTC and on manual dispatch. Per-batch logs and
`summary.json` under `bin/retention/<framework>` are kept as artifacts for
60 days. Compare the same OS, framework, workload, worker count and error
period across runs.

Each batch starts a new engine, compiles one script and immediately drives it from
parallel workers with separate scopes. By default, one in ten calls must throw the expected
exception. Other calls must see the correct .NET array and return the expected
value. Do not warm the script before starting the workers. The first invocation
can expose a race where the delegate is visible before the traceback metadata.

The startup check also verifies that regex objects and cache purges are isolated
between engines. Every batch shuts the runtime down and forces collection.
The log reports managed and process-private bytes, process thread count, live
engine weak references, and how many of those references predate the latest
32 batches. The final JSON line records the counts and one-based surviving
batch numbers after another collection and finalizer drain. Peak memory is
the maximum of the samples taken after each batch's collection. A result
mismatch fails the job. Engines still alive beyond 32 batches produce a
warning so that bounded retention can be distinguished from continued growth. A nonzero sample does not establish
a leak. The run includes forced GC and engine startup, so it is unsuitable for
timing steady-state script invocation.

## Library measurements

```powershell
dotnet build src/executables/IronPython.Console -c Release -f net10.0
bin/Release/net10.0/ipy.exe tests/suite/test_runtime_protocols.py
bin/Release/net10.0/ipy.exe eng/scripts/benchmark_runtime.py
```

Run both builds from the same working directory with their corresponding
standard libraries. The library script reports the median of 15 measurements
after 10 warmups. Allocation counts use the current managed thread and include
the measurement overhead. Filesystem timings depend on the host and cache state.
