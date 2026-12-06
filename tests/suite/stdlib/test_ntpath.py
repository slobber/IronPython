# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import is_ironpython, generate_suite, run_test

import test.test_ntpath


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_ntpath, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            # These cases assert Win32 NT path parsing, device namespaces,
            # and volume-GUID error contracts not exposed by managed path APIs.
            test.test_ntpath.TestNtpath("test_abspath"),
            test.test_ntpath.TestNtpath("test_abspath_invalid_paths"),
            test.test_ntpath.TestNtpath("test_con_device"),
            test.test_ntpath.TestNtpath("test_isdevdrive"),
            test.test_ntpath.TestNtpath("test_isjunction"),
            test.test_ntpath.TestNtpath("test_ismount_invalid_paths"),
            test.test_ntpath.TestNtpath("test_normcase"),
            test.test_ntpath.TestNtpath("test_normpath_invalid_paths"),
            test.test_ntpath.TestNtpath("test_nt_helpers"),
            test.test_ntpath.TestNtpath("test_realpath_volume_guid_path"),
            test.test_ntpath.TestNtpath("test_split_invalid_paths"),
            test.test_ntpath.TestNtpath("test_splitdrive_invalid_paths"),
            test.test_ntpath.TestNtpath("test_splitroot_invalid_paths"),
        ]
        return generate_suite(tests, failing_tests, [])
    return tests


run_test(__name__)
