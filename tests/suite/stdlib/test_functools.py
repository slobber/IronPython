# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

##
## Run selected tests from test_functools from StdLib
##

import sys

from iptest import is_ironpython, generate_suite, run_test, is_mono

import test.test_functools

def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_functools, pattern=pattern)

    if is_ironpython:
        failing_tests = [
            test.test_functools.TestLRUC('test_lru_recursion'), # managed stack depth differs from CPython
        ]

        skip_tests = []
        if sys.version_info >= (3, 6):
            skip_tests += [
                test.test_functools.TestLRUC('test_kwargs_order'), # intermittent failures - https://github.com/IronLanguages/ironpython3/issues/1460
                test.test_functools.TestLRUC('test_lru_cache_threaded2'), # intermittent failures
                test.test_functools.TestLRUC('test_lru_cache_threaded3'), # intermittent failures
                test.test_functools.TestLRUPy('test_kwargs_order'), # intermittent failures - https://github.com/IronLanguages/ironpython3/issues/1460
                test.test_functools.TestLRUPy('test_lru_cache_threaded2'), # intermittent failures
                test.test_functools.TestLRUPy('test_lru_cache_threaded3'), # intermittent failures
                test.test_functools.TestPartialC('test_recursive_pickle'), # StackOverflowException
                test.test_functools.TestPartialCSubclass('test_recursive_pickle'), # StackOverflowException
                test.test_functools.TestPartialPy('test_recursive_pickle'), #  # StackOverflowException
                test.test_functools.TestPartialPySubclass('test_recursive_pickle'), # StackOverflowException
            ]
        if is_mono:
            skip_tests += [
                test.test_functools.TestPartialC('test_weakref'),
                test.test_functools.TestPartialCSubclass('test_weakref'),
                test.test_functools.TestPartialPy('test_weakref'),
            ]
            if sys.version_info >= (3, 6):
                skip_tests += [
                    test.test_functools.TestPartialPySubclass('test_weakref'),
                ]

        return generate_suite(tests, failing_tests, skip_tests)

    else:
        return tests

run_test(__name__)
