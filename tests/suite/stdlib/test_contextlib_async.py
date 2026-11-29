# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import is_ironpython, generate_suite, run_test

import test.test_contextlib_async


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_contextlib_async, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            # CPython exposes synthetic with/async bridge frames; the DLR
            # traceback reflects managed async invocation frames instead.
            test.test_contextlib_async.TestAsyncExitStack(
                "test_exit_exception_traceback"),
        ]
        return generate_suite(tests, failing_tests, [])
    return tests


run_test(__name__)
