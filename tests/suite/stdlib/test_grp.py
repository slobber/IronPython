# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import is_ironpython, generate_suite, run_test

import test.test_grp


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_grp, pattern=pattern)
    skip_tests = []
    if is_ironpython:
        skip_tests.append(test.test_grp.GroupDatabaseTestCase("test_errors"))
    return generate_suite(tests, [], skip_tests)


run_test(__name__)
