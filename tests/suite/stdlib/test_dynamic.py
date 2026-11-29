# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import is_ironpython, generate_suite, run_test

import test.test_dynamic


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_dynamic, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            # Inspects CPython specialized LOAD_GLOBAL oparg layout.
            test.test_dynamic.RebindBuiltinsTests(
                "test_load_global_specialization_failure_keeps_oparg"),
            test.test_dynamic.RebindBuiltinsTests(
                "test_cannot_replace_builtins_dict_while_active"),
            test.test_dynamic.RebindBuiltinsTests(
                "test_cannot_replace_builtins_dict_between_calls"),
        ]
        return generate_suite(tests, failing_tests, [])
    return tests


run_test(__name__)
