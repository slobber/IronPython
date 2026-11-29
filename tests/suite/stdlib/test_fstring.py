# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import is_ironpython, generate_suite, run_test

import test.test_fstring


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_fstring, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            # The managed launcher contributes one additional diagnostic line
            # around the parser's recursion warning.
            test.test_fstring.TestCase(
                "test_syntax_warning_infinite_recursion_in_file"),
        ]
        return generate_suite(tests, failing_tests, [])
    return tests


run_test(__name__)
