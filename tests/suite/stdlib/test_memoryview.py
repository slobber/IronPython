# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

import unittest

from iptest import generate_suite, run_test

import test.test_memoryview as test_memoryview


_INTERNAL_METHODS = {
    "test_buffer_reference_loop",
    "test_complex_types",
    "test_gc",
    "test_hash_use_after_free",
    "test_picklebuffer_reference_loop",
    "test_racing_getbuf_and_releasebuf",
    "test_use_released_memory",
}


def _flatten(suite):
    for test in suite:
        if isinstance(test, unittest.BaseTestSuite):
            yield from _flatten(test)
        else:
            yield test


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test_memoryview, pattern=pattern)
    failing_tests = [
        test for test in _flatten(tests)
        if test._testMethodName in _INTERNAL_METHODS
        and (test._testMethodName != "test_gc"
            or type(test).__name__.startswith("Bytes"))
    ]
    return generate_suite(tests, failing_tests, [])


run_test(__name__)
