# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import is_ironpython, generate_suite, run_test

import test.test_format


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_format, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            # Legacy percent-format diagnostics differ in their wording while
            # accepting and rejecting the same format strings.
            test.test_format.FormatTest("test_bytes_and_bytearray_format"),
            test.test_format.FormatTest("test_common_format"),
            test.test_format.FormatTest("test_str_format"),
        ]
        return generate_suite(tests, failing_tests, [])
    return tests


run_test(__name__)
