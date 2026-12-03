# Design: Python 3.15 compiler front end and runtime baseline

## Design Decisions

### D001: Final-state compatibility

The implementation targets CPython 3.15.2 behavior directly. CPython release
history is represented in a traceability matrix but does not determine
implementation order.

### D002: One semantic target

The product exposes only Python 3.15 semantics. Temporary internal parser
selection switches are permitted during migration and must be removed at
cutover.

### D003: Pinned baseline

CPython behavior, standard library, and tests are pinned to `v3.15.2`.
No grammar or ASDL artifact is required by the product build.

### D004: Pyright-aligned handwritten parser

The official IronPython `main` parser remains the production parser. Modern
grammar behavior is ported from Pyright's current recursive-descent parser,
including Python 3.15 version gates, expression precedence, match patterns,
PEP 695 nodes, and f-string/t-string tokenization.

Ports are organized by Pyright parser method and accompanied by CPython
3.15.2 positive and negative parser tests.

### D005: Hand-written tokenizer

The tokenizer is a dedicated state machine.
It supports indentation, encoding declarations, soft keywords, exact source
spans, incomplete interactive input, and nested f-string/t-string tokens.

### D006: Compiler AST ownership

The compiler AST remains the semantic source of truth and retains binding and
DLR lowering responsibilities. Public `ast` behavior is implemented by
extending the existing `_ast` bridge, without an ASDL-generated intermediate
tree.

### D007: Stable parser facade

The existing `IronPython.Compiler.Parser` class remains the migration seam.
Its public entry points, `ParserSink` behavior, and interactive parsing
contract remain stable while its internals are replaced.

### D008: Single front end

There is one production tokenizer and one production parser. Migration work is
committed in independently testable syntax slices; no parser selector or PEG
fallback is retained.

### D009: Differential migration oracle

For accepted 3.4-compatible inputs, compare:

1. old parser behavior
2. CPython 3.4.10 behavior
3. new parser behavior

CPython decides correct behavior. The old parser only helps localize regressions.
All differences are classified as an intentional post-3.4 change or a bug.

### D011: Runtime implementation boundary

Public Python APIs must work, but CPython's implementation mechanics are not
emulated. IronPython uses .NET GC, tasks, threads, and platform services.

### D012: Standard library ownership

The standard library is maintained in the sibling repository
`IronPython.StdLib`. Main-repository builds consume a pinned revision
from that repository. Local Python patches are explicit and reviewable.

### D013: Platform baseline

- `net10.0` and `net11.0`
- Windows x64 and arm64
- Linux x64 and arm64
- macOS arm64

No x86 and no Intel macOS product support.

### D014: Version and package identity

- Python language version metadata and .NET product version are separate.
- `sys.version_info` reports `3.15.2 final`.
- `sys.implementation.version` reports the CyberStone.IronPython product version.
- Main NuGet package: `CyberStone.IronPython`
- Standard-library package: `CyberStone.IronPython.StdLib`
- Console tool package: `CyberStone.IronPython.Console`
- Namespaces and assembly names retain `IronPython`.

## Target Architecture

```text
Source
  -> hand-written tokenizer
  -> Pyright-aligned handwritten parser
  -> compiler AST
  -> binding and DLR lowering
  -> .NET execution

CPython 3.15.2 + Pyright parser
  -> differential syntax tests
  -> C# parser and tokenizer changes
```

The public seam exposed to existing callers is:

```text
IronPython.Compiler.Parser
  CreateParser(...)
  ParseFile(...)
  ParseInteractiveCode(...)
```

## Dependency Graph

The critical path is:

1. TFM/version/build baseline
2. standard-library pin
3. Pyright-aligned parser and tokenizer slices
4. compiler AST, `_ast` bridge, and diagnostics
5. annotation/type-parameter model
6. exception-group and async runtime model
7. import system and remaining object-model changes
8. standard-library and native-module implementations
9. conformance and packaging closure

## Testing Strategy

- Parser facade tests: parse modes, error recovery, incomplete input, source
  spans, and AST shape.
- Pyright/CPython differential tests for every syntax slice.
- CPython 3.15.2 conformance tests: primary release gate.
- Differential tests against pinned CPython 3.15.2: behavior localization.
- Legacy 3.4 corpus: migration diagnostics only.
- IronPython integration tests: CLR interop, hosting, debugging, and extensions.
- Platform matrix: Windows/Linux x64+arm64 and macOS arm64.

## Completion Rules

- No unclassified failing or skipped in-scope CPython test.
- Every waiver records category, owner, reason, linked issue, and review date.
- Both `net10.0` and `net11.0` pass on every required platform.
- The old parser and all obsolete TFM/package paths are removed.

## Risks

- Public AST lowering can become a second implicit parser if not kept narrow.
- Annotation semantics span parser, scopes, object metadata, typing, inspect,
  pickle, and module import behavior.
- Exception groups can leak into generator, async, traceback, and debugger
  contracts.
- Standard-library native replacements vary by platform and architecture.
