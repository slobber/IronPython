# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, run_test

import test.test_os.test_windows as test_windows


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test_windows, pattern=pattern)
    failing_tests = [
        test_windows.Win32DeviceEncodingTests("test_not_a_console"),
        test_windows.Win32JunctionTests("test_create_junction"),
        test_windows.Win32JunctionTests("test_unlink_removes_junction"),
        test_windows.Win32ListdriveTests("test_listdrives"),
        test_windows.Win32ListdriveTests("test_listmounts"),
        test_windows.Win32ListdriveTests("test_listvolumes"),
        test_windows.Win32NtTests("test_getfinalpathname_handles"),
        test_windows.Win32NtTests("test_stat_unlink_race"),
        test_windows.Win32KillTests("test_kill_int"),
        test_windows.Win32KillTests("test_kill_sigterm"),
        test_windows.Win32StatExecutableTests("test_executable_extension"),
    ]
    skip_tests = [
        # The console code page is environment-dependent and intentionally
        # reports UTF-8 under the conformance suite's -Xutf8 mode.
        test_windows.Win32DeviceEncodingTests("test_console"),
    ]
    return generate_suite(tests, failing_tests, skip_tests)


run_test(__name__)
