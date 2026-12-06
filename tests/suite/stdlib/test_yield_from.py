# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

##
## Run selected tests from test_yield_from from StdLib
##

import sys

from iptest import is_ironpython, generate_suite, run_test

if is_ironpython or sys.version_info >= (3, 6):
    import test.test_yield_from as test_yield_from

def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test_yield_from, pattern=pattern)

    if is_ironpython:
        failing_tests = [
            test_yield_from.TestPEP380Operation('test_broken_getattr_handling'), # TODO: figure out
            test_yield_from.TestPEP380Operation('test_delegator_is_visible_to_debugger'), # CPython bytecode f_lasti
            # IronPython 3.4 generator close/throw propagation differs from
            # CPython's PEP 342 edge-case state machine.
            test_yield_from.TestInterestingEdgeCases('test_close_and_throw_raise_base_exception'),
            test_yield_from.TestInterestingEdgeCases('test_close_and_throw_raise_exception'),
            test_yield_from.TestInterestingEdgeCases('test_close_and_throw_raise_generator_exit'),
            test_yield_from.TestInterestingEdgeCases('test_close_and_throw_raise_stop_iteration'),
            test_yield_from.TestInterestingEdgeCases('test_close_and_throw_return'),
            test_yield_from.TestInterestingEdgeCases('test_close_and_throw_work'),
            test_yield_from.TestInterestingEdgeCases('test_close_and_throw_yield'),
        ]

        skip_tests = []

        return generate_suite(tests, failing_tests, skip_tests)

    else:
        return tests

run_test(__name__)
