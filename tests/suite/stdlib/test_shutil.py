# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, is_ironpython, run_test

import test.test_shutil


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_shutil, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            test.test_shutil.TestRmTree("test_rmtree_fails_on_junctions_onerror"),
            test.test_shutil.TestRmTree("test_rmtree_fails_on_junctions_onexc"),
            test.test_shutil.TestRmTree("test_rmtree_on_junction"),
            test.test_shutil.TestRmTree("test_rmtree_works_on_junctions"),
        ]
        return generate_suite(tests, failing_tests, [])
    return tests


run_test(__name__)
