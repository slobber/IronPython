# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, run_test

import test.test_math as test_math


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test_math, pattern=pattern)
    skip_tests = [
        test_math.MathTests("test_sumprod_stress"),
    ]
    return generate_suite(tests, [], skip_tests)


run_test(__name__)
