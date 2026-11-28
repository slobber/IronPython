# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

##
## Run selected tests from test_class from StdLib
##

import sys
import types

from iptest import is_ironpython, generate_suite, run_test

if is_ironpython and '_testinternalcapi' not in sys.modules:
    test_internal_capi = types.ModuleType('_testinternalcapi')
    test_internal_capi.has_inline_values = lambda value: False
    sys.modules['_testinternalcapi'] = test_internal_capi

import test.test_class

def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_class, pattern=pattern)

    if is_ironpython:
        failing_tests = [
            test.test_class.ClassTests('testForExceptionsRaisedInInstanceGetattr2'), # https://github.com/IronLanguages/ironpython3/issues/1530
        ]

        skip_tests = [
            # CPython's generated recursion guard cannot interrupt class
            # construction on the CLR before the native stack is exhausted.
            test.test_class.ClassTests('testClassCallRecursionLimit'),
        ]
        skip_tests += [
            test.test_class.TestInlineValues(name)
            for name in dir(test.test_class.TestInlineValues)
            if name.startswith('test_')
        ]

        return generate_suite(tests, failing_tests, skip_tests)

    else:
        return tests

run_test(__name__)
