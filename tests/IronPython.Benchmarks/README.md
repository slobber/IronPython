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

As a local regression checkpoint on Windows 11 x64 with .NET 10:

| Workload | Result |
| --- | ---: |
| `ast.parse(argparse.py)` | about 7.2 ms, 4.3 MB |
| `ast.parse(all_syntax.py)` | about 2.0 ms, 1.1 MB |
| `ast.parse(inspect.py)` | about 10.6 ms, 3.9 MB |
| `compile(argparse.py)` | about 6.6 ms, 3.9 MB |
| `compile(all_syntax.py)` | about 2.3 ms, 0.8 MB |
| `compile(inspect.py)` | about 6.9 ms, 3.7 MB |
| 200,000 Python function calls | about 27-31 ms, 9.1 MB |

These are `ShortRun`/`MediumRun` reference values, not release thresholds.
Run the suite on the target machine before comparing changes.

Cold-start samples launch a fresh `ipy.dll` process for every sample:

```powershell
dotnet run --project tests/IronPython.Benchmarks -c Release -f net10.0 -- cold-start --command "pass"
dotnet run --project tests/IronPython.Benchmarks -c Release -f net10.0 -- cold-start --command "import json"
```

The primary acceptance target is `net10.0`. `net11.0` is a regression guard.
