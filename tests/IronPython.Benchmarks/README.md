# IronPython performance benchmarks

This project is the reproducible performance baseline for IronPython.

## Corpus

The parser comparison uses the original Python files from the `v3.4.2` tag:

- `argparse.py`
- `collections/__init__.py`
- `inspect.py`
- `json/encoder.py`
- `textwrap.py`
- `typing.py`

They are loaded with `git show` during benchmark setup and are not copied into
the repository. `Corpus/all_syntax.py` covers common Python 3.4 grammar
constructs that the standard-library files do not emphasize.

Run the corpus smoke check after cloning:

```powershell
dotnet run --project tests/IronPython.Benchmarks -c Release -f net10.0 -- corpus-smoke
```

Run a low-overhead stopwatch profile for one corpus file:

```powershell
dotnet run --project tests/IronPython.Benchmarks -c Release -f net10.0 -- parser-profile argparse.py 1000
```

## Benchmarks

Run the complete in-process suite:

```powershell
dotnet run --project tests/IronPython.Benchmarks -c Release -f net10.0 -- --job short
```

Run only parser and compilation benchmarks:

```powershell
dotnet run --project tests/IronPython.Benchmarks -c Release -f net10.0 -- --job short --filter "*ParserBenchmarks*|*CompilationBenchmarks*"
```

Run the public `ast.parse`, `compile`, and execution workloads:

```powershell
dotnet run --project tests/IronPython.Benchmarks -c Release -f net10.0 -- --job short --filter "*PublicApiBenchmarks*"
```

The public API suite covers `argparse.py`, `all_syntax.py`, and `inspect.py`.
The parser and compilation suites use the Python 3.4.2 corpus described above,
so the same commands can be run against the 3.4.2 baseline branch.

As a local regression checkpoint on Windows 11 x64 with .NET 10
(`ShortRun`, not a release threshold):

| Workload | Result |
| --- | ---: |
| `ParserBenchmarks.ParseArgparse` | about 2.26 ms, 1.7 MB |
| `ParserBenchmarks.ParseCollections` | about 0.62 ms, 0.7 MB |
| `ParserBenchmarks.ParseInspect` | about 1.50 ms, 1.3 MB |
| `ParserBenchmarks.ParseJsonEncoder` | about 4.12 ms, 2.4 MB |
| `ParserBenchmarks.ParseTextwrap` | about 0.16 ms, 0.2 MB |
| `ParserBenchmarks.ParseTyping` | about 1.24 ms, 1.2 MB |
| `ParserBenchmarks.ParseAllSyntax` | about 0.85 ms, 0.6 MB |
| `CompilationBenchmarks.CompileArgparse` | about 3.58 ms, 22.5 MB |
| `CompilationBenchmarks.CompileAllSyntax` | about 1.07 ms, 6.5 MB |
| `ExecutionBenchmarks.FunctionCalls` | about 25 ms, 9.1 MB |
| `ExecutionBenchmarks.StarCalls` | about 13 ms, 4.6 MB |
| `ExecutionBenchmarks.IntegerLoop` | about 75 ms, 34.1 MB |

Run the suite on the target machine before comparing changes.

Cold-start samples launch a fresh `ipy.dll` process for every sample:

```powershell
dotnet run --project tests/IronPython.Benchmarks -c Release -f net10.0 -- cold-start --command "pass"
dotnet run --project tests/IronPython.Benchmarks -c Release -f net10.0 -- cold-start --command "import json"
```

The primary acceptance target is `net10.0`. `net11.0` is a regression guard.

## GitHub Actions comparison

`.github/workflows/performance.yml` builds the current branch and `v3.4.2` on
Windows x64/ARM64, Linux x64/ARM64, and macOS ARM64. It runs the same
`ast.parse`, `compile`, cold-compile, integer-loop, and function-call workloads
in each interpreter and uploads per-runner Markdown and JSON comparisons. The
workflow runs manually and for the `3.15.2-alpha.2` release tag.

The comparison separates three parsing/compilation measurements:

- `ast_parse_argparse` measures Python's `ast.parse` after warmup.
- `compile_argparse` measures the full Python `compile()` path after warmup.
- `cold_compile_argparse` measures the first `compile()` call in a fresh
  interpreter process.

Steady-state measurements use multiple operations per sample so timer overhead
and tiered JIT startup do not dominate the result. Each workload also takes the
median of three fresh interpreter processes to reduce runner-level noise. Do
not compare a warm `ParserBenchmarks` result directly with the cold-compile
duration, and do not describe the complete `compile()` path as parser-only
performance.
