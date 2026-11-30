# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, is_ironpython, run_test

import test.test_urllibnet


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_urllibnet, pattern=pattern)
    if is_ironpython:
        skip_tests = [
            # The external pythontest.net endpoint can return a gateway error
            # instead of the 404 response this test requires.
            test.test_urllibnet.urlopenNetworkTests("test_getcode"),
        ]
        return generate_suite(tests, [], skip_tests)
    return tests


run_test(__name__)
