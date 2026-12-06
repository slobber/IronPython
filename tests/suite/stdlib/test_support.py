# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, is_ironpython, is_posix, run_test

import test.test_support


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_support, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            test.test_support.TestIsolated("test_subprocess_traceback_is_cause"),
            test.test_support.TestSupport("test_args_from_interpreter_flags"),
            test.test_support.TestSupport("test_ignored_deprecations_are_silent"),
            test.test_support.TestSupport("test_optim_args_from_interpreter_flags"),
            test.test_support.TestSupport("test_recursion"),
        ]
        skip_tests = []
        if not is_posix:
            failing_tests.append(
                test.test_support.TestSupport("test_get_signal_name"))
        else:
            skip_tests.append(
                test.test_support.TestSupport("test_has_strftime_extensions"))
        return generate_suite(tests, failing_tests, skip_tests)
    return tests


run_test(__name__)
