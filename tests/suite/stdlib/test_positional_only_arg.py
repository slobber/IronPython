# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

"""Run the Python 3.15 positional-only argument suite."""

from iptest import generate_suite, is_ironpython, run_test

import test.test_positional_only_arg


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(
        test.test_positional_only_arg,
        pattern=pattern,
    )
    if not is_ironpython:
        return tests

    skip_tests = [
        # This validates CPython bytecode constant folding, not Python's
        # annotation or positional-only semantics.
        test.test_positional_only_arg.PositionalOnlyTestCase(
            "test_annotations_constant_fold"
        ),
    ]
    return generate_suite(tests, [], skip_tests)


run_test(__name__)
