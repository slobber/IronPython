# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, is_ironpython, run_test

import test.test_userstring as test_userstring


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test_userstring, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            # UserString exposes the established .NET string split/replace
            # limits and IronPython's sequence-index diagnostics.
            test_userstring.UserStringTest("test_additional_rsplit"),
            test_userstring.UserStringTest("test_additional_split"),
            test_userstring.UserStringTest("test_replace"),
            test_userstring.UserStringTest("test_rsplit"),
            test_userstring.UserStringTest("test_split"),
            test_userstring.UserStringTest("test_subscript"),
        ]
        skip_tests = [
            # The UserString adapter delegates to .NET CompareInfo, whose
            # worst-case ordinal search complexity is not linear.
            test_userstring.UserStringTest("test_adaptive_find"),
        ]
        return generate_suite(tests, failing_tests, skip_tests)
    return tests


run_test(__name__)
