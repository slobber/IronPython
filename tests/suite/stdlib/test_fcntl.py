# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import is_ironpython, is_osx, generate_suite, run_test

import test.test_fcntl


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_fcntl, pattern=pattern)
    skip_tests = []
    if is_ironpython:
        skip_tests.append(test.test_fcntl.TestFcntl("test_bad_fd"))
        if is_osx:
            skip_tests.append(
                test.test_fcntl.TestFcntl("test_fcntl_f_getpath"))
    return generate_suite(tests, [], skip_tests)


run_test(__name__)
