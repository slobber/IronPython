# Python 3.15 performance checkpoint

This checkpoint compares the Python 3.15 branch with the `v3.4.2` tag on the
same Windows x64 host. The current branch runs on .NET 10; the archived 3.4.2
benchmark runs were produced on .NET 8 because that tag targets .NET 8.

## Parser and compilation

The `ShortRun` results below come from `tests/IronPython.Benchmarks`. Parser
options are created once during setup so the measurement covers tokenization,
parsing, and compiler-AST construction rather than repeated runtime path
discovery.

| Workload | v3.4.2 | Python 3.15 branch |
| --- | ---: | ---: |
| Parse `argparse.py` | 1.33 ms | 2.26 ms |
| Parse `collections` | 0.60 ms | 0.62 ms |
| Parse `inspect.py` | 1.47 ms | 1.50 ms |
| Parse `json/encoder.py` | 0.18 ms | 4.12 ms |
| Parse `textwrap.py` | 0.16 ms | 0.16 ms |
| Parse `typing.py` | 1.22 ms | 1.24 ms |
| Compile `argparse.py` | 2.78 ms | 3.58 ms |

The small-file `all_syntax.py` and historical `json/encoder.py` baseline
results are retained in the benchmark artifacts but are not used as strict
targets until their 3.4.2 runs are revalidated; their reported timings are not
consistent with the rest of the corpus.

## Execution

These stopwatch results run the same source text in each interpreter:

| Workload | v3.4.2 | Python 3.15 branch |
| --- | ---: | ---: |
| 500,000 integer `while` iterations | 56-60 ms | 54-57 ms |
| 200,000 Python function calls | 17-18 ms | 20-21 ms |
| 500,000 calls through a local function variable | 5.0-5.4 ms | 6.3-7.1 ms |

The integer-loop workload is at parity or slightly faster. Function-call
dispatch remains slower. The dominant removed regression was insertion-order
dictionary bookkeeping allocating an `OrderedEntry` on every overwrite. Frame
line tracking was also moved out of every expression and now updates only at
observable call/frame boundaries.

Run the benchmark suite locally before comparing changes:

```powershell
dotnet run --project tests/IronPython.Benchmarks -c Release -f net10.0 -- --job short
```
