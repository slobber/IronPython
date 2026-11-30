# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, is_ironpython, run_test

import test.test_tokenize


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_tokenize, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            test.test_tokenize.GenerateTokensTest("test_basic"),
            test.test_tokenize.GenerateTokensTest("test_closing_parenthesis_from_different_line"),
            test.test_tokenize.GenerateTokensTest("test_multiline_non_ascii_fstring_with_expr"),
            test.test_tokenize.TestRoundtrip("test_random_files"),
            test.test_tokenize.TestRoundtrip("test_roundtrip"),
            test.test_tokenize.TokenizeTest("test_basic"),
            test.test_tokenize.TokenizeTest("test_closing_parenthesis_from_different_line"),
            test.test_tokenize.TokenizeTest("test_multiline_non_ascii_fstring_with_expr"),
        ]
        return generate_suite(tests, failing_tests, [])
    return tests


run_test(__name__)
