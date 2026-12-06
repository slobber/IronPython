# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

##
## Run selected tests from test_time from StdLib
##

from test.support import has_subprocess_support

from iptest import is_ironpython, is_osx, is_netcoreapp21, generate_suite, run_test

import test.test_time

def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_time, pattern=pattern)

    if is_ironpython:
        failing_tests = []

        # frequently fails during CI
        skip_tests = [
            test.test_time.TimeTestCase('test_process_time'),
        ]
        if not has_subprocess_support:
            skip_tests.append(
                test.test_time.TimeTestCase("test_strftime_invalid_format"))

        return generate_suite(tests, failing_tests, skip_tests)

    else:
        return tests

run_test(__name__)
