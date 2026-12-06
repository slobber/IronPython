# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, run_test

import test.test_asyncio.test_taskgroups


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(
        test.test_asyncio.test_taskgroups,
        pattern=pattern,
    )

    failing_tests = [
        test.test_asyncio.test_taskgroups.TestTaskGroup(
            'test_taskgroup_cancel_keeps_outer_cancellation',
        ),
        test.test_asyncio.test_taskgroups.TestEagerTaskTaskGroup(
            'test_taskgroup_cancel_keeps_outer_cancellation',
        ),
    ]
    return generate_suite(tests, failing_tests, [])


run_test(__name__)
