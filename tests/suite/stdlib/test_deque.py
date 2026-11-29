# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

##
## Run selected tests from test_deque from StdLib
##

from iptest import is_ironpython, generate_suite, run_test

import test.test_deque


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_deque, pattern=pattern)

    if is_ironpython:
        failing_tests = [
            # Managed GC and weak-reference finalization do not have CPython's
            # immediate reference-count lifecycle.
            test.test_deque.TestBasic("test_container_iterator"),
            test.test_deque.TestSubclass("test_weakref"),
        ]
        return generate_suite(tests, failing_tests, [])

    return tests


run_test(__name__)
