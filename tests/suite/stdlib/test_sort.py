# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, is_ironpython, run_test

import test.test_sort


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_sort, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            # Managed GC does not provide CPython refcount timing in sort keys.
            test.test_sort.TestDecorateSortUndecorate("test_key_with_mutating_del"),
        ]
        return generate_suite(tests, failing_tests, [])
    return tests


run_test(__name__)
