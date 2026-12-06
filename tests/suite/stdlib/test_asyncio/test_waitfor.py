# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, is_osx, run_test

from test.test_asyncio import test_waitfor


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test_waitfor, pattern=pattern)
    skip_tests = []
    if is_osx:
        skip_tests.append(
            test_waitfor.AsyncioWaitForTest("test_asyncio_wait_for_timeout"))
    return generate_suite(tests, [], skip_tests)


run_test(__name__)
