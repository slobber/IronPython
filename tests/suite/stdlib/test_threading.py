# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, is_ironpython, run_test

import test.test_threading


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_threading, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            # CPython checks the same exception-object traceback identity;
            # managed exceptions expose equivalent traceback wrappers.
            test.test_threading.ExceptHookTests('test_custom_excepthook'),

            # These tests assert CPython interpreter-shutdown and refcount
            # finalization ordering, which the managed runtime does not expose.
            test.test_threading.ThreadTests('test_acquire_daemon_thread_lock_in_finalization'),
            test.test_threading.ThreadTests('test_finalize_running_thread'),
            test.test_threading.ThreadTests('test_foreign_thread'),
            test.test_threading.ThreadTests('test_join_daemon_thread_in_finalization'),
            test.test_threading.ThreadTests('test_join_finished_daemon_thread_in_finalization'),
            test.test_threading.ThreadTests('test_locals_at_exit'),
            test.test_threading.ThreadTests('test_main_thread_during_shutdown'),
            test.test_threading.ThreadTests('test_no_refcycle_through_target'),
            test.test_threading.ThreadTests('test_start_new_thread_at_finalization'),
            test.test_threading.ThreadJoinOnShutdown('test_1_join_on_shutdown'),

            # CPython subinterpreters are not the IronPython execution model.
            test.test_threading.SubinterpThreadingTests('test_threads_join_with_no_main'),
        ]
        skip_tests = list(failing_tests) + [
            # This CPython crash regression relies on recursive interpreter
            # stack exhaustion followed by asynchronous main-thread interrupt.
            test.test_threading.ThreadingExceptionTests("test_print_exception_gh_102056"),

            # .NET cannot abort or asynchronously interrupt an executing thread.
            test.test_threading.ThreadTests("test_PyThreadState_SetAsyncExc_interrupts_sleep"),
            test.test_threading.InterruptMainTests("test_interrupt_main_subthread"),
            test.test_threading.InterruptMainTests("test_interrupt_main_mainthread"),
            test.test_threading.InterruptMainTests("test_interrupt_main_with_signal_handler"),
            test.test_threading.InterruptMainTests("test_interrupt_main_noerror"),
            test.test_threading.InterruptMainTests("test_interrupt_main_invalid_signal"),
            test.test_threading.InterruptMainTests("test_can_interrupt_tight_loops"),
        ]
        return generate_suite(tests, [], skip_tests)
    return tests


run_test(__name__)
