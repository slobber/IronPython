# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, is_ironpython, run_test

import test.test_super


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_super, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            test.test_super.TestSuper("test___class___delayed"),
            test.test_super.TestSuper("test___class___mro"),
            test.test_super.TestSuper("test___classcell___missing"),
            test.test_super.TestSuper("test_bad_first_arg"),
            test.test_super.TestSuper("test_super___class__"),
            test.test_super.TestSuper("test_super_argcount"),
            test.test_super.TestSuper("test_super_argtype"),
            test.test_super.TestSuper("test_supercheck_fail"),
        ]
        return generate_suite(tests, failing_tests, [])
    return tests


run_test(__name__)
