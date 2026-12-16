# Python 3.15 compatibility

CyberStone.IronPython targets CPython 3.15.2 language and standard-library
semantics on supported .NET runtimes.

## Version fields

The two version fields intentionally describe different things:

- `sys.version_info` is the Python language version:
  `(3, 15, 2, "final", 0)`.
- `sys.implementation.version` is the IronPython product version. During
  development this is `3.15.2-alpha.2`.

Tooling that selects Python syntax or standard-library behavior should use
`sys.version_info`. Tooling that reports the implementation build should use
`sys.implementation.version`.

## C extensions

CPython C extension modules are not supported. The CPython C API, extension ABI,
reference-count timing, GIL implementation, and CPython object layouts are
outside the product boundary.

Pure-Python packages remain supported when they only depend on Python-level
interfaces available in IronPython and its standard library. Packages with
compiled extension modules need a managed replacement or a .NET interop layer.

## Text and encoding

IronPython deliberately does not use UTF-8 as its in-memory character
representation:

- Python `str` values are .NET `System.String` values and are represented as
  UTF-16. A non-BMP code point is therefore exposed as two surrogate code
  units, while still encoding to the corresponding UTF-8 scalar value.
- Python source files default to UTF-8, as in Python 3. In addition to the
  standard PEP 263 declarations and UTF-8 BOM, IronPython accepts UTF-16LE,
  UTF-16BE, UTF-32LE, and UTF-32BE BOMs.
- On Windows, the default filesystem encoding remains the locale-dependent
  `mbcs` encoding with the `surrogatepass` error handler. `-X utf8` selects
  UTF-8 for filesystem and operating-system interfaces. On Unix, the
  filesystem encoding is UTF-8 with `surrogateescape`.

This differs from CPython 3.15 on Windows, where PEP 686 makes UTF-8 the
default. CPython-derived tests that require the CPython Windows default are
launched in UTF-8 mode by the test host instead of changing IronPython's
process-wide default.

## Numerical packages

NumPy, SciPy, and Matplotlib are not supported as CPython extension modules.
The supported numerical path for managed code is NumSharp together with direct
.NET interop. NumSharp is not a drop-in implementation of every NumPy API or
dtype behavior; tests must target the NumSharp API that an application uses.

## Supported products

- .NET 10 and .NET 11
- Windows x64 and arm64
- Linux x64 and arm64
- macOS arm64

x86, macOS x64, .NET Framework, and older .NET product targets are not
supported.
