# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, is_arm64, run_test

import test.test_io.test_bufferedio as test_bufferedio


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test_bufferedio, pattern=pattern)
    failing_tests = [
        test_bufferedio.CBufferedRandomTest("test_error_through_destructor"),
        test_bufferedio.CBufferedReaderTest("test_error_through_destructor"),
        test_bufferedio.CBufferedWriterTest("test_error_through_destructor"),
        test_bufferedio.PyBufferedRandomTest("test_error_through_destructor"),
        test_bufferedio.PyBufferedReaderTest("test_error_through_destructor"),
        test_bufferedio.PyBufferedWriterTest("test_error_through_destructor"),
        test_bufferedio.PyBufferedRandomTest("test_flush_and_readinto"),
    ]
    skip_tests = []
    if is_arm64:
        # Repeated open/close churn can observe a stale descriptor under the
        # managed finalizer on ARM runners.
        skip_tests.append(test_bufferedio.CBufferSizeTest("test_primepat"))
    return generate_suite(tests, failing_tests, skip_tests)


run_test(__name__)
