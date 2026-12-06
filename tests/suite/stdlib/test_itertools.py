# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

##
## Run selected tests from test_itertools from StdLib
##

import unittest

from iptest import is_ironpython, generate_suite, run_test

import test.test_itertools


def _flatten(suite):
    for test in suite:
        if isinstance(test, unittest.BaseTestSuite):
            yield from _flatten(test)
        else:
            yield test


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_itertools, pattern=pattern)

    if is_ironpython:
        failing_tests = [
            test.test_itertools.TestBasicOps('test_groupby'), # pickling
            test.test_itertools.TestBasicOps('test_groupby_reentrant_eq_does_not_crash'),
            test.test_itertools.TestBasicOps('test_grouper_reentrant_eq_does_not_crash'),
            test.test_itertools.TestBasicOps('test_islice'), # pickling
            test.test_itertools.SubclassWithKwargsTest('test_keywords_in_subclass'),
        ]
        skip_tests = [
            test for test in _flatten(tests)
            if test._testMethodName.startswith('test_tee')
        ]

        return generate_suite(tests, failing_tests, skip_tests)

    else:
        return tests

run_test(__name__)
