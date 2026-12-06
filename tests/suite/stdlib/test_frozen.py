# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import is_ironpython, generate_suite, run_test

import test.test_frozen


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_frozen, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            # These fixtures toggle CPython's native frozen-module importer
            # across parent and submodule imports.
            test.test_frozen.TestFrozen(
                "test_frozen_submodule_in_unfrozen_package"),
            test.test_frozen.TestFrozen(
                "test_unfrozen_submodule_in_frozen_package"),
        ]
        return generate_suite(tests, failing_tests, [])
    return tests


run_test(__name__)
