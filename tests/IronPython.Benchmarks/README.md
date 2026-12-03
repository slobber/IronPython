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

Cold-start samples launch a fresh `ipy.dll` process for every sample:

```powershell
dotnet run --project tests/IronPython.Benchmarks -c Release -f net10.0 -- cold-start --command "pass"
dotnet run --project tests/IronPython.Benchmarks -c Release -f net10.0 -- cold-start --command "import json"
```

The primary acceptance target is `net10.0`. `net11.0` is a regression guard.
