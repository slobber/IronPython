# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import is_ironpython, generate_suite, run_test

import test.test_future_stmt.test_future as future_tests


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(future_tests, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            future_tests.AnnotationsFutureTestCase("test_annotations"),
            future_tests.AnnotationsFutureTestCase(
                "test_annotations_forbidden"),
            future_tests.AnnotationsFutureTestCase(
                "test_annotations_symbol_table_pass"),
            future_tests.AnnotationsFutureTestCase(
                "test_fstring_debug_annotations"),
            future_tests.AnnotationsFutureTestCase("test_infinity_numbers"),
            future_tests.FutureTest("test_future_dotted_import"),
            future_tests.FutureTest("test_future_import_braces"),
            future_tests.FutureTest("test_future_import_not_on_top"),
            future_tests.FutureTest("test_future_import_star"),
            future_tests.FutureTest("test_future_import_with_extra_string"),
            future_tests.FutureTest(
                "test_module_with_future_import_not_on_top"),
            future_tests.FutureTest(
                "test_multiple_import_statements_on_same_line"),
            future_tests.FutureTest("test_unknown_future_flag"),
        ]
        return generate_suite(tests, failing_tests, [])
    return tests


run_test(__name__)
