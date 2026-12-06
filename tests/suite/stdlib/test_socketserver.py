# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, is_ironpython, run_test

import test.test_socketserver as test_socketserver


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test_socketserver, pattern=pattern)
    if is_ironpython:
        skip_tests = [
            # Thread cleanup is not guaranteed synchronously by the CLR.
            test_socketserver.MiscTestCase("test_threads_reaped"),
        ]
        return generate_suite(tests, [], skip_tests)
    return tests


run_test(__name__)
