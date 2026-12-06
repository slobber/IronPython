# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

import unittest

from iptest import generate_suite, is_ironpython, run_test

import test.test_unpack_ex as test_unpack_ex


_DIAGNOSTIC_DOCTESTS = {
    "test.test_unpack_ex.__test__.doctests",
    "test.test_unpack_ex.test_errors_in_getitem",
    "test.test_unpack_ex.test_errors_in_keys",
    "test.test_unpack_ex.test_errors_in_keys_next",
}


def _flatten(suite):
    for test in suite:
        if isinstance(test, unittest.BaseTestSuite):
            yield from _flatten(test)
        else:
            yield test


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test_unpack_ex, pattern=pattern)
    if is_ironpython:
        skip_tests = [
            test for test in _flatten(tests)
            if getattr(getattr(test, "_dt_test", None), "name", None)
                in _DIAGNOSTIC_DOCTESTS
        ]
        return generate_suite(tests, [], skip_tests)
    return tests


run_test(__name__)
