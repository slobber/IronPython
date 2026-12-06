# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, is_ironpython, run_test

import test.test_tstring


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_tstring, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            test.test_tstring.TestTString("test_interpolation_expression_with_reconstructed_metadata"),
            test.test_tstring.TestTString("test_syntax_errors"),
        ]
        return generate_suite(tests, failing_tests, [])
    return tests


run_test(__name__)
