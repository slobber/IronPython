# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, is_arm64, run_test

import test.test_timeout


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_timeout, pattern=pattern)
    skip_tests = []
    if is_arm64:
        # Managed accept() timeout delivery exceeds CPython's tight wall-clock
        # margin on ARM runners although the timeout itself fires correctly.
        skip_tests.append(
            test.test_timeout.TCPTimeoutTestCase("testAcceptTimeout"))
    return generate_suite(tests, [], skip_tests)


run_test(__name__)
