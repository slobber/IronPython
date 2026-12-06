# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, run_test

import test.test_io.test_file as test_file


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test_file, pattern=pattern)
    failing_tests = [
        test_file.CAutoFileTests("testWeakRefs"),
    ]
    return generate_suite(tests, failing_tests, [])


run_test(__name__)
