# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, is_ironpython, run_test

import test.test_xml as test_xml


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test_xml, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            # .NET Regex represents supplementary Unicode ranges with UTF-16
            # code units rather than CPython's code-point ranges.
            test_xml.TestUtils("test_is_valid_name"),
            test_xml.TestUtils("test_is_valid_text"),
        ]
        return generate_suite(tests, failing_tests, [])
    return tests


run_test(__name__)
