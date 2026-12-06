# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, is_ironpython, run_test

import test.test_unparse as test_unparse


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test_unparse, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            # AST round-tripping preserves IronPython's handwritten parser and
            # UTF-16 string representation instead of CPython source spans,
            # parenthesization cosmetics, and ast.Constant coalescing.
            test_unparse.CosmeticTestCase("test_backslash_in_format_spec"),
            test_unparse.CosmeticTestCase("test_docstrings"),
            test_unparse.CosmeticTestCase("test_fstrings"),
            test_unparse.CosmeticTestCase("test_simple_expressions_parens"),
            test_unparse.DirectoryTestCase("test_files"),
        ]
        return generate_suite(tests, failing_tests, [])
    return tests


run_test(__name__)
