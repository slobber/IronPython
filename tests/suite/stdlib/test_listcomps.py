# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, run_test

import test.test_listcomps


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_listcomps, pattern=pattern)
    failing_tests = [
        test.test_listcomps.ListComprehensionTest("test_code_replace"),
        test.test_listcomps.ListComprehensionTest("test_code_replace_extended_arg"),
        test.test_listcomps.ListComprehensionTest("test_frame_locals"),
    ]
    return generate_suite(tests, failing_tests, [])


run_test(__name__)
