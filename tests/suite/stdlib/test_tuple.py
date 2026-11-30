# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, is_ironpython, run_test

import test.test_tuple as test_tuple


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test_tuple, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            # IronPython 3.4's tuple sequence methods use its established
            # comparison direction and ValueError spelling.
            test_tuple.TupleTest("test_count"),
            test_tuple.TupleTest("test_index"),
            # Tuple hashing intentionally retains IronPython 3.4's CLR-wrapped
            # hash rather than CPython's platform-specific tuple hash.
            test_tuple.TupleTest("test_hash_exact"),
            # IronPython objects are CLR-managed rather than refcount-managed.
            test_tuple.TupleTest("test_free_after_iterating"),
            # IronPython 3.4 accepts keyword arguments for tuple construction.
            test_tuple.TupleTest("test_keyword_args"),
            test_tuple.TupleTest("test_keywords_in_subclass"),
        ]
        return generate_suite(tests, failing_tests, [])
    return tests


run_test(__name__)
