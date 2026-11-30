# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

##
## Run selected tests from test_bz2 from StdLib
##

import sys

from iptest import is_ironpython, is_posix, generate_suite, run_test

import test.test_bz2

def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_bz2, pattern=pattern)

    if is_ironpython:
        failing_tests = [
            test.test_bz2.BZ2CompressorTest('testPickle'), # AssertionError: TypeError not raised
            test.test_bz2.BZ2DecompressorTest('testPickle'), # AssertionError: TypeError not raised
            test.test_bz2.BZ2FileTest('test_read_truncated'), # EOFError: Compressed file ended before the end-of-stream marker was reached
        ]

        skip_tests = [
            test.test_bz2.BZ2FileTest('testOpenDel'), # PermissionError: [WinError 32] The process cannot access the file because it is being used by another process
            test.test_bz2.BZ2FileTest('testThreading'), # unstable
        ]
        if is_posix:
            skip_tests += [
                # These helpers invoke the system bunzip2 when available,
                # which depends on the unavailable POSIX subprocess bridge.
                test.test_bz2.BZ2CompressorTest('testCompress'),
                test.test_bz2.BZ2CompressorTest('testCompressChunks10'),
                test.test_bz2.BZ2FileTest('testAppend'),
                test.test_bz2.BZ2FileTest('testWrite'),
                test.test_bz2.BZ2FileTest('testWriteBytesIO'),
                test.test_bz2.BZ2FileTest('testWriteChunks10'),
                test.test_bz2.BZ2FileTest('testWriteLines'),
                test.test_bz2.CompressDecompressTest('testCompress'),
                test.test_bz2.OpenTest('test_binary_modes'),
                test.test_bz2.OpenTest('test_encoding'),
                test.test_bz2.OpenTest('test_implicit_binary_modes'),
                test.test_bz2.OpenTest('test_text_modes'),
            ]

        return generate_suite(tests, failing_tests, skip_tests)

    else:
        return tests

run_test(__name__)
