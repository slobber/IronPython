# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, run_test

import test.test_msvcrt as test_msvcrt


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test_msvcrt, pattern=pattern)
    failing_tests = [
        test_msvcrt.TestConsoleIO("test_getch"),
        test_msvcrt.TestConsoleIO("test_getche"),
        test_msvcrt.TestConsoleIO("test_putch"),
        test_msvcrt.TestFileOperations("test_locking"),
        test_msvcrt.TestFileOperations("test_setmode"),
        test_msvcrt.TestFileOperations("test_unlockfile"),
    ]
    skip_tests = [
        # Host console and heap behavior differs across CI Windows runners.
        test_msvcrt.TestConsoleIO("test_putwch"),
        test_msvcrt.TestOther("test_heap_min"),
    ]
    return generate_suite(tests, failing_tests, skip_tests)


run_test(__name__)
