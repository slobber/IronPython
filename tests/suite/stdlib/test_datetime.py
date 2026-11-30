# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

##
## Run selected tests from test_datetime from StdLib
##

import sys

from iptest import is_ironpython, is_mono, is_arm64, generate_suite, run_test

import test.datetimetester

def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.datetimetester, pattern=pattern)

    if is_ironpython:
        failing_tests = [
            # CPython coordinates native extension initialization across
            # subinterpreters; IronPython uses isolated DLR engines.
            test.datetimetester.ExtensionModuleTests(
                'test_concurrent_initialization_subinterpreter'),
        ]

        skip_tests = []
        if sys.platform != "win32":
            skip_tests += [
                # These probes rely on libc timestamp ranges and CPython's
                # exact invalid-timestamp exception selection.
                test.datetimetester.TestDateTime('test_fromtimestamp_limits'),
                test.datetimetester.TestDateTime('test_utcfromtimestamp_limits'),
                test.datetimetester.TestDateTimeTZ('test_fromtimestamp_limits'),
                test.datetimetester.TestDateTimeTZ('test_utcfromtimestamp_limits'),
                test.datetimetester.TestSubclassDateTime('test_fromtimestamp_limits'),
                test.datetimetester.TestSubclassDateTime('test_utcfromtimestamp_limits'),
                # The extension type cache and repeated native-module import
                # lifecycle are CPython implementation details.
                test.datetimetester.ExtensionModuleTests('test_update_type_cache'),
            ]
        if is_mono and is_arm64:
            skip_tests += [
                test.datetimetester.TestTimeDelta('test_overflow'), # rounding differences
            ]
        if sys.version_info >= (3, 6):
            skip_tests += [
                # these can fail with a ValueError if the current time zone is not UTC
                test.datetimetester.TestDateTime('test_timestamp_limits'), # ValueError: The added or subtracted value results in an un-representable DateTime.
                test.datetimetester.TestDateTimeTZ('test_timestamp_limits'), # ValueError: The added or subtracted value results in an un-representable DateTime.
                test.datetimetester.TestSubclassDateTime('test_timestamp_limits'), # ValueError: The added or subtracted value results in an un-representable DateTime.
            ]
            for test_or_suite in tests:
                if isinstance(test_or_suite, test.datetimetester.ZoneInfoCompleteTest):
                    for t in test_or_suite:
                        skip_tests.append(t)

        return generate_suite(tests, failing_tests, skip_tests)

    else:
        return tests

run_test(__name__)
