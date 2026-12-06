# Python 3.15 bootstrap patches

These patches exist only to exercise the CPython 3.15.2 standard library before
the replacement parser and runtime features are complete. Each item must be
removed when its permanent implementation lands.

| Patch | Reason | Replacement | Upstream relation | Owner | Status | Review |
|---|---|---|---|---|---|---|
| `lib/site.py`: eager imports | Avoid 3.15 lazy-import syntax during startup | Native lazy imports | Diverges from CPython 3.15 `Lib/site.py` | CyberStone maintainers | Removed | 2026-12-31 |
| `lib/site.py`: parenthesized `except` | Avoid 3.14 bracketless `except` | New parser support | Diverges from CPython 3.15 `Lib/site.py` | CyberStone maintainers | Removed | 2026-12-31 |
| `lib/site.py`: temporary `frozendict` | Satisfy startup imports | Native `frozendict` | Diverges from CPython 3.15 `Lib/site.py` | CyberStone maintainers | Removed | 2026-12-31 |
| `lib/site.py`: temporary `sentinel` | Satisfy `functools` startup | Native PEP 661 sentinel | Diverges from CPython 3.15 `Lib/site.py` | CyberStone maintainers | Removed | 2026-12-31 |
| `lib/types.py`: fallback `GenericAlias` | Allow stdlib imports | Native PEP 585 generic alias | Diverges from CPython 3.15 `Lib/types.py` | CyberStone maintainers | Removed | 2026-12-31 |
| `lib/types.py`: fallback `UnionType` | Allow stdlib imports | Native PEP 604 union type | Diverges from CPython 3.15 `Lib/types.py` | CyberStone maintainers | Removed | 2026-12-31 |
| `lib/_collections_abc.py`: fallback generic alias | Avoid `list[int]` at import | Native generic alias | Diverges from CPython 3.15 `Lib/_collections_abc.py` | CyberStone maintainers | Removed | 2026-12-31 |
| `lib/_collections_abc.py`: optional mapping registrations | Avoid missing 3.15 mapping types | Native mapping types | Diverges from CPython 3.15 `Lib/_collections_abc.py` | CyberStone maintainers | Removed | 2026-12-31 |
| `lib/collections/__init__.py`: temporary `frozendict` | Avoid startup `NameError` | Native `frozendict` | Diverges from CPython 3.15 `Lib/collections/__init__.py` | CyberStone maintainers | Removed | 2026-12-31 |
| `lib/copy.py`: temporary `frozendict` | Avoid copy-table initialization failure | Native `frozendict` | Diverges from CPython 3.15 `Lib/copy.py` | CyberStone maintainers | Removed | 2026-12-31 |
| `lib/copyreg.py`: fallback union type | Avoid `int | str` construction failure | Native `UnionType` | Diverges from CPython 3.15 `Lib/copyreg.py` | CyberStone maintainers | Removed | 2026-12-31 |
| `lib/ast.py`: tolerate immutable `_ast.Tuple` | Avoid dynamic `dims` property installation failure | CLR-backed AST compatibility adapter | IronPython host integration | CyberStone maintainers | Retained | 2026-12-31 |
| `lib/ast.py`: schema-backed dump metadata | Read field metadata from instances because managed AST schemas expose class properties as descriptors | CLR-backed AST compatibility adapter | IronPython host integration | CyberStone maintainers | Retained | 2026-12-31 |
| `lib/enum.py`: explicit `FlagBoundary` members | Python class objects currently do not dispatch metaclass `__iter__` during unpacking | General PythonType iteration through the metaclass protocol | Diverges from CPython 3.15 `Lib/enum.py` | CyberStone maintainers | Removed | 2026-12-31 |
| `lib/_typing.py`: managed primitives | CPython exposes `_typing` through its native accelerator | Managed `_typing` type-parameter and alias runtime, including `TypeAliasType.__qualname__`, `__module__`, `__parameters__`, and parameter validation | IronPython managed replacement | CyberStone maintainers | Retained | 2026-12-31 |
| `lib/unittest/case.py`: CLR exception instance matching | A CLR exception wrapped as a Python exception retains its original CLR type through `clsException`, so `exc_type` is not enough to validate `assertRaises` | Preserve the concrete CLR exception identity in Python exception matching | IronPython host integration | CyberStone maintainers | Retained | 2026-12-31 |
| `lib/types.py`: slot descriptor discovery | IronPython implements `member_descriptor` through managed slot descriptors rather than function attributes | Derive the alias from a managed slotted class | IronPython host integration | CyberStone maintainers | Retained | 2026-12-31 |
| `Parser.cs`: eager `lazy import` lowering | Allow the legacy parser to read 3.15 stdlib | Generated 3.15 parser and lazy import runtime | Main-repository migration shim | CyberStone maintainers | Removed | 2026-12-31 |

The patches are not compatibility claims and must not be used as expected
behavior in conformance tests.

Rows marked `Retained` are permanent host-integration implementations, not
startup workarounds: they adapt CLR-backed AST classes and provide the managed
`_typing` module where CPython uses a native extension. All other rows were
removed after their parser or runtime replacement landed.
