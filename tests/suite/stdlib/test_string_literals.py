# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, is_ironpython, run_test

import test.test_string_literals as test_string_literals


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test_string_literals, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            # IronPython 3.4's tokenizer reports warning locations and escape
            # categories rather than CPython's suggestion-oriented diagnostics.
            test_string_literals.TestLiterals("test_eval_bytes_invalid_escape"),
            test_string_literals.TestLiterals("test_eval_bytes_invalid_octal_escape"),
            test_string_literals.TestLiterals("test_eval_str_invalid_escape"),
            test_string_literals.TestLiterals("test_eval_str_invalid_octal_escape"),
            test_string_literals.TestLiterals("test_invalid_escape_locations_with_offset"),
        ]
        return generate_suite(tests, failing_tests, [])
    return tests


run_test(__name__)
