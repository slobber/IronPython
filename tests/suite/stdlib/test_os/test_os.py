# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

import unittest

from iptest import is_ironpython, generate_suite, run_test, is_posix

import test.test_os.test_os


def _tests_of_type(tests, test_type):
    for test in tests:
        if isinstance(test, unittest.TestSuite):
            yield from _tests_of_type(test, test_type)
        elif isinstance(test, test_type):
            yield test


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_os.test_os, pattern=pattern)

    skip_tests = []
    if is_ironpython:
        # CPython constructs undecodable filesystem names with arbitrary
        # surrogate bytes. IronPython's UTF-16 str cannot represent them.
        skip_tests.extend(_tests_of_type(
            tests, test.test_os.test_os.Pep383Tests))
        skip_tests += [
            test.test_os.test_os.PidTests('test_waitstatus_to_exitcode_kill'),
            test.test_os.test_os.StatAttributeTests('test_stat_result_pickle'),
            test.test_os.test_os.TermsizeTests('test_stty_match'),
            test.test_os.test_os.TestScandir('test_removed_dir'),
            test.test_os.test_os.TestScandir('test_removed_file'),
            test.test_os.test_os.URandomFDTests('test_urandom_failure'),
            test.test_os.test_os.URandomFDTests('test_urandom_fd_closed'),
            test.test_os.test_os.URandomFDTests('test_urandom_fd_reopened'),
            test.test_os.test_os.URandomTests('test_urandom_subprocess'),
            test.test_os.test_os.MiscTests('test_type_fqdn'),
            test.test_os.test_os.DevNullTests('test_devnull'),
            # These environ mapping tests launch a child interpreter.
            test.test_os.test_os.EnvironTests('test_ior_operator'),
            test.test_os.test_os.EnvironTests('test_ior_operator_key_value_iterable'),
            test.test_os.test_os.EnvironTests('test_or_operator'),
            test.test_os.test_os.EnvironTests('test_os_popen_iter'),
            test.test_os.test_os.EnvironTests('test_putenv_unsetenv'),
            test.test_os.test_os.EnvironTests('test_ror_operator'),
            test.test_os.test_os.EnvironTests('test_update2'),
        ]

        if is_posix:
            skip_tests += [
                # .NET manages descriptor inheritance rather than exposing
                # POSIX close-on-exec flags.
                test.test_os.test_os.FDInheritanceTests('test_get_inheritable_cloexec'),
                test.test_os.test_os.FDInheritanceTests('test_set_inheritable_cloexec'),
                # IronPython and the host filesystem do not preserve the
                # requested POSIX mode bits in the same way as CPython.
                test.test_os.test_os.MakedirTests('test_mode'),
                test.test_os.test_os.MakedirTests('test_mode_with_parent_mode'),
                test.test_os.test_os.MakedirTests('test_parent_mode_combined_with_umask'),
                test.test_os.test_os.MakedirTests('test_parent_mode_deep_hierarchy'),
                test.test_os.test_os.MakedirTests('test_parent_mode_same_as_mode'),
                # Host filesystem timestamps do not preserve the full
                # CPython nanosecond contract through the CLR.
                test.test_os.test_os.UtimeTests('test_utime'),
                test.test_os.test_os.UtimeTests('test_utime_by_indexed'),
                test.test_os.test_os.UtimeTests('test_utime_by_times'),
                test.test_os.test_os.UtimeTests('test_utime_current'),
                test.test_os.test_os.UtimeTests('test_utime_current_old'),
                test.test_os.test_os.UtimeTests('test_utime_decimal'),
                test.test_os.test_os.UtimeTests('test_utime_directory'),
                test.test_os.test_os.UtimeTests('test_utime_fraction'),
            ]

    return generate_suite(tests, [], skip_tests)


run_test(__name__)
