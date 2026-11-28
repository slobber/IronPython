# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, run_test

import test.test_context


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_context, pattern=pattern)
    failing_tests = [
        # CPython releases the replaced value immediately; the CLR finalizer
        # runs outside this ordering guarantee.
        test.test_context.ContextTest('test_reset_with_reentrant_finalizer'),
    ]
    return generate_suite(tests, failing_tests)


run_test(__name__)
