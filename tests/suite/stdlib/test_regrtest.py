# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

##
## Run selected tests from test_regrtest from StdLib
##

import sys
import unittest

from iptest import is_ironpython, generate_suite, run_test

from test import support


class _SubprocessUnavailable(unittest.TestCase):
    @unittest.skip("test module requires POSIX subprocess support")
    def test_regrtest_requires_subprocess(self):
        pass


def load_tests(loader, standard_tests, pattern):
    if not support.has_subprocess_support:
        return loader.loadTestsFromTestCase(_SubprocessUnavailable)

    import test.test_regrtest

    tests = loader.loadTestsFromModule(test.test_regrtest, pattern=pattern)

    if is_ironpython:
        failing_tests = [
            # CPython's regression-test driver depends on private _xoptions,
            # faulthandler worker controls, and CPython process/count APIs.
            test.test_regrtest.ArgsTestCase('test_add_python_opts'),
            test.test_regrtest.ArgsTestCase('test_cleanup'),
            test.test_regrtest.ArgsTestCase('test_doctest'),
            test.test_regrtest.ArgsTestCase('test_ignorefile'),
            test.test_regrtest.ArgsTestCase('test_leak_tmp_file'),
            test.test_regrtest.ArgsTestCase('test_multiprocessing_timeout'),
            test.test_regrtest.ArgsTestCase('test_no_tests_ran_skip'),
            test.test_regrtest.ArgsTestCase('test_nonascii'),
            test.test_regrtest.ArgsTestCase('test_pgo_exclude'),
            test.test_regrtest.ArgsTestCase('test_print_warning'),
            test.test_regrtest.ArgsTestCase('test_python_command'),
            test.test_regrtest.ArgsTestCase('test_pythoninfo'),
            test.test_regrtest.ArgsTestCase('test_random_seed'),
            test.test_regrtest.ArgsTestCase('test_random_seed_workers'),
            test.test_regrtest.ArgsTestCase('test_rerun_async_setup_hook_failure'),
            test.test_regrtest.ArgsTestCase('test_rerun_async_teardown_hook_failure'),
            test.test_regrtest.ArgsTestCase('test_rerun_setup_class_hook_failure'),
            test.test_regrtest.ArgsTestCase('test_rerun_setup_hook_failure'),
            test.test_regrtest.ArgsTestCase('test_rerun_setup_module_hook_failure'),
            test.test_regrtest.ArgsTestCase('test_rerun_success'),
            test.test_regrtest.ArgsTestCase('test_rerun_teardown_class_hook_failure'),
            test.test_regrtest.ArgsTestCase('test_rerun_teardown_hook_failure'),
            test.test_regrtest.ArgsTestCase('test_rerun_teardown_module_hook_failure'),
            test.test_regrtest.ArgsTestCase('test_skip'),
            test.test_regrtest.ArgsTestCase('test_success'),
            test.test_regrtest.ArgsTestCase('test_threading_excepthook'),
            test.test_regrtest.ArgsTestCase('test_unicode_guard_env'),
            test.test_regrtest.ArgsTestCase('test_unload_tests'),
            test.test_regrtest.ArgsTestCase('test_unraisable_exc'),
            test.test_regrtest.ArgsTestCase('test_verbose3'),
            test.test_regrtest.ArgsTestCase('test_worker_decode_error'),
            test.test_regrtest.ArgsTestCase('test_worker_output_on_failure'),
            test.test_regrtest.ArgsTestCase('test_xml'),
            test.test_regrtest.CheckActualTests('test_finds_expected_number_of_tests'),
        ]

        skip_tests = []
        if sys.version_info >= (3, 6):
            skip_tests += [
                # TODO: these all fail (and are slow)
                test.test_regrtest.ArgsTestCase('test_coverage'),
                test.test_regrtest.ArgsTestCase('test_crashed'),
                test.test_regrtest.ArgsTestCase('test_env_changed'),
                test.test_regrtest.ArgsTestCase('test_failing_test'),
                test.test_regrtest.ArgsTestCase('test_forever'),
                test.test_regrtest.ArgsTestCase('test_fromfile'),
                test.test_regrtest.ArgsTestCase('test_huntrleaks'),
                test.test_regrtest.ArgsTestCase('test_huntrleaks_fd_leak'),
                test.test_regrtest.ArgsTestCase('test_interrupted'),
                test.test_regrtest.ArgsTestCase('test_list_cases'),
                test.test_regrtest.ArgsTestCase('test_list_tests'),
                test.test_regrtest.ArgsTestCase('test_matchfile'),
                test.test_regrtest.ArgsTestCase('test_no_test_ran_some_test_exist_some_not'),
                test.test_regrtest.ArgsTestCase('test_no_tests_ran'),
                test.test_regrtest.ArgsTestCase('test_no_tests_ran_multiple_tests_nonexistent'),
                test.test_regrtest.ArgsTestCase('test_random'),
                test.test_regrtest.ArgsTestCase('test_rerun_fail'),
                test.test_regrtest.ArgsTestCase('test_resources'),
                test.test_regrtest.ArgsTestCase('test_slowest_interrupted'),
                test.test_regrtest.ArgsTestCase('test_slowest'),
                test.test_regrtest.ArgsTestCase('test_wait'),
                test.test_regrtest.ProgramsTestCase('test_module_autotest'),
                test.test_regrtest.ProgramsTestCase('test_module_from_test_autotest'),
                test.test_regrtest.ProgramsTestCase('test_module_regrtest'),
                test.test_regrtest.ProgramsTestCase('test_module_test'),
                test.test_regrtest.ProgramsTestCase('test_pcbuild_rt'),
                test.test_regrtest.ProgramsTestCase('test_script_autotest'),
                test.test_regrtest.ProgramsTestCase('test_script_regrtest'),
                test.test_regrtest.ProgramsTestCase('test_tools_buildbot_test'),
            ]

        return generate_suite(tests, failing_tests, skip_tests)

    else:
        return tests

run_test(__name__)
