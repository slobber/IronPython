# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, run_test

import test.test_json.test_speedups as test_speedups


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test_speedups, pattern=pattern)
    failing_tests = [
        test_speedups.TestSpeedups("test_scanstring"),
        test_speedups.TestSpeedups("test_encode_basestring_ascii"),
        test_speedups.TestDecode("test_make_scanner"),
        test_speedups.TestDecode("test_bad_bool_args"),
        test_speedups.TestEncode("test_bad_str_encoder"),
        test_speedups.TestEncode("test_bad_markers_argument_to_encoder"),
        test_speedups.TestEncode("test_bad_bool_args"),
        test_speedups.TestEncode("test_current_indent_level"),
        test_speedups.TestEncode("test_mutate_dict_items_during_encode"),
        test_speedups.TestEncode("test_mutate_list_during_encode"),
    ]
    return generate_suite(tests, failing_tests, [])


run_test(__name__)
