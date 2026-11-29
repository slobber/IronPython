# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import is_ironpython, generate_suite, run_test

import test.test_except_star


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_except_star, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            # The DLR exception object cannot reproduce CPython's implicit
            # exception-group state machine and traceback frame identities.
            test.test_except_star.TestExceptStarExceptionGroupSubclass(
                "test_falsy_exception_group_subclass"),
            test.test_except_star.TestExceptStarExceptionGroupSubclass(
                "test_exception_group_subclass_with_bad_split_func"),
            test.test_except_star.TestExceptStarRaise(
                "test_raise_handle_all_raise_two_named"),
            test.test_except_star.TestExceptStarRaise(
                "test_raise_handle_all_raise_two_unnamed"),
            test.test_except_star.TestExceptStarRaise("test_raise_named"),
            test.test_except_star.TestExceptStarRaise("test_raise_unnamed"),
            test.test_except_star.TestExceptStarRaiseFrom(
                "test_raise_handle_all_raise_two_named"),
            test.test_except_star.TestExceptStarRaiseFrom(
                "test_raise_handle_all_raise_two_unnamed"),
            test.test_except_star.TestExceptStarRaiseFrom("test_raise_named"),
            test.test_except_star.TestExceptStarRaiseFrom("test_raise_unnamed"),
            test.test_except_star.TestExceptStarReraise("test_reraise_all_named"),
            test.test_except_star.TestExceptStarReraise("test_reraise_all_unnamed"),
            test.test_except_star.TestExceptStarReraise(
                "test_reraise_partial_handle_some_named"),
            test.test_except_star.TestExceptStarReraise(
                "test_reraise_partial_handle_some_unnamed"),
            test.test_except_star.TestExceptStarReraise(
                "test_reraise_some_handle_all_named"),
            test.test_except_star.TestExceptStarSplitSemantics(
                "test_plain_exception_not_matched"),
            test.test_except_star.TestExceptStar_WeirdExceptionGroupSubclass(
                "test_reraise_unhashable_eg"),
            test.test_except_star.TestExceptStar_WeirdLeafExceptions(
                "test_reraise_unhashable_leaf"),
            test.test_except_star.TestInvalidExceptStar(
                "test_except_star_ExceptionGroup_is_runtime_error_tuple"),
            test.test_except_star.TestInvalidExceptStar(
                "test_except_star_ExceptionGroup_is_runtime_error_single"),
            test.test_except_star.TestBreakContinueReturnInExceptStarBlock(
                "test_break_in_except_star"),
            test.test_except_star.TestBreakContinueReturnInExceptStarBlock(
                "test_continue_in_except_star_block_invalid"),
            test.test_except_star.TestBreakContinueReturnInExceptStarBlock(
                "test_return_in_except_star_block_invalid"),
        ]
        return generate_suite(tests, failing_tests, [])
    return tests


run_test(__name__)
