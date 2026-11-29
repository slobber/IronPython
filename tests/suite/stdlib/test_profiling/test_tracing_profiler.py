# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

"""Run the Python 3.15 tracing profiler suite."""

from iptest import generate_suite, is_ironpython, run_test

from test.test_profiling import test_tracing_profiler


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(
        test_tracing_profiler,
        pattern=pattern,
    )
    if not is_ironpython:
        return tests

    profile = test_tracing_profiler.CProfileTest
    profile_base = test_tracing_profiler.ProfileTest
    command_line = test_tracing_profiler.TestCommandLine
    skip_tests = [
        profile("test_bad_counter_during_dealloc"),
        profile("test_cprofile"),
        profile("test_enable_in_external_timer"),
        profile("test_evil_external_timer"),
        profile("test_external_timer_reinitializes_profiler"),
        profile("test_external_timer_result_reentry"),
        profile("test_output_file_when_changing_directory"),
        profile("test_run_profile_as_module"),
        profile_base("test_cprofile"),
        profile_base("test_output_file_when_changing_directory"),
        profile_base("test_run_profile_as_module"),
        command_line("test_sort"),
        command_line("test_profile_script_importing_main"),
        command_line("test_process_spawn_pickle"),
        command_line("test_process_forkserver_pickle"),
    ]
    return generate_suite(tests, [], skip_tests)


run_test(__name__)
