# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, run_test

import test.test_operator


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_operator, pattern=pattern)
    failing_tests = [
        test.test_operator.COperatorTestCase("test_attrgetter_signature"),
        test.test_operator.COperatorTestCase("test_itemgetter_signature"),
        test.test_operator.COperatorTestCase("test_methodcaller_signature"),
        test.test_operator.PyPyOperatorPickleTestCase("test_methodcaller"),
    ]
    return generate_suite(tests, failing_tests, [])


run_test(__name__)
