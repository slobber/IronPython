# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

import unittest

from iptest import generate_suite, is_posix, run_test

import test.test_mmap as test_mmap


_NATIVE_METHODS = {
    "test_access_parameter",
    "test_basic",
    "test_find_end",
    "test_flush_parameters",
    "test_flush_return_value",
    "test_mmap_closed_by_int_scenarios",
    "test_repr",
    "test_resize_fails_if_mapping_held_elsewhere",
    "test_resize_succeeds_with_error_for_second_named_mapping",
    "test_setitem_resize_reentrancy",
    "test_setitem_slice_resize_reentrancy",
    "test_tagname",
    "test_trackfd_neg1",
    "test_trackfd_parameter",
}


def _flatten(suite):
    for test in suite:
        if isinstance(test, unittest.BaseTestSuite):
            yield from _flatten(test)
        else:
            yield test


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test_mmap, pattern=pattern)
    native_methods = set(_NATIVE_METHODS)
    skip_tests = []
    if is_posix:
        native_methods.discard("test_access_parameter")
        skip_tests = [
            test_mmap.MmapTests("test_resize_down_anonymous_mapping"),
            test_mmap.MmapTests("test_resize_up_anonymous_mapping"),
            test_mmap.MmapTests("test_resize_up_private_anonymous_mapping"),
            test_mmap.MmapTests("test_set_name"),
        ]
    failing_tests = [
        test for test in _flatten(tests)
        if test._testMethodName in native_methods
    ]
    return generate_suite(tests, failing_tests, skip_tests)


run_test(__name__)
