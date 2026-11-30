# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

##
## Run selected tests from test_posixpath from StdLib
##

from iptest import is_ironpython, generate_suite, run_test, is_exfat, is_windows

import test.test_posixpath

def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_posixpath, pattern=pattern)

    if is_ironpython:
        failing_tests = []

        skip_tests = [
            # IronPython stores str as UTF-16 and cannot provide CPython's
            # arbitrary-byte filesystem path semantics.
            test.test_posixpath.PosixCommonTest('test_abspath'),
            test.test_posixpath.PosixCommonTest('test_nonascii_abspath'),
            test.test_posixpath.PosixCommonTest('test_expandvars'),
            test.test_posixpath.PosixCommonTest('test_expandvars_nonascii'),
            test.test_posixpath.PosixPathTest('test_normpath'),
            test.test_posixpath.PosixPathTest('test_relpath_bytes'),
            test.test_posixpath.PosixPathTest('test_realpath_invalid_paths'),
            # This verifies CPython's subprocess implementation.
            test.test_posixpath.PosixCommonTest('test_import'),
        ]
        if is_windows and is_exfat():
            skip_tests += [
                test.test_posixpath.PosixCommonTest('test_samefile_on_link'),
                test.test_posixpath.PosixCommonTest('test_samestat_on_link'),
            ]

        return generate_suite(tests, failing_tests, skip_tests)

    else:
        return tests

run_test(__name__)
