# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import is_ironpython, generate_suite, run_test

import test.test_eof


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_eof, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            # CPython reports tokenizer EOF locations against its bytecode
            # parser positions; the DLR source-span model reports the span.
            test.test_eof.EOFTestCase("test_EOFS"),
            test.test_eof.EOFTestCase("test_EOFS_with_file"),
            test.test_eof.EOFTestCase("test_eof_with_line_continuation"),
            test.test_eof.EOFTestCase("test_line_continuation_EOF"),
            test.test_eof.EOFTestCase(
                "test_line_continuation_EOF_from_file_bpo2180"),
        ]
        return generate_suite(tests, failing_tests, [])
    return tests


run_test(__name__)
