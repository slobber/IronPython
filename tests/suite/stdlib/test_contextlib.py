# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import is_ironpython, generate_suite, run_test

import test.test_contextlib


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_contextlib, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            # CPython exposes the synthetic with-statement frame in the
            # exception traceback; the DLR preserves managed call frames.
            test.test_contextlib.TestExitStack("test_exit_exception_traceback"),
        ]
        return generate_suite(tests, failing_tests, [])
    return tests


run_test(__name__)
