# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, is_osx, is_posix, run_test

import test.test_io.test_general as test_general


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test_general, pattern=pattern)
    failing_tests = [
        test_general.CIOTest("test_optional_abilities"),
        test_general.CMiscIOTest("test_warn_on_dealloc"),
        test_general.CMiscIOTest("test_warn_on_dealloc_fd"),
    ]
    skip_tests = []
    if not is_posix:
        failing_tests += [
            test_general.PyMiscIOTest("test_warn_on_dealloc"),
            test_general.PyMiscIOTest("test_warn_on_dealloc_fd"),
        ]
    else:
        # Managed finalization timing is nondeterministic for the file
        # descriptor variant on POSIX.
        skip_tests.append(
            test_general.PyMiscIOTest("test_warn_on_dealloc_fd"))
    if is_osx:
        failing_tests.append(
            test_general.PyMiscIOTest("test_warn_on_dealloc"))
    return generate_suite(tests, failing_tests, skip_tests)


run_test(__name__)
