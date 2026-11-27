# Python 3.15.2 Pyright-aligned migration

## Baseline

| Component | Revision |
| --- | --- |
| IronPython baseline | `IronLanguages/ironpython3` `main` at `f42c5dd5d89242e5ae82e30b2866e6fc267606f6` |
| Parser reference | `microsoft/pyright` `main` at `2981f9f1ce41be5c15667da1f7a3cfda4f245089` |
| Python target | CPython `v3.15.2` at `a4ed3466611d5941876ff91610601eb29543a5ff` |

The migration starts from the official IronPython `main` branch rather than
the last `v3.4.2` release. It keeps the handwritten compiler AST and runtime
lowering path. No PEG grammar, parser generator, ASDL input, or Node/Pyright
runtime dependency is introduced.

## Architecture

```text
source
  -> IronPython Tokenizer
  -> handwritten Parser
  -> IronPython compiler AST
  -> DLR lowering
  -> execution
```

Pyright is a behavioral and structural reference:

- precedence methods are ported in the same order as `parser.ts`;
- diagnostics are checked against the corresponding Pyright parser path;
- literal and f/t-string handling follows the current Pyright tokenizer;
- every accepted syntax form has a CPython 3.15.2 oracle test.

The public `Parser` facade remains the integration seam so hosting,
`ParserSink`, interactive input, and compiler consumers do not depend on new
internal parser types.

## Pyright mapping

| Pyright | IronPython target |
| --- | --- |
| `_parseStatement` | `Parser.ParseStmt` |
| `_parseSuite` / `_parseSuiteContents` | `Parser.ParseSuite` |
| `_parseAsyncStatement` | `Parser.ParseAsyncStmt` |
| `_parseTypeAliasStatement` | new `Parser.ParseTypeAliasStmt` |
| `_parseMatchStatement` | new `Parser.ParseMatchStmt` |
| `_parseDecorated` / `_parseDecorator` | `Parser.ParseDecorated` / `ParseDecorators` |
| `_parseFunctionDef` / `_parseVarArgsList` | `Parser.ParseFuncDef` / `ParseParameterList` |
| `_parseClassDef` | `Parser.ParseClassDef` |
| `_parseForStatement` | `Parser.ParseForStmt` / `ParseAsyncForStmt` |
| `_parseTryStatement` | `Parser.ParseTryStatement` |
| `_parseWithStatement` | `Parser.ParseWithStmt` |
| `_parseAssignmentExpression` | named-expression path around `Parser.ParseNamedExprTest` |
| `_parseTestOrStarExpressionList` | expression-list and starred-list parsing |
| `_parseSubscriptList` | `Parser.ParseSubscriptList` |
| `_parseFStringReplacementField` | f/t-string literal parser |

## Delivery phases

### Phase 0: Clean baseline

- Build official IronPython `main`.
- Pin the exact official and Pyright revisions above.
- Add parser regression tests without changing runtime semantics.

### Phase 1: Pyright-aligned core expressions

- arbitrary decorator expressions;
- starred expressions in assignment, return, `for`, and subscripts;
- same precedence and delimiters as Pyright;
- exact syntax errors for invalid starred forms.

### Phase 2: 3.10 structural pattern matching and 3.12 type syntax

- `match` subject and case parsing;
- all pattern forms, duplicate and irrefutable-case diagnostics;
- `type` aliases and PEP 695 type parameters;
- compiler AST and lowering support for new statement kinds.

### Phase 3: 3.11-3.14 statements and annotations

- exception groups and bracketless exception lists;
- parenthesized context managers;
- annotation scopes and PEP 649/749 evaluation hooks;
- type-parameter defaults and lazy imports.

### Phase 4: 3.15 lexical and literal surface

- f-string grammar aligned with Pyright;
- t-strings and interpolation metadata;
- 3.15 PEP 758 `except`/`except*` unparenthesized forms;
- Unicode identifier and source-position parity.

### Phase 5: Runtime and conformance closure

- CPython 3.15.2 AST and parser tests;
- syntax-warning filtering;
- `compile`, `ast.parse`, and `feature_version` parity;
- unsupported CPython implementation details remain explicit waivers.

## Test strategy

- Every parser slice adds positive and negative cases from CPython 3.15.2.
- Each syntax addition has a Pyright parser reference path recorded in the
  test name or implementation comment.
- AST shape is compared through `ast.dump(..., include_attributes=True)`.
- Runtime tests execute the generated compiler AST.
- Existing IronPython regression tests run for both `net10.0` and `net11.0`.

## Rules

- Do not reintroduce PEG or a parser generator.
- Do not derive the parser from ASDL.
- Do not expose new parser implementation types through the stable facade.
- Do not mark a version capability complete from parse-only coverage.
- Do not add a feature to the target version without its runtime/lowering path.
