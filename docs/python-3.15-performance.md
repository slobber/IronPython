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

## 2026-12-06 optimization checkpoint

The conversion and position-tracking changes below removed redundant source
scans and fixed several position bugs:

- The tokenizer now records absolute `ContentStart` offsets for f-strings.
  Previously, the offset was relative to the current tokenizer buffer, so
  f-string positions drifted after the buffer compacted on larger files.
- The parser now attaches exact source spans to the plain-string parts of
  implicit concatenations that also contain f-strings. The conversion layer can
  therefore trust `EndIndex` for ASCII sources and no longer rescans every
  string literal (`FindSingleStringLiteralEnd` is now only used for non-ASCII
  sources).
- UTF-8 end-column normalization is applied once. It previously ran twice for
  string constants in non-ASCII sources.
- `Node.IndexToLocation` uses an inline integer binary search instead of
  `Array.BinarySearch`.

Measured on the same Windows x64 host with `eng/scripts/compare-performance.ps1`:

| Workload | 3.4.2 | 3.15.2 | Ratio |
| --- | ---: | ---: | ---: |
| `ast_parse_argparse` (default tiering) | 3.2-3.3 ms | 3.9-8.8 ms | 1.2-2.0x |
| `compile_argparse` (default tiering) | 4.2-4.3 ms | 4.7-4.9 ms | 1.0-1.15x |
| `cold_compile_argparse` | 7.7-7.9 ms | 16.5-17.8 ms | 2.1-2.3x |
| `integer_loop` | 55-62 ms | 50-55 ms | 0.87-1.0x |
| `function_calls` | 18-21 ms | 22-24 ms | 1.16-1.24x |

With tiered compilation disabled (steady-state code), `ast_parse_argparse` and
`compile_argparse` are within roughly 5-10% of 3.4.2, so the remaining gap is
startup and tiering behavior rather than the algorithm:

- Tier-0 (QuickJit) conversion code is about 2.3x slower than tier-1 code
  (harness: ~9.0 ms/op versus ~3.8 ms/op). The default 20-warmup comparison
  window still samples tier-0 or partially promoted code, which explains the
  wide `ast_parse_argparse` range.
- `cold_compile_argparse` is dominated by first-use JIT of the parser
  (5-13 ms) and binder (about 2 ms) for the new compiler.
- A fresh `ipy -c pass` process spends roughly 30% of its ~1.3 s main-thread
  time bootstrapping `importlib` (`_bootstrap.py` and
  `_bootstrap_external.py` are compiled and executed by
  `PythonContext.BootstrapImportLib`). 3.4.2 does not execute the 3.15
  `_bootstrap_external` module, so its startup is about 1.0 s.

Recommended follow-up work:

1. Publish the console with ReadyToRun (`make.ps1 readytorun`). A local R2R
   publish reduced cold-compile samples to about 12-15 ms and the string-heavy
   synthetic parse workload from about 3.0 ms to 1.8 ms.
2. Reduce importlib bootstrap cost, for example by caching the compiled
   bootstrap modules or bootstrapping importlib lazily.
3. Normalize non-ASCII column offsets to UTF-8 byte columns for all nodes (not
   just string constants) and align unary-minus constant folding with CPython.

As a correctness side effect, comparing `Constant` node positions against
CPython on 282 standard-library files reduced mismatching files from 138 to
12.
