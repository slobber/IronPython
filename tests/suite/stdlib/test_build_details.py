# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

import unittest

from iptest import is_ironpython, generate_suite, run_test

import test.test_build_details


def _tests_of_type(tests, test_type):
    for test in tests:
        if isinstance(test, unittest.TestSuite):
            yield from _tests_of_type(test, test_type)
        elif isinstance(test, test_type):
            yield test


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_build_details, pattern=pattern)
    skip_tests = []
    if is_ironpython:
        # CPython 3.15's build-details.json describes native installation
        # artifacts, headers, pkg-config files and libpython.
        skip_tests.extend(_tests_of_type(
            tests, test.test_build_details.CPythonBuildDetailsTests))
    return generate_suite(tests, [], skip_tests)


run_test(__name__)
