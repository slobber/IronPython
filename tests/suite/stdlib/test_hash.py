# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import is_ironpython, generate_suite, run_test

import test.test_hash


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_hash, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            # IronPython's hash_info identifies the managed implementation;
            # it intentionally does not reproduce CPython's SipHash values.
            test.test_hash.BytesHashRandomizationTests("test_null_hash"),
            test.test_hash.MemoryviewHashRandomizationTests("test_null_hash"),
            test.test_hash.StrHashRandomizationTests("test_null_hash"),
        ]
        return generate_suite(tests, failing_tests, [])
    return tests


run_test(__name__)
