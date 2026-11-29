# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, run_test

import test.test_list


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_list, pattern=pattern)
    failing_tests = [
        test.test_list.ListTest("test_deopt_from_append_list"),
        test.test_list.ListTest("test_free_after_iterating"),
        test.test_list.ListTest("test_keywords_in_subclass"),
    ]
    return generate_suite(tests, failing_tests, [])


run_test(__name__)
